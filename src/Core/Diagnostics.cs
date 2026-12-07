// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpLauncher;

/// <summary>Which larp release asset this package came from, kept in launcher\install.json.</summary>
public sealed class InstallRecord
{
    public string Tag { get; set; } = "";
    public string Asset { get; set; } = "";
    public string ZipSha256 { get; set; } = "";
    public string LarpExeSha256 { get; set; } = "";
    /// <summary>"nvidia" or "amd".</summary>
    public string Flavor { get; set; } = "";
    /// <summary>"download", "update" or "existing" (a folder the player already had).</summary>
    public string Source { get; set; } = "";
    public string InstalledAt { get; set; } = "";

    static string FileOf(PackagePaths p) => Path.Combine(p.LauncherDir, "install.json");

    public static InstallRecord? Load(PackagePaths p)
    {
        try { return File.Exists(FileOf(p)) ? JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(FileOf(p))) : null; }
        catch { return null; }
    }

    public void Save(PackagePaths p)
    {
        Directory.CreateDirectory(p.LauncherDir);
        File.WriteAllText(FileOf(p), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Records a package the launcher unpacked from a release asset.</summary>
    public static void Write(PackagePaths p, ReleaseAsset asset, string zipSha, string source)
    {
        new InstallRecord
        {
            Tag = asset.Tag, Asset = asset.Name, ZipSha256 = zipSha.ToUpperInvariant(), Flavor = asset.Flavor, Source = source,
            LarpExeSha256 = Integrity.Sha256(p.LarpExe), InstalledAt = DateTime.Now.ToString("s"),
        }.Save(p);
    }
}

public enum PackageState { Official, Modified, Unverified, Broken }

/// <summary>Is the package what the larp release shipped?</summary>
public sealed class Integrity
{
    public PackageState State { get; init; }
    public string Summary { get; init; } = "";
    public string LarpExeSha256 { get; init; } = "";
    public List<string> Missing { get; init; } = [];

    /// <summary>Parts of a FULL package the launcher and larp need.</summary>
    public static readonly string[] Required = [@"bin\larp.exe", @"bin\launch.ps1", @"bin\shader-replace", @"bin\dlss", @"bin\fsr"];

    public static string Sha256(string file)
    {
        try
        {
            using var fs = File.OpenRead(file);
            return Convert.ToHexString(SHA256.HashData(fs));
        }
        catch { return ""; }
    }

    static readonly Dictionary<string, (DateTime, long, Integrity)> cache = new(StringComparer.OrdinalIgnoreCase);

    public static Integrity Check(PackagePaths paths)
    {
        var fi = new FileInfo(paths.LarpExe);
        var stamp = fi.Exists ? (fi.LastWriteTimeUtc, fi.Length) : (DateTime.MinValue, 0L);
        lock (cache)
            if (cache.TryGetValue(paths.Root, out var c) && c.Item1 == stamp.Item1 && c.Item2 == stamp.Item2) return c.Item3;

        var missing = Required.Where(r => !File.Exists(Path.Combine(paths.Root, r)) && !Directory.Exists(Path.Combine(paths.Root, r))).ToList();
        var sha = Sha256(paths.LarpExe);
        var stated = paths.BuildSha256();
        var rec = InstallRecord.Load(paths);
        Integrity result;
        if (missing.Count > 0)
            result = new() { State = PackageState.Broken, Missing = missing, LarpExeSha256 = sha, Summary = "missing " + string.Join(", ", missing) };
        else if (stated.Length > 0 && sha == stated)
            result = new() { State = PackageState.Official, LarpExeSha256 = sha, Summary = "larp.exe matches BUILD.txt" };
        else if (stated.Length > 0)
            result = new() { State = PackageState.Modified, LarpExeSha256 = sha, Summary = "larp.exe differs from the one BUILD.txt names" };
        else if (rec != null && rec.LarpExeSha256.Length > 0 && sha == rec.LarpExeSha256)
            result = new() { State = PackageState.Official, LarpExeSha256 = sha, Summary = $"larp.exe is the one {rec.Asset} installed" };
        else
            result = new() { State = PackageState.Unverified, LarpExeSha256 = sha, Summary = "BUILD.txt names no larp.exe checksum" };
        lock (cache) cache[paths.Root] = (stamp.Item1, stamp.Item2, result);
        return result;
    }
}

/// <summary>Who a failed run belongs to.</summary>
public enum Side { None, Launcher, Larp, Unclear }

public sealed record Verdict(Side Owner, string Title, string Why)
{
    public string OwnerText => Owner switch
    {
        Side.Launcher => "launcher", Side.Larp => "larp", Side.Unclear => "not yet known", _ => "none",
    };
}

/// <summary>What happened at the last run, kept in launcher\last-run.json for the report.</summary>
public sealed class RunRecord
{
    /// <summary>"profile" or "stock".</summary>
    public string Kind { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Console { get; set; } = "";
    public string Started { get; set; } = "";
    public double Minutes { get; set; }
    public int? ExitCode { get; set; }
    public bool LogWritten { get; set; }
    public bool StartFailed { get; set; }
    public string StartError { get; set; } = "";
    public int Differences { get; set; }

    static string FileOf(PackagePaths p, string kind) => Path.Combine(p.LauncherDir, $"last-{kind}-run.json");

    public static RunRecord? Load(PackagePaths p, string kind)
    {
        try { return File.Exists(FileOf(p, kind)) ? JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(FileOf(p, kind))) : null; }
        catch { return null; }
    }

    public void Save(PackagePaths p)
    {
        try
        {
            Directory.CreateDirectory(p.LauncherDir);
            File.WriteAllText(FileOf(p, Kind), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public bool Failed => StartFailed || ExitCode is not (null or 0);
}

/// <summary>
/// Decides whether a failure is the launcher's or larp's. The rule: larp only owns a failure a stock launch
/// (bin\launch.ps1, what series-x.cmd and series-s.cmd run) of an unmodified package also has.
/// </summary>
public static class Boundary
{
    public static Verdict Judge(PackagePaths paths, RunRecord? run, RunRecord? stock, Integrity integrity, StockLaunch launch)
    {
        if (run == null && stock == null) return new(Side.None, "No run yet", "");
        if (run is { StartFailed: true })
            return new(Side.Launcher, "The launcher could not start larp", run.StartError);
        if (integrity.State == PackageState.Broken)
            return new(Side.Launcher, "The Larp folder is incomplete", integrity.Summary + ". Update or reinstall larp from Settings.");

        var last = new[] { run, stock }.Where(r => r != null).OrderByDescending(r => r!.Started, StringComparer.Ordinal).First()!;
        if (!last.Failed) return new(Side.None, "Last run ended normally", "");

        if (last.Kind == "profile" && !last.LogWritten)
            return new(Side.Launcher, "larp wrote no log", "The launcher's command never reached larp. Test with the stock launch to confirm.");

        bool modified = integrity.State == PackageState.Modified;
        bool stockFails = stock is { Failed: true, LogWritten: true };
        bool stockOk = stock is { Failed: false } && stock.Minutes >= 2;

        if (stockFails && !modified)
            return new(Side.Larp, "larp fails on a stock launch too",
                "bin\\launch.ps1 failed as well, with none of the launcher's settings. Report it to larp with the bundle.");
        if (stockFails && modified)
            return new(Side.Unclear, "Fails on stock too, but larp.exe is modified",
                "larp.exe is not the one this release shipped. Reinstall larp in Settings to restore it, then test again.");
        if (stockOk && last.Kind == "profile")
            return new(Side.Launcher, "Stock launch works; this profile fails",
                $"The profile differs from stock in {run!.Differences} place(s). One of them is the likely cause; report it to the launcher.");
        if (last.Kind == "profile" && run!.Differences == 0 && !modified && launch.Drift.Count == 0)
            return new(Side.Larp, "Failed with stock settings",
                "This profile launches exactly as series-x.cmd / series-s.cmd do. Report it to larp with the bundle.");
        return new(Side.Unclear, "Not known yet whose problem this is",
            "Run \"Test with stock launch\" in Settings. If the stock launch fails the same way, it's larp's; if it works, it's the launcher's.");
    }

    /// <summary>Did larp write anything to play.log since <paramref name="since"/>?</summary>
    public static bool LogWritten(PackagePaths paths, DateTime since)
    {
        try
        {
            var f = new FileInfo(paths.PlayLog);
            return f.Exists && f.Length > 0 && f.LastWriteTime >= since.AddSeconds(-2);
        }
        catch { return false; }
    }
}

/// <summary>Builds the problem report: one zip with what larp's maintainers ask for, routed to the right tracker.</summary>
public static class ProblemReport
{
    public const string LauncherIssues = "https://github.com/papasmurph0/larp-launcher/issues/new";
    public const string LarpIssues = "https://github.com/gamingwithhomie/larp/issues/new/choose";

    public static string LauncherVersion =>
        typeof(ProblemReport).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    /// <summary>Removes the Windows user name and profile folder, as larp's zip-logs does.</summary>
    public static string Scrub(string s)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) s = s.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        if (user.Length >= 3) s = Regex.Replace(s, Regex.Escape(user), "<user>", RegexOptions.IgnoreCase);
        return s;
    }

    public static string Text(PackagePaths paths, Profile profile, StockLaunch stock, Verdict verdict, Integrity integrity,
        List<Difference> diff, IEnumerable<string> drift, string gpu)
    {
        var rec = InstallRecord.Load(paths);
        var run = RunRecord.Load(paths, "profile");
        var stockRun = RunRecord.Load(paths, "stock");
        var sb = new StringBuilder();
        sb.AppendLine("## Summary");
        sb.AppendLine($"- Verdict: **{verdict.Title}** (owner: {verdict.OwnerText})");
        if (verdict.Why.Length > 0) sb.AppendLine($"- {verdict.Why}");
        sb.AppendLine();
        sb.AppendLine("## larp package");
        sb.AppendLine($"- BUILD.txt: `{paths.BuildInfo()}`");
        sb.AppendLine($"- Release asset: `{(rec?.Asset is { Length: > 0 } a ? a : "unknown (folder not installed by the launcher)")}`" +
                      (rec?.Tag is { Length: > 0 } t ? $", tag `{t}`" : ""));
        if (rec?.ZipSha256 is { Length: > 0 } z) sb.AppendLine($"- Asset SHA-256: `{z}`");
        sb.AppendLine($"- larp.exe SHA-256: `{integrity.LarpExeSha256}` ({integrity.State}: {integrity.Summary})");
        sb.AppendLine();
        sb.AppendLine("## Launch");
        sb.AppendLine($"- Launcher: LARP Launcher {LauncherVersion} (https://github.com/papasmurph0/larp-launcher)");
        sb.AppendLine($"- Profile: {profile.Name}, {(profile.Console == "series-s" ? "Series S" : "Series X")}");
        sb.AppendLine($"- Differences from a stock launch (bin\\launch.ps1): {(diff.Count == 0 ? "none" : diff.Count.ToString())}");
        foreach (var d in diff) sb.AppendLine($"  - {d.What}: stock `{d.Stock}`, profile `{d.Profile}`");
        var driftList = drift.ToList();
        if (driftList.Count > 0)
        {
            sb.AppendLine("- Launcher vs this larp version:");
            foreach (var d in driftList) sb.AppendLine($"  - {d}");
        }
        sb.AppendLine();
        sb.AppendLine("## Runs");
        foreach (var (name, r) in new[] { ("Last launcher run", run), ("Last stock run (bin\\launch.ps1)", stockRun) })
        {
            if (r == null) { sb.AppendLine($"- {name}: none"); continue; }
            var code = r.StartFailed ? "did not start: " + r.StartError : r.ExitCode is int c ? ExitText(c) : "unknown";
            sb.AppendLine($"- {name}: {r.Started}, {r.Console}, {r.Minutes:0.#} min, exit {code}, log {(r.LogWritten ? "written" : "empty")}");
        }
        sb.AppendLine();
        sb.AppendLine("## System");
        sb.AppendLine($"- GPU: {gpu}");
        sb.AppendLine($"- Windows: {Environment.OSVersion.Version}");
        sb.AppendLine();
        sb.AppendLine("## Exact launcher command");
        sb.AppendLine("```");
        var title = Path.Combine(paths.ReadGameDir(), PackagePaths.TitleExeName);
        sb.AppendLine(LaunchPlan.Preview(paths, profile, title).TrimEnd());
        sb.AppendLine("```");
        return Scrub(sb.ToString());
    }

    public static string ExitText(int code) =>
        code is < 0 or > 0xFFFF ? $"{code} (0x{unchecked((uint)code):X8})" : code.ToString();

    /// <summary>Writes logs\larp-launcher-report-&lt;time&gt;.zip: report.md, profile.json and larp's own zip-logs bundle.</summary>
    public static string Write(PackagePaths paths, string report, Profile profile, string? zipLogs)
    {
        Directory.CreateDirectory(paths.Logs);
        var file = Path.Combine(paths.Logs, $"larp-launcher-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            var e = zip.CreateEntry(name);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Add("report.md", report);
        Add("profile.json", Scrub(JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true })));
        if (zipLogs != null && File.Exists(zipLogs)) zip.CreateEntryFromFile(zipLogs, Path.GetFileName(zipLogs));
        return file;
    }

    /// <summary>The newest larp-logs-*.zip that larp zip-logs left in logs\.</summary>
    public static string? NewestZipLogs(PackagePaths paths, DateTime since)
    {
        try
        {
            return new DirectoryInfo(paths.Logs).EnumerateFiles("larp-logs-*.zip")
                .Where(f => f.LastWriteTime >= since.AddSeconds(-5)).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName;
        }
        catch { return null; }
    }

    /// <summary>A new-issue link for the launcher's tracker with the summary filled in (larp's uses its own forms).</summary>
    public static string LauncherIssueUrl(Verdict v, string report)
    {
        var body = report.Length > 5000 ? report[..5000] + "\n\n(cut; the full report is in the zip)" : report;
        return LauncherIssues + "?title=" + Uri.EscapeDataString(v.Title) + "&body=" + Uri.EscapeDataString(body);
    }
}
