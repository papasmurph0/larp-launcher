// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace LarpLauncher;

/// <summary>
/// What a stock launch does, read from the installed package's own bin\launch.ps1 (the script series-x.cmd and
/// series-s.cmd run). New profiles start from it, and the launcher compares itself to it.
/// </summary>
public sealed class StockLaunch
{
    /// <summary>Switches launch.ps1 sets to a fixed value (LARP_DS_TRIGGERS = 1, ...).</summary>
    public Dictionary<string, string> Env { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Switches launch.ps1 lists as commented-out options.</summary>
    public Dictionary<string, string> OptIn { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>options.ini keys launch.ps1 accepts, with their defaults.</summary>
    public Dictionary<string, string> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool FromPackage { get; private set; }
    /// <summary>Places where launch.ps1 no longer matches what the launcher mirrors.</summary>
    public List<string> Drift { get; } = [];

    /// <summary>Set by the launcher from package paths, not fixed values: not compared.</summary>
    public static readonly string[] Managed = ["LARP_CACHE_DIR", "LARP_DATA_DIR", "LARP_FRAME_RATE", "LARP_DLSS_PATH", "LARP_FSR_PATH"];

    // launch.ps1 as of larp v1.2.0, for a package without one.
    static readonly (string, string)[] Fallback = [("LARP_DS_TRIGGERS", "1"), ("LARP_PROMPTS", "auto"), ("LARP_TRAINER", "1")];

    static readonly Regex SetLine = new(@"^\s*\$env:(LARP_[A-Z0-9_]+)\s*=\s*(.+?)\s*$", RegexOptions.Multiline);
    static readonly Regex OptInLine = new(@"^\s*#\s*\$env:(LARP_[A-Z0-9_]+)\s*=\s*'([^']*)'", RegexOptions.Multiline);
    static readonly Regex Literal = new(@"^'([^']*)'$|^""([^""$`]*)""$");
    static readonly Regex OptTable = new(@"\$opt\s*=\s*@\{([^}]*)\}");
    static readonly Regex OptPair = new(@"([a-z_]+)\s*=\s*'([^']*)'");

    // What Runner.cs reproduces. If launch.ps1 stops containing one of these, the launcher no longer matches it.
    static readonly string[] Mirrored =
    [
        "game-dir.txt", "options.ini", "game_scarlett_master.exe", "'run'", "'--execute'", "'--console', 'series-s'",
        "'--stream-budget'", "'-skipToIIS'", "'--'", "play.log", "Get-ChildItem env:LARP_*",
    ];
    static readonly string[] KnownArgs = ["run", "--execute", "--console", "series-s", "--stream-budget", "--", "-skipToIIS"];

    public static StockLaunch Read(PackagePaths paths)
    {
        var s = new StockLaunch();
        var file = Path.Combine(paths.Bin, "launch.ps1");
        string text;
        try { text = File.ReadAllText(file); }
        catch
        {
            foreach (var (k, v) in Fallback) s.Env[k] = v;
            s.Options["frame_rate"] = "60";
            s.Options["stream_budget"] = "default";
            s.Drift.Add("bin\\launch.ps1 is missing: using larp v1.2.0's defaults.");
            return s;
        }
        s.FromPackage = true;
        s.Parse(text);
        return s;
    }

    void Parse(string text)
    {
        foreach (Match m in SetLine.Matches(text))
        {
            var key = m.Groups[1].Value.ToUpperInvariant();
            if (Managed.Contains(key)) continue;
            var lit = Literal.Match(m.Groups[2].Value);
            if (lit.Success) Env[key] = lit.Groups[1].Success ? lit.Groups[1].Value : lit.Groups[2].Value;
            else Drift.Add($"launch.ps1 sets {key} from an expression ({m.Groups[2].Value}); the launcher doesn't set it.");
        }
        foreach (Match m in OptInLine.Matches(text)) OptIn[m.Groups[1].Value.ToUpperInvariant()] = m.Groups[2].Value;
        foreach (var k in Managed)
            if (!Regex.IsMatch(text, @"\$env:" + k + @"\s*=")) Drift.Add($"launch.ps1 no longer sets {k}; the launcher still does.");

        var opt = OptTable.Match(text);
        if (opt.Success) foreach (Match p in OptPair.Matches(opt.Groups[1].Value)) Options[p.Groups[1].Value] = p.Groups[2].Value;
        foreach (var k in Options.Keys.Where(k => k is not ("frame_rate" or "stream_budget")))
            Drift.Add($"options.ini has a new key, {k}; the launcher doesn't read it.");
        if (!Options.ContainsKey("frame_rate")) Options["frame_rate"] = "60";
        if (!Options.ContainsKey("stream_budget")) Options["stream_budget"] = "default";

        foreach (var token in Mirrored)
            if (!text.Contains(token, StringComparison.Ordinal)) Drift.Add($"launch.ps1 no longer contains {token}.");
        foreach (Match m in Regex.Matches(text, @"\$args_\s*\+?=\s*@?\(([^)]*)\)"))
            foreach (Match a in Regex.Matches(m.Groups[1].Value, @"'(-[^']*|run)'"))
                if (!KnownArgs.Contains(a.Groups[1].Value)) Drift.Add($"launch.ps1 passes {a.Groups[1].Value} to larp; the launcher doesn't.");
    }

    /// <summary>The value a stock launch gives the switch ("" = not set).</summary>
    public string Value(string key) => Env.TryGetValue(key, out var v) ? v : "";
}

/// <summary>A difference between a profile's launch and the stock launch.</summary>
public sealed record Difference(string What, string Stock, string Profile);

public static class StockCompare
{
    /// <summary>Everything a profile's launch does differently from series-x.cmd / series-s.cmd with this options.ini.</summary>
    public static List<Difference> Diff(PackagePaths paths, StockLaunch stock, Profile p)
    {
        var list = new List<Difference>();
        var ini = IniDoc.Load(paths.OptionsIni);
        var fps = ini.Get("frame_rate") ?? stock.Options["frame_rate"];
        var budget = ini.Get("stream_budget") ?? stock.Options["stream_budget"];
        if (p.FrameRate != fps) list.Add(new("Frame rate (options.ini frame_rate)", fps, p.FrameRate));
        var pb = string.IsNullOrWhiteSpace(p.StreamBudget) ? "default" : p.StreamBudget.Trim();
        if (!pb.Equals(budget, StringComparison.OrdinalIgnoreCase)) list.Add(new("Stream budget (options.ini stream_budget)", budget, pb));
        if (!string.IsNullOrWhiteSpace(p.CardBudget)) list.Add(new("--card-budget", "not passed", p.CardBudget.Trim()));
        if (!p.SkipIntro) list.Add(new("Intro video", "skipped (-skipToIIS)", "played"));

        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in p.Env) if (!string.IsNullOrWhiteSpace(kv.Value)) env[kv.Key] = kv.Value.Trim();
        foreach (var (k, v, _, ok) in LaunchPlan.ParseExtra(p.ExtraEnv)) if (ok) env[k] = v;
        foreach (var k in env.Keys.Union(stock.Env.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (StockLaunch.Managed.Contains(k.ToUpperInvariant())) continue;
            var sv = stock.Value(k);
            var pv = env.TryGetValue(k, out var x) ? x : "";
            if (!sv.Equals(pv, StringComparison.OrdinalIgnoreCase)) list.Add(new(k, sv.Length > 0 ? sv : "not set", pv.Length > 0 ? pv : "not set"));
        }
        if (p.DisabledMods.Count > 0) list.Add(new("Mods switched off", "none", string.Join(", ", p.DisabledMods)));
        return list;
    }
}

/// <summary>
/// Pages of larp's own docs for the installed release, fetched once and kept in launcher\larp-docs\&lt;tag&gt;\.
/// The launcher takes its GPU advice and the list of switches from them instead of copying them.
/// GitHub at the installed tag first (by repository number, then by name). When GitHub can't be reached, larp's
/// Radicle mirror gives the newest main branch instead: kept as *.main and replaced by the tag's page once GitHub answers.
/// </summary>
public static class LarpDocs
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LarpLauncher");
        return c;
    }

    public const string EnvFile = "environment-variables.md";
    public const string SetupFile = "setup-and-quickstart.md";

    static string Dir(PackagePaths paths, string tag) => Path.Combine(paths.LauncherDir, "larp-docs", tag);

    /// <summary>The release tag of the installed package: the install record, else BUILD.txt.</summary>
    public static string? Tag(PackagePaths paths)
    {
        var rec = InstallRecord.Load(paths);
        if (!string.IsNullOrEmpty(rec?.Tag)) return rec.Tag;
        var v = paths.BuildVersion();
        return v.Length > 0 ? "v" + v : null;
    }

    /// <summary>The cached page for the installed tag, else the main-branch copy from the mirror, else null.</summary>
    public static string? Cached(PackagePaths paths, string file) => CachedWithSource(paths, file).Text;

    /// <summary>The cached page and where it came from: the tag ("v1.2.0") or "main".</summary>
    public static (string? Text, string Source) CachedWithSource(PackagePaths paths, string file)
    {
        var tag = Tag(paths);
        if (tag == null) return (null, "");
        var f = Path.Combine(Dir(paths, tag), file);
        try
        {
            if (File.Exists(f)) return (File.ReadAllText(f), tag);
            if (File.Exists(f + ".main")) return (File.ReadAllText(f + ".main"), "main");
        }
        catch { }
        return (null, "");
    }

    /// <summary>Fetches the pages for the installed tag that are not cached yet. True when anything new arrived.</summary>
    public static async Task<bool> Refresh(PackagePaths paths)
    {
        var tag = Tag(paths);
        if (tag == null) return false;
        bool got = false;
        foreach (var file in new[] { EnvFile, SetupFile })
        {
            var f = Path.Combine(Dir(paths, tag), file);
            if (File.Exists(f)) continue;
            var text = await FromGitHub(tag, "docs/" + file);
            if (text != null)
            {
                await Save(f, text);
                try { File.Delete(f + ".main"); } catch { }
                got = true;
                continue;
            }
            if (File.Exists(f + ".main")) continue;
            text = await FromRadicle("docs/" + file);
            if (text != null) { await Save(f + ".main", text); got = true; }
        }
        return got;
    }

    static async Task Save(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, text);
    }

    static async Task<string?> FromGitHub(string tag, string path)
    {
        foreach (var url in LarpRepo.FileAt(tag, path))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Accept.ParseAdd("application/vnd.github.raw");
                using var resp = await Http.SendAsync(req);
                if (!resp.IsSuccessStatusCode) continue;
                var text = await resp.Content.ReadAsStringAsync();
                if (text.Length >= 200) return text;
            }
            catch { /* next address */ }
        }
        return null;
    }

    /// <summary>The file at the head of main on larp's Radicle mirror (it has no tags).</summary>
    static async Task<string?> FromRadicle(string path)
    {
        try
        {
            var api = $"{LarpRepo.RadicleNode}/api/v1/repos/{LarpRepo.RadicleId}";
            using var repo = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync(api));
            var head = repo.RootElement.GetProperty("payloads").GetProperty("xyz.radicle.project").GetProperty("meta").GetProperty("head").GetString();
            using var blob = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync($"{api}/blob/{head}/{path}"));
            var text = blob.RootElement.GetProperty("content").GetString();
            return text is { Length: >= 200 } ? text : null;
        }
        catch { return null; }
    }
}

/// <summary>One LARP_* switch as larp's environment-variables.md documents it.</summary>
public sealed record DocSwitch(string Key, string Values, string Default, string Description, string Group)
{
    /// <summary>The listed values when they are plain words (`0`, `1`, `auto`, ...); empty for free text.</summary>
    public List<string> Choices
    {
        get
        {
            var tokens = Regex.Matches(Values, "`([^`]*)`").Select(m => m.Groups[1].Value).ToList();
            if (tokens.Count < 2 || tokens.Any(t => !Regex.IsMatch(t, @"^[A-Za-z0-9_.\-]+$"))) return [];
            if (Regex.Replace(Values, "`[^`]*`", "").Trim(' ', ',', '/').Length > 12) return [];
            return tokens.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public static List<DocSwitch> Parse(string md)
    {
        var list = new List<DocSwitch>();
        string group = "";
        foreach (var raw in md.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("### ")) { group = line[4..].Trim(); continue; }
            if (!line.StartsWith("| `LARP_")) continue;
            var cells = SplitRow(line);
            if (cells.Count < 4) continue;
            var key = Regex.Match(cells[0], "`(LARP_[A-Z0-9_]+)`").Groups[1].Value;
            if (key.Length == 0 || list.Any(d => d.Key == key)) continue;
            list.Add(new DocSwitch(key, cells[1], cells[2], cells[3], group));
        }
        return list;
    }

    /// <summary>Cells of a markdown table row; `\|` is a literal bar.</summary>
    static List<string> SplitRow(string line)
    {
        var cells = new List<string>();
        var cur = new System.Text.StringBuilder();
        for (int i = 1; i < line.Length; i++)
        {
            if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] == '|') { cur.Append('|'); i++; continue; }
            if (line[i] == '|') { cells.Add(cur.ToString().Trim()); cur.Clear(); continue; }
            cur.Append(line[i]);
        }
        return cells;
    }

    /// <summary>Markdown to plain text for a help line.</summary>
    public static string Plain(string md) =>
        Regex.Replace(Regex.Replace(md.Replace("**", "").Replace("<br>", " "), @"\[([^\]]*)\]\([^)]*\)", "$1"), "`", "");
}

/// <summary>The VRAM advice of larp's setup-and-quickstart.md ("Choose series-s.cmd or series-x.cmd by VRAM", shader heap).</summary>
public sealed class GpuAdvice
{
    public sealed record Tier(double MinGb, string Console, string Budget, string Label);

    public List<Tier> Tiers { get; } = [];
    public int HeapLargeMinGb { get; private set; } = 12;
    public int HeapLarge { get; private set; } = 2048;
    public int HeapSmall { get; private set; } = 1024;
    public string Source { get; private set; } = "larp v1.2.0 docs (built in)";

    /// <summary>docs/setup-and-quickstart.md at larp v1.2.0.</summary>
    public static GpuAdvice BuiltIn()
    {
        var a = new GpuAdvice();
        a.Tiers.AddRange([
            new(16, "series-x", "", "16 GB or more"), new(12, "series-s", "", "12 GB"),
            new(8, "series-s", "2500", "8–10 GB"), new(6, "series-s", "1500", "6 GB"),
        ]);
        return a;
    }

    public static GpuAdvice For(PackagePaths? paths)
    {
        var (md, from) = paths == null ? (null, "") : LarpDocs.CachedWithSource(paths, LarpDocs.SetupFile);
        if (md != null)
        {
            try
            {
                var parsed = Parse(md);
                if (parsed.Tiers.Count >= 2)
                {
                    parsed.Source = from == "main" ? "larp docs (main branch, mirror)" : $"larp {from} docs";
                    return parsed;
                }
            }
            catch { }
        }
        return BuiltIn();
    }

    static GpuAdvice Parse(string md)
    {
        var a = new GpuAdvice();
        foreach (var raw in md.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            var gb = Regex.Match(line, @"^\|\s*\*\*(\d+)(?:\s*[–-]\s*(\d+))?\s*GB\*\*");
            if (!gb.Success) continue;
            var cells = line.Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length < 4) continue;
            var console = Regex.Match(cells[2], @"series-[xs]").Value;
            if (console.Length == 0) continue;
            var b = Regex.Match(cells[3], @"stream_budget\s*=\s*(\d+|default)");
            var budget = b.Success && b.Groups[1].Value != "default" ? b.Groups[1].Value : "";
            // "stream_budget = 3000 (if Series X)" on a row that recommends Series S: the budget is for the other choice.
            if (Regex.IsMatch(cells[3], @"if Series X", RegexOptions.IgnoreCase) && console != "series-x") budget = "";
            var lo = int.Parse(gb.Groups[1].Value);
            var label = gb.Groups[2].Success ? $"{lo}–{gb.Groups[2].Value} GB" : lo >= 16 ? $"{lo} GB or more" : $"{lo} GB";
            a.Tiers.Add(new(lo, console, budget, label));
        }
        a.Tiers.Sort((x, y) => y.MinGb.CompareTo(x.MinGb));
        var large = Regex.Match(md, @"For (\d+)\s*GB\+\s*VRAM[\s\S]{0,400}?--mb (\d+)");
        var small = Regex.Match(md, @"For \d+\s*[–-]\s*\d+\s*GB\s*VRAM[\s\S]{0,400}?--mb (\d+)");
        if (large.Success) { a.HeapLargeMinGb = int.Parse(large.Groups[1].Value); a.HeapLarge = int.Parse(large.Groups[2].Value); }
        if (small.Success) a.HeapSmall = int.Parse(small.Groups[1].Value);
        return a;
    }

    /// <summary>Console model and stream budget for this card. Cards report a little under their size (15.9 GB for 16).</summary>
    public (string Console, string Budget, string Why) Recommend(Gpu g)
    {
        var gb = g.VramGb;
        foreach (var t in Tiers)
            if (gb >= t.MinGb - 1) return (t.Console, t.Budget, t.Label);
        var last = Tiers[^1];
        return (last.Console, last.Budget, last.Label);
    }

    public int Heap(Gpu g) => g.VramGb >= HeapLargeMinGb - 1 ? HeapLarge : HeapSmall;
}
