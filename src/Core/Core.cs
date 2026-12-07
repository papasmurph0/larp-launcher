// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LarpLauncher;

/// <summary>Where everything lives inside the larp package folder (the one holding bin\larp.exe).</summary>
public sealed class PackagePaths(string root)
{
    public const string TitleExeName = "game_scarlett_master.exe";
    public const string TitleId = "7952987A";

    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    public string Bin => Path.Combine(Root, "bin");
    public string LarpExe => Path.Combine(Bin, "larp.exe");
    public string GameDirFile => Path.Combine(Root, "game-dir.txt");
    public string OptionsIni => Path.Combine(Root, "options.ini");
    public string ControlsIni => Path.Combine(Root, "controls.ini");
    public string ControlsExample => Path.Combine(Root, "controls.example.ini");
    public string Mods => Path.Combine(Root, "mods");
    public string Logs => Path.Combine(Root, "logs");
    public string PlayLog => Path.Combine(Logs, "play.log");
    public string Cache => Path.Combine(Root, "cache");
    public string Data => Path.Combine(Root, "data");
    public string SettingsIni => Path.Combine(Data, TitleId, "settings.ini");
    public string LauncherDir => Path.Combine(Root, "launcher");
    public string ProfilesDir => Path.Combine(LauncherDir, "profiles");
    public string LauncherJson => Path.Combine(LauncherDir, "launcher.json");
    public string BuildTxt => Path.Combine(Root, "BUILD.txt");

    public static bool IsPackage(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "bin", "larp.exe"));

    /// <summary>Walks up from each start folder looking for the package (also a "Larp" child folder).</summary>
    public static string? Find(IEnumerable<string> starts)
    {
        foreach (var start in starts)
        {
            if (string.IsNullOrWhiteSpace(start) || !Directory.Exists(start)) continue;
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                if (IsPackage(d.FullName)) return d.FullName;
                var nested = Path.Combine(d.FullName, "Larp");
                if (IsPackage(nested)) return nested;
            }
        }
        return null;
    }

    string BuildFirstLine()
    {
        try { return (File.ReadLines(BuildTxt).FirstOrDefault() ?? "").Trim(); }
        catch { return ""; }
    }

    /// <summary>BUILD.txt's first line up to " - ": "larp v1.1.0 [Windows NVIDIA / Stable]", "LARP v1.2.0 (FULL — Windows NVIDIA (main))".</summary>
    public string BuildInfo()
    {
        var line = BuildFirstLine();
        int cut = line.IndexOf(" - ", StringComparison.Ordinal);
        return cut > 0 ? line[..cut].Trim() : line;
    }

    /// <summary>"1.2.0" from BUILD.txt, or "".</summary>
    public string BuildVersion()
    {
        var m = Regex.Match(BuildFirstLine(), @"(?<![A-Za-z])v(\d+(?:\.\d+)+(?:-[A-Za-z0-9.]+)?)");
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>The larp.exe SHA-256 BUILD.txt states (upper-case hex), or "".</summary>
    public string BuildSha256()
    {
        try
        {
            var m = Regex.Match(File.ReadAllText(BuildTxt), @"larp\.exe\s+SHA-256:?\s*([0-9A-Fa-f]{64})", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
        }
        catch { return ""; }
    }

    /// <summary>"amd" or "nvidia": the build BUILD.txt names.</summary>
    public string BuildFlavor()
    {
        try { return Regex.IsMatch(File.ReadAllText(BuildTxt), @"(?<![A-Za-z])AMD(?![A-Za-z])|amd-test|Radeon", RegexOptions.IgnoreCase) ? "amd" : "nvidia"; }
        catch { return "nvidia"; }
    }

    public string ReadGameDir()
    {
        try { return (File.ReadLines(GameDirFile).FirstOrDefault() ?? "").Trim().Trim('﻿', '"').Trim(); }
        catch { return ""; }
    }

    /// <summary>Same format configure.ps1 writes (UTF-8 with BOM, one line).</summary>
    public void WriteGameDir(string dir) => File.WriteAllText(GameDirFile, dir + "\r\n", new UTF8Encoding(true));

    public static bool IsGameDir(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, TitleExeName));
}

/// <summary>
/// A `key = value` file edited in place: comments, order and unknown keys are kept, a changed key
/// rewrites only its own line.
/// </summary>
public sealed class IniDoc
{
    static readonly Regex KeyLine = new(@"^\s*([A-Za-z0-9_.\-]+)\s*=\s*(.*?)\s*$", RegexOptions.Compiled);

    public string FilePath { get; }
    public List<string> Lines { get; }
    readonly string newline;
    readonly bool bom;

    IniDoc(string path, List<string> lines, string newline, bool bom)
    {
        FilePath = path; Lines = lines; this.newline = newline; this.bom = bom;
    }

    /// <summary>Reads <paramref name="path"/>, or the template when the file does not exist yet.</summary>
    public static IniDoc Load(string path, string? templatePath = null)
    {
        string? src = File.Exists(path) ? path : templatePath != null && File.Exists(templatePath) ? templatePath : null;
        if (src == null) return new IniDoc(path, [], "\r\n", false);
        var bytes = File.ReadAllBytes(src);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new IniDoc(path, lines, nl, bom && src == path);
    }

    public static bool TryParse(string line, out string key, out string value)
    {
        int c = line.IndexOfAny([';', '#']);
        var m = KeyLine.Match(c >= 0 ? line[..c] : line);
        key = m.Success ? m.Groups[1].Value : "";
        value = m.Success ? m.Groups[2].Value : "";
        return m.Success;
    }

    int IndexOf(string key)
    {
        for (int i = 0; i < Lines.Count; i++)
            if (TryParse(Lines[i], out var k, out _) && k.Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public string? Get(string key)
    {
        int i = IndexOf(key);
        if (i < 0) return null;
        TryParse(Lines[i], out _, out var v);
        return v;
    }

    public void Set(string key, string value)
    {
        int i = IndexOf(key);
        var line = $"{key} = {value}";
        if (i >= 0) Lines[i] = line; else Lines.Add(line);
    }

    public IEnumerable<(string Key, string Value)> Entries()
    {
        foreach (var l in Lines)
            if (TryParse(l, out var k, out var v)) yield return (k, v);
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var text = string.Join(newline, Lines) + newline;
        File.WriteAllText(FilePath, text, new UTF8Encoding(bom));
    }
}

/// <summary>One launch configuration: how larp is started and which LARP_* switches it gets.</summary>
public sealed class Profile
{
    public string Name { get; set; } = "Default";
    public string Console { get; set; } = "series-x";
    public bool SkipIntro { get; set; } = true;
    public string FrameRate { get; set; } = "60";
    public string StreamBudget { get; set; } = "";
    public string CardBudget { get; set; } = "";
    public Dictionary<string, string> Env { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> DisabledMods { get; set; } = [];
    public string ExtraEnv { get; set; } = "";
    /// <summary>Raised when the profile format changes.</summary>
    public int Version { get; set; }
    public const int CurrentVersion = 3;

    /// <summary>Fields written by another launcher version: kept as they are, so upgrading or going back loses nothing.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public string GetEnv(string key) => Env.TryGetValue(key, out var v) ? v : "";

    public void SetEnv(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) Env.Remove(key); else Env[key] = value.Trim();
    }

    public Profile Clone(string name)
    {
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this))!;
        copy.Name = name;
        copy.Env = new Dictionary<string, string>(copy.Env, StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    /// <summary>
    /// A new profile is a stock launch: the switches the package's launch.ps1 sets and the frame rate and stream
    /// budget of options.ini, nothing more.
    /// </summary>
    public static Profile CreateDefault(string name, string console, StockLaunch stock, IniDoc? options = null)
    {
        var p = new Profile { Name = name, Console = console, Version = CurrentVersion };
        foreach (var kv in stock.Env) p.Env[kv.Key] = kv.Value;
        var fps = options?.Get("frame_rate") ?? stock.Options["frame_rate"];
        var budget = options?.Get("stream_budget") ?? stock.Options["stream_budget"];
        if (fps is "30" or "40" or "60") p.FrameRate = fps;
        if (Regex.IsMatch(budget, @"^[1-9][0-9]{0,6}$")) p.StreamBudget = budget;
        return p;
    }
}

public sealed class LauncherSettings
{
    public string ActiveProfile { get; set; } = "";
    /// <summary>"minimize" (default) or "stay".</summary>
    public string AfterLaunch { get; set; } = "minimize";
    public bool RailCollapsed { get; set; }
}

public sealed class ProfileStore(PackagePaths paths)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public List<Profile> Profiles { get; } = [];
    public LauncherSettings Settings { get; private set; } = new();
    public StockLaunch Stock { get; private set; } = StockLaunch.Read(paths);

    public Profile NewDefault(string name, string console) =>
        Profile.CreateDefault(name, console, Stock, IniDoc.Load(paths.OptionsIni));

    public void Load()
    {
        Stock = StockLaunch.Read(paths);
        Directory.CreateDirectory(paths.ProfilesDir);
        Profiles.Clear();
        foreach (var file in Directory.EnumerateFiles(paths.ProfilesDir, "*.json"))
        {
            try
            {
                var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file));
                if (p == null) continue;
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = Path.GetFileNameWithoutExtension(file);
                p.Env = new Dictionary<string, string>(p.Env ?? [], StringComparer.OrdinalIgnoreCase);
                p.DisabledMods ??= [];
                p.ExtraEnv ??= "";
                // Older profiles keep the values they hold: an upgrade never changes a setting the player has.
                if (p.Version < Profile.CurrentVersion) p.Version = Profile.CurrentVersion;
                Profiles.Add(p);
            }
            catch { /* a broken profile file is skipped, not fatal */ }
        }

        try
        {
            if (File.Exists(paths.LauncherJson))
                Settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(paths.LauncherJson)) ?? new();
        }
        catch { Settings = new(); }

        if (Profiles.Count == 0)
        {
            Seed();
            try { SaveSettings(); } catch { }
        }
        Profiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>First run: one profile per .cmd file (series-x.cmd, series-s.cmd), each a stock launch.</summary>
    void Seed()
    {
        foreach (var (name, console) in new[] { ("Series X", "series-x"), ("Series S", "series-s") })
        {
            var p = NewDefault(name, console);
            Profiles.Add(p);
            Save(p);
        }
        Settings.ActiveProfile = "Series X";
    }

    string FileFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        return Path.Combine(paths.ProfilesDir, (safe.Length == 0 ? "profile" : safe) + ".json");
    }

    public bool NameTaken(string name, Profile? except = null) =>
        Profiles.Any(p => p != except && (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                          || FileFor(p.Name).Equals(FileFor(name), StringComparison.OrdinalIgnoreCase)));

    public void Save(Profile p)
    {
        Directory.CreateDirectory(paths.ProfilesDir);
        File.WriteAllText(FileFor(p.Name), JsonSerializer.Serialize(p, Json));
    }

    public void Add(Profile p)
    {
        Profiles.Add(p);
        Profiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        Save(p);
    }

    public void Rename(Profile p, string newName)
    {
        var old = FileFor(p.Name);
        p.Name = newName;
        Save(p);
        if (!old.Equals(FileFor(newName), StringComparison.OrdinalIgnoreCase) && File.Exists(old)) File.Delete(old);
        Profiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    public void Delete(Profile p)
    {
        var f = FileFor(p.Name);
        if (File.Exists(f)) File.Delete(f);
        Profiles.Remove(p);
    }

    public void SaveSettings()
    {
        Directory.CreateDirectory(paths.LauncherDir);
        File.WriteAllText(paths.LauncherJson, JsonSerializer.Serialize(Settings, Json));
    }
}
