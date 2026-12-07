// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpLauncher;

public sealed record ReleaseAsset(string Tag, string Name, long Size, string Url, string? Sha256, string? MirrorUrl)
{
    public string Flavor => Name.Contains("-amd", StringComparison.OrdinalIgnoreCase) ? "amd" : "nvidia";
}

/// <summary>Finds, downloads, verifies and unpacks the full larp package from the project's releases.</summary>
public static class Installer
{
    const string GitHubApi = "https://api.github.com/repos/gamingwithhomie/larp/releases?per_page=30";
    const string CodebergApi = "https://codeberg.org/api/v1/repos/gamingwithhomie/larp/releases?limit=30";
    const string CodebergDownload = "https://codeberg.org/gamingwithhomie/larp/releases/download/{0}/{1}";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LarpLauncher/1.0");
        return c;
    }

    /// <summary>
    /// The Windows FULL zip for "nvidia" or "amd". NVIDIA's was larp-v1.1.12-windows-nvidia-FULL.zip and is
    /// larp-v1.2.0-windows-FULL.zip from v1.2.0 on; AMD's is -windows-amd-FULL.zip.
    /// </summary>
    public static Regex AssetPattern(string vendor) => vendor == "amd"
        ? new(@"^larp-v\d+(?:\.\d+)+(?:-[a-z0-9.]+)?-windows-amd-FULL\.zip$", RegexOptions.IgnoreCase)
        : new(@"^larp-v\d+(?:\.\d+)+(?:-[a-z0-9.]+)?-windows(?:-nvidia)?-FULL\.zip$", RegexOptions.IgnoreCase);

    public static async Task<ReleaseAsset> FindLatest(string vendor, CancellationToken ct)
    {
        var pattern = AssetPattern(vendor);
        Exception? last = null;
        try
        {
            using var doc = JsonDocument.Parse(await GetString(GitHubApi, ct));
            var hit = doc.RootElement.EnumerateArray()
                .Where(r => !r.GetProperty("draft").GetBoolean() && !r.GetProperty("prerelease").GetBoolean())
                .OrderByDescending(r => r.GetProperty("published_at").GetDateTime())
                .SelectMany(r => r.GetProperty("assets").EnumerateArray().Select(a => (r, a)))
                .FirstOrDefault(x => pattern.IsMatch(x.a.GetProperty("name").GetString() ?? ""));
            if (hit.a.ValueKind == JsonValueKind.Object)
            {
                var tag = hit.r.GetProperty("tag_name").GetString()!;
                var name = hit.a.GetProperty("name").GetString()!;
                string? sha = null;
                if (hit.a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()!.StartsWith("sha256:"))
                    sha = d.GetString()!["sha256:".Length..];
                return new ReleaseAsset(tag, name, hit.a.GetProperty("size").GetInt64(),
                    hit.a.GetProperty("browser_download_url").GetString()!, sha, string.Format(CodebergDownload, tag, name));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { last = ex; }

        try
        {
            using var doc = JsonDocument.Parse(await GetString(CodebergApi, ct));
            var hit = doc.RootElement.EnumerateArray()
                .Where(r => !r.GetProperty("draft").GetBoolean() && !r.GetProperty("prerelease").GetBoolean())
                .OrderByDescending(r => r.GetProperty("published_at").GetDateTime())
                .SelectMany(r => r.GetProperty("assets").EnumerateArray().Select(a => (r, a)))
                .FirstOrDefault(x => pattern.IsMatch(x.a.GetProperty("name").GetString() ?? ""));
            if (hit.a.ValueKind == JsonValueKind.Object)
                return new ReleaseAsset(hit.r.GetProperty("tag_name").GetString()!, hit.a.GetProperty("name").GetString()!,
                    hit.a.GetProperty("size").GetInt64(), hit.a.GetProperty("browser_download_url").GetString()!, null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { last = ex; }

        throw new InvalidOperationException(last == null
            ? $"No Windows {vendor.ToUpperInvariant()} build was found in the larp releases."
            : "Couldn't reach GitHub or Codeberg. Check your internet connection.");
    }

    static async Task<string> GetString(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return await Http.GetStringAsync(url, timeout.Token);
    }

    /// <summary>Downloads to <paramref name="file"/>, reporting bytes, and returns the file's SHA-256 (hex).</summary>
    public static async Task<string> Download(ReleaseAsset asset, string file, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        try { return await DownloadFrom(asset.Url, asset.Size, file, progress, ct); }
        catch (Exception) when (asset.MirrorUrl != null && !ct.IsCancellationRequested)
        {
            return await DownloadFrom(asset.MirrorUrl, asset.Size, file, progress, ct);
        }
    }

    static async Task<string> DownloadFrom(string url, long expected, string file, IProgress<(long, long)> progress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? expected;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
        {
            var buf = new byte[1 << 16];
            long done = 0;
            var tick = Environment.TickCount64;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                hash.AppendData(buf, 0, n);
                done += n;
                if (Environment.TickCount64 - tick > 100) { progress.Report((done, total)); tick = Environment.TickCount64; }
            }
            progress.Report((done, total));
            if (total > 0 && done != total) throw new IOException($"The download stopped at {done:N0} of {total:N0} bytes.");
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    const string MfgApi = "https://api.github.com/repos/dashdogy/MFG-Unlocker/releases/latest";

    /// <summary>
    /// Downloads MFG Unlocker (an unofficial third-party mod) from its GitHub release, checks the published
    /// SHA-256, and installs its DLL as Larp\mfg\winmm.dll, the name larp loads. Returns the version tag.
    /// </summary>
    public static async Task<string> InstallMfgUnlocker(PackagePaths paths, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await GetString(MfgApi, ct));
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        var asset = doc.RootElement.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(a => (a.GetProperty("name").GetString() ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (asset.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("The MFG Unlocker release has no download.");
        string? sha = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()!.StartsWith("sha256:")
            ? d.GetString()!["sha256:".Length..] : null;

        var dir = Path.Combine(paths.Root, "mfg");
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, "download.zip.part");
        try
        {
            var got = await DownloadFrom(asset.GetProperty("browser_download_url").GetString()!, asset.GetProperty("size").GetInt64(), zip,
                new Progress<(long, long)>(_ => { }), ct);
            if (sha != null && !got.Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new IOException("The MFG Unlocker download failed its checksum.");
            using var archive = ZipFile.OpenRead(zip);
            var dll = archive.Entries.FirstOrDefault(e => e.Name.Equals("MFGUnlocker.dll", StringComparison.OrdinalIgnoreCase))
                      ?? throw new IOException("MFGUnlocker.dll is not in the download.");
            dll.ExtractToFile(Path.Combine(dir, "winmm.dll"), overwrite: true);
        }
        finally { try { File.Delete(zip); } catch { } }
        return tag;
    }

    /// <summary>Unpacks the zip into <paramref name="dir"/> and returns the package folder (dir\Larp).</summary>
    public static string Extract(string zip, string dir, IProgress<double> progress, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(zip);
        var entries = archive.Entries;
        bool rooted = entries.All(e => e.FullName.StartsWith("Larp/", StringComparison.OrdinalIgnoreCase));
        var dest = Path.GetFullPath(rooted ? dir : Path.Combine(dir, "Larp"));
        var destPrefix = dest.EndsWith(Path.DirectorySeparatorChar) ? dest : dest + Path.DirectorySeparatorChar;
        long total = Math.Max(1, entries.Sum(e => e.Length)), done = 0;
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(dest, e.FullName));
            if (!target.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("The archive has a file outside its folder: " + e.FullName);
            if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, overwrite: true);
            done += e.Length;
            progress.Report((double)done / total);
        }
        return Path.Combine(dir, "Larp");
    }
}

/// <summary>larp's own commands the setup uses: the NVIDIA shader heap and the first-launch marker.</summary>
public static class LarpTools
{
    public static async Task<int> HeapMiB(PackagePaths paths)
    {
        var (_, output) = await GameRunner.Capture(paths, ["nv-profile"]);
        var m = Regex.Match(output, @"shader heap (\d+) MiB");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    /// <summary>Runs `larp nv-profile --mb` as administrator. Returns null on success or the reason it didn't run.</summary>
    public static async Task<string?> SetHeap(PackagePaths paths, int mb)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(paths.LarpExe, $"nv-profile --mb {mb}")
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = paths.Root,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            });
            if (p == null) return "larp didn't start.";
            GameRunner.ToolPids[p.Id] = 0;
            await p.WaitForExitAsync();
            GameRunner.ToolPids.TryRemove(p.Id, out _);
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Windows permission was declined.";
        }
    }

    /// <summary>The first start compiled every pipeline: larp logs it, and the cache holds them.</summary>
    public static bool FirstLaunchDone(PackagePaths paths)
    {
        try
        {
            if (File.Exists(paths.PlayLog))
            {
                using var fs = new FileStream(paths.PlayLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs);
                if (r.ReadToEnd().Contains("every queued one is made", StringComparison.Ordinal)) return true;
            }
        }
        catch { }
        var pipelines = Path.Combine(paths.Cache, "pipelines");
        return Directory.Exists(pipelines) && Directory.EnumerateFiles(pipelines, "*", SearchOption.AllDirectories).Take(50).Count() >= 50;
    }

    public static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.EnumerateDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Copies saves and storage from another port into Larp, moving any existing Larp saves to a backup first.</summary>
    public static string ImportSaves(PackagePaths paths, string src)
    {
        if (!Directory.Exists(Path.Combine(src, "saves")) && Directory.Exists(Path.Combine(src, PackagePaths.TitleId, "saves")))
            src = Path.Combine(src, PackagePaths.TitleId);
        if (!Directory.Exists(Path.Combine(src, "saves"))) throw new IOException("That folder has no saves folder in it.");
        var dst = Path.Combine(paths.Data, PackagePaths.TitleId);
        Directory.CreateDirectory(dst);
        if (Directory.Exists(Path.Combine(dst, "saves")) || Directory.Exists(Path.Combine(dst, "storage")))
        {
            var backup = Path.Combine(dst, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(backup);
            foreach (var d in new[] { "saves", "storage" })
                if (Directory.Exists(Path.Combine(dst, d))) Directory.Move(Path.Combine(dst, d), Path.Combine(backup, d));
        }
        CopyDir(Path.Combine(src, "saves"), Path.Combine(dst, "saves"));
        if (Directory.Exists(Path.Combine(src, "storage"))) CopyDir(Path.Combine(src, "storage"), Path.Combine(dst, "storage"));
        return Path.Combine(dst, "saves");
    }
}

/// <summary>How far the guided setup has got, kept in launcher\setup.json inside the package.</summary>
public static class SetupState
{
    public sealed class Data
    {
        public bool Completed { get; set; }
        public int Reached { get; set; }
        public string? CompletedAt { get; set; }
    }

    static string FileOf(PackagePaths p) => Path.Combine(p.LauncherDir, "setup.json");

    public static Data Load(PackagePaths p)
    {
        try { return File.Exists(FileOf(p)) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(FileOf(p))) ?? new() : new(); }
        catch { return new(); }
    }

    public static void Save(PackagePaths p, Data d)
    {
        Directory.CreateDirectory(p.LauncherDir);
        File.WriteAllText(FileOf(p), JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
    }
}
