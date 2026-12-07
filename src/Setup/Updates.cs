// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpLauncher;

/// <summary>Version strings as larp and the launcher tag them: v1.2.0, v1.1.12-amd.2.</summary>
public static class Versions
{
    public static Version? Parse(string? tag)
    {
        var m = Regex.Match(tag ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return null;
        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    public static bool Newer(string? candidate, string? current)
    {
        var a = Parse(candidate);
        var b = Parse(current);
        return a != null && (b == null || a > b);
    }
}

/// <summary>
/// Updates the installed larp package in place from the newest FULL zip. The player's files stay: game-dir.txt,
/// options.ini, controls.ini, data\, cache\, logs\, mods\, mfg\ and the launcher's own launcher\ folder. The old
/// bin\ is kept in launcher\backup\ until the next update, and put back if anything fails.
/// </summary>
public static class LarpUpdate
{
    /// <summary>Top-level names an update never replaces or removes.</summary>
    public static readonly string[] Kept =
    [
        "data", "cache", "logs", "mods", "mfg", "launcher", "game-dir.txt", "options.ini", "controls.ini", "LarpLauncher.exe",
    ];

    public static string InstalledTag(PackagePaths paths) => LarpDocs.Tag(paths) ?? "";

    public static string Flavor(PackagePaths paths) =>
        InstallRecord.Load(paths)?.Flavor is { Length: > 0 } f ? f : paths.BuildFlavor();

    /// <summary>The newest release when it is newer than the installed one, else null.</summary>
    public static async Task<ReleaseAsset?> Available(PackagePaths paths, CancellationToken ct)
    {
        var latest = await Installer.FindLatest(Flavor(paths), ct);
        return Versions.Newer(latest.Tag, InstalledTag(paths)) ? latest : null;
    }

    public static async Task Apply(PackagePaths paths, ReleaseAsset asset, IProgress<(string Step, double Fraction)> progress, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(paths.Root)!;
        var work = Path.Combine(parent, $".larp-update-{DateTime.Now:yyyyMMddHHmmss}");
        var zip = Path.Combine(work, asset.Name + ".part");
        var backupRoot = Path.Combine(paths.LauncherDir, "backup");
        var oldVersion = paths.BuildVersion() is { Length: > 0 } v ? "v" + v : "previous";
        var backupBin = Path.Combine(backupRoot, "bin-" + oldVersion);
        bool binMoved = false;
        try
        {
            Directory.CreateDirectory(work);
            progress.Report(("Downloading " + asset.Tag, 0));
            var sha = await Installer.Download(asset, zip, new Progress<(long Done, long Total)>(p =>
                progress.Report(("Downloading " + asset.Tag, 0.8 * p.Done / Math.Max(1, p.Total)))), ct);
            if (asset.Sha256 != null && !sha.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The download failed its checksum. Nothing was changed.");

            progress.Report(("Unpacking", 0.8));
            var fresh = await Task.Run(() => Installer.Extract(zip, work, new Progress<double>(f => progress.Report(("Unpacking", 0.8 + 0.15 * f))), ct), ct);
            if (!File.Exists(Path.Combine(fresh, "bin", "larp.exe"))) throw new IOException("The download has no bin\\larp.exe. Nothing was changed.");
            ct.ThrowIfCancellationRequested();

            // From here the package changes: bin\ is swapped whole (no stale shaders or DLLs left behind).
            progress.Report(("Installing", 0.95));
            if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, true);
            Directory.CreateDirectory(backupRoot);
            Directory.Move(paths.Bin, backupBin);
            binMoved = true;
            Directory.Move(Path.Combine(fresh, "bin"), paths.Bin);

            foreach (var entry in Directory.EnumerateFileSystemEntries(fresh))
            {
                var name = Path.GetFileName(entry);
                if (name.Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;
                var target = Path.Combine(paths.Root, name);
                bool kept = Kept.Contains(name, StringComparer.OrdinalIgnoreCase);
                if (Directory.Exists(entry))
                {
                    if (kept && Directory.Exists(target)) continue;
                    LarpTools.CopyDir(entry, target);
                }
                else
                {
                    // A file the player owns (options.ini) is only added when they don't have one yet.
                    if (kept && File.Exists(target)) continue;
                    File.Copy(entry, target, true);
                }
            }
            binMoved = false;
            InstallRecord.Write(paths, asset, sha, "update");
            progress.Report(("Updated to " + asset.Tag, 1));
        }
        catch
        {
            if (binMoved)
            {
                try
                {
                    if (Directory.Exists(paths.Bin)) Directory.Delete(paths.Bin, true);
                    Directory.Move(backupBin, paths.Bin);
                }
                catch { /* the backup stays in launcher\backup for a manual restore */ }
            }
            throw;
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
        }
    }
}

/// <summary>
/// The launcher updates itself: a newer LarpLauncher.exe from its GitHub release replaces the running one, which
/// Windows allows by renaming it first. A newer copy started from anywhere else installs itself into the package
/// the same way. Profiles and settings live in the package's launcher\ folder, so nothing moves.
/// </summary>
public static class LauncherUpdate
{
    const string Api = "https://api.github.com/repos/papasmurph0/larp-launcher/releases/latest";
    const string AssetName = "LarpLauncher.exe";
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LarpLauncher/" + ProblemReport.LauncherVersion);
        return c;
    }

    public sealed record Release(string Tag, string Url, string? Sha256);

    public static async Task<Release?> Available(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(Api, ct));
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Versions.Newer(tag, ProblemReport.LauncherVersion)) return null;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            string? sha = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()!.StartsWith("sha256:")
                ? d.GetString()!["sha256:".Length..] : null;
            return new Release(tag, a.GetProperty("browser_download_url").GetString()!, sha);
        }
        return null;
    }

    /// <summary>Downloads, checks and swaps in the new exe, then starts it. The caller shuts down after.</summary>
    public static async Task Apply(Release r, CancellationToken ct)
    {
        var self = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find the launcher's own file.");
        var fresh = self + ".new";
        var old = self + ".old";
        using (var resp = await Http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(fresh);
            await src.CopyToAsync(dst, ct);
        }
        var sha = Integrity.Sha256(fresh);
        if (r.Sha256 != null && !sha.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(fresh);
            throw new IOException("The launcher download failed its checksum. Nothing was changed.");
        }
        if (File.Exists(old)) File.Delete(old);
        File.Move(self, old);
        try { File.Move(fresh, self); }
        catch { File.Move(old, self); throw; }
        Restart(self);
    }

    static void Restart(string exe)
    {
        var args = Environment.GetCommandLineArgs().Skip(1).Select(a => a.Contains(' ') ? $"\"{a}\"" : a);
        Process.Start(new ProcessStartInfo(exe, string.Join(" ", args)) { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Left over from the last self-update.</summary>
    public static void CleanUp()
    {
        try { if (Environment.ProcessPath is { } self && File.Exists(self + ".old")) File.Delete(self + ".old"); } catch { }
    }

    /// <summary>
    /// When this copy runs from outside the package (a fresh download) and is newer than the copy in it, it replaces
    /// that copy and the shortcuts keep pointing at the package. True when it did.
    /// </summary>
    public static bool AdoptInto(PackagePaths paths)
    {
        var self = Environment.ProcessPath;
        var installed = Path.Combine(paths.Root, "LarpLauncher.exe");
        if (self == null || string.Equals(Path.GetFullPath(self), Path.GetFullPath(installed), StringComparison.OrdinalIgnoreCase)) return false;
        if (!File.Exists(installed)) return false;   // the player runs it from elsewhere on purpose
        {
            var theirs = FileVersionInfo.GetVersionInfo(installed);
            var mine = Versions.Parse(ProblemReport.LauncherVersion);
            var other = new Version(theirs.FileMajorPart, theirs.FileMinorPart, theirs.FileBuildPart);
            if (mine == null || mine <= other) return false;
        }
        try
        {
            AppInstall.Register(paths);
            return true;
        }
        catch { return false; }
    }
}
