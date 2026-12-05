// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Input;

namespace LarpLauncher;

public enum OptKind { Choice, Toggle, Text }

public sealed record Choice(string Value, string Label);

/// <summary>A LARP_* environment switch the launcher can set. An empty value means "not set".</summary>
public sealed class EnvOpt
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string Help { get; init; } = "";
    public OptKind Kind { get; init; }
    public Choice[] Choices { get; init; } = [];
    /// <summary>Toggle: the value when switched on / off ("" = not set).</summary>
    public string On { get; init; } = "1";
    public string Off { get; init; } = "";
    /// <summary>Value a new profile starts with (what launch.ps1 sets).</summary>
    public string Default { get; init; } = "";
    public Func<string, bool>? Valid { get; init; }
    public string Hint { get; init; } = "";

    public bool IsValid(string v) => string.IsNullOrWhiteSpace(v) || Valid == null || Valid(v.Trim());
}

public static class EnvCatalog
{
    static Func<string, bool> IntRange(int lo, int hi) =>
        v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= lo && n <= hi;

    static Func<string, bool> FloatRange(double lo, double hi) =>
        v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= lo && n <= hi;

    public static readonly EnvOpt DisplayMode = new()
    {
        Key = "LARP_DISPLAY_MODE", Label = "Window mode", Kind = OptKind.Choice,
        Help = "",
        Choices = [new("", "Windowed"), new("borderless", "Borderless fullscreen")],
    };

    public static readonly EnvOpt Language = new()
    {
        Key = "LARP_LANGUAGE", Label = "Overlay language", Kind = OptKind.Choice,
        Help = "",
        Choices =
        [
            new("", "Same as Windows"), new("en", "English"), new("de", "Deutsch"), new("fr", "Français"),
            new("es", "Español"), new("pl", "Polski"), new("pt-BR", "Português (Brasil)"), new("tr", "Türkçe"),
            new("zh-CN", "简体中文"), new("zh-TW", "繁體中文"),
        ],
    };

    public static readonly EnvOpt DarkTitle = new()
    {
        Key = "LARP_DARK_TITLE", Label = "Title bar", Kind = OptKind.Choice,
        Help = "",
        Choices = [new("", "Follow Windows"), new("1", "Dark"), new("0", "Light")],
    };

    public static readonly EnvOpt PerfOverlay = new()
    {
        Key = "LARP_PERF_OVERLAY", Label = "Show performance panel", Kind = OptKind.Toggle,
        Help = "",
    };

    public static readonly EnvOpt Hdr = new()
    {
        Key = "LARP_HDR", Label = "HDR10 output", Kind = OptKind.Toggle,
        Help = "",
    };

    public static readonly EnvOpt HdrMaxNits = new()
    {
        Key = "LARP_HDR_MAX_NITS", Label = "HDR peak brightness (nits)", Kind = OptKind.Text,
        Help = "200–10000. Empty reads the display.",
        Valid = IntRange(200, 10000), Hint = "auto",
    };

    public static readonly EnvOpt HdrPaperWhite = new()
    {
        Key = "LARP_HDR_PAPER_WHITE", Label = "HDR UI brightness (nits)", Kind = OptKind.Text,
        Help = "80–500.",
        Valid = IntRange(80, 500), Hint = "150",
    };

    public static readonly EnvOpt MfgUnlocker = new()
    {
        Key = "LARP_MFG_UNLOCKER", Label = "Unlock DLSS frame generation", Kind = OptKind.Toggle,
        Help = "Unofficial mod (MFG Unlocker). Downloads when switched on.",
    };

    public static readonly EnvOpt FgHudless = new()
    {
        Key = "LARP_FG_HUDLESS", Label = "Keep HUD out of frame generation", Kind = OptKind.Toggle, On = "", Off = "0",
        Help = "",
    };

    public static readonly EnvOpt DlssPreset = new()
    {
        Key = "LARP_DLSS_PRESET", Label = "DLSS model", Kind = OptKind.Choice,
        Help = "",
        Choices =
        [
            new("", "Newest (recommended)"),
            new("L", "Newest, tuned for Ultra Performance"),
            new("K", "Previous generation: faster on RTX 20 and 30"),
            new("J", "Previous generation: sharper, less stable"),
        ],
    };

    public static readonly EnvOpt Cvv = new()
    {
        Key = "LARP_CVV", Label = "Fast uploads to the graphics card (NVIDIA)", Kind = OptKind.Toggle, Default = "1",
        Help = "larp uses it only on cards that need it.",
    };

    public static readonly EnvOpt Controls = new()
    {
        Key = "LARP_CONTROLS", Label = "Input mode", Kind = OptKind.Choice,
        Help = "",
        Choices = [new("", "Automatic"), new("mnk", "Keyboard & mouse only"), new("pad", "Controller only")],
    };

    public static readonly EnvOpt Prompts = new()
    {
        Key = "LARP_PROMPTS", Label = "Button prompts", Kind = OptKind.Choice,
        Help = "",
        Choices =
        [
            new("", "Automatic"), new("playstation", "PlayStation symbols"),
            new("keys", "Keyboard keys"), new("xbox", "Xbox buttons"),
        ],
    };

    public static readonly EnvOpt MouseCamera = new()
    {
        Key = "LARP_MOUSE_CAMERA", Label = "Direct 1:1 mouse camera", Kind = OptKind.Toggle, On = "direct",
        Help = "",
    };

    public static readonly EnvOpt MouseCameraSens = new()
    {
        Key = "LARP_MOUSE_CAMERA_SENS", Label = "Direct camera speed", Kind = OptKind.Text,
        Help = "0.00005–0.05.",
        Valid = FloatRange(0.00005, 0.05), Hint = "0.0015",
    };

    public static readonly EnvOpt MapMouse = new()
    {
        Key = "LARP_MAP_MOUSE", Label = "Mouse on the world map", Kind = OptKind.Toggle, On = "", Off = "0",
        Help = "",
    };

    public static readonly EnvOpt DualSense = new()
    {
        Key = "LARP_DUALSENSE", Label = "Native PlayStation support", Kind = OptKind.Choice,
        Help = "",
        Choices = [new("", "Automatic"), new("0", "Off (ignore PlayStation pads)")],
    };

    public static readonly EnvOpt DsTriggers = new()
    {
        Key = "LARP_DS_TRIGGERS", Label = "DualSense adaptive triggers", Kind = OptKind.Toggle, Default = "1",
        Help = "",
    };

    public static readonly EnvOpt DsLightbar = new()
    {
        Key = "LARP_DS_LIGHTBAR", Label = "DualSense light bar colour", Kind = OptKind.Text,
        Valid = v => Regex.IsMatch(v, "^([0-9A-Fa-f]{6}|off)$"),
    };

    public static readonly EnvOpt LoadMods = new()
    {
        Key = "LARP_NO_MODS", Label = "Load mods", Kind = OptKind.Toggle, On = "", Off = "1",
        Help = "",
    };

    public static readonly EnvOpt Trainer = new()
    {
        Key = "LARP_TRAINER", Label = "Z-ROX trainer support", Kind = OptKind.Toggle, Default = "1",
        Help = "",
    };

    public static readonly EnvOpt HostName = new()
    {
        Key = "LARP_HOST_NAME", Label = "Program name shown to mods", Kind = OptKind.Text,
        Help = "e.g. host.exe",
        Valid = v => Regex.IsMatch(v, @"^[^\\/:*?""<>|]+$"),
    };

    public static readonly EnvOpt PreloadThreads = new()
    {
        Key = "LARP_PRELOAD_THREADS", Label = "Shader compile threads", Kind = OptKind.Choice,
        Help = "",
        Choices =
        [
            new("", "Default (high, 75% of cores)"), new("low", "Low (25%)"), new("medium", "Medium (50%)"),
            new("high", "High (75%)"), new("max", "Max (all cores)"),
        ],
    };

    public static readonly EnvOpt PipelineWait = new()
    {
        Key = "LARP_PIPELINE_WAIT_MS", Label = "Pipeline wait per frame (ms)", Kind = OptKind.Text,
        Help = "0–100. Try 8.",
        Valid = IntRange(0, 100), Hint = "off",
    };

    public static readonly EnvOpt DsWorkers = new()
    {
        Key = "LARP_DSTORAGE_WORKERS", Label = "DirectStorage workers", Kind = OptKind.Text,
        Help = "1–64.",
        Valid = IntRange(1, 64), Hint = "auto",
    };

    public static readonly EnvOpt DsStaging = new()
    {
        Key = "LARP_DSTORAGE_STAGING_MB", Label = "DirectStorage staging (MB)", Kind = OptKind.Text,
        Help = "16–512.",
        Valid = IntRange(16, 512), Hint = "32",
    };

    public static readonly EnvOpt NoAdvisor = new()
    {
        Key = "LARP_NO_ADVISOR", Label = "Hide start-up advice", Kind = OptKind.Toggle,
        Help = "",
    };

    public static readonly EnvOpt AmdGlass = new()
    {
        Key = "LARP_AMD_GLASS_PREPASS", Label = "AMD: keep breakable-glass shader", Kind = OptKind.Toggle,
        Help = "",
    };

    public static readonly EnvOpt LeaveOut = new()
    {
        Key = "LARP_LEAVE_OUT", Label = "Skip shaders", Kind = OptKind.Text,
        Help = "16-digit hashes, comma-separated.",
        Valid = v => Regex.IsMatch(v, @"^[0-9A-Fa-f]{16}(\s*,\s*[0-9A-Fa-f]{16})*$"),
    };

    public static readonly EnvOpt D3D12Debug = new()
    {
        Key = "LARP_D3D12_DEBUG", Label = "D3D12 debug layer", Kind = OptKind.Toggle,
        Help = "",
    };

    public static readonly EnvOpt[] All =
    [
        DisplayMode, Language, DarkTitle, PerfOverlay, Hdr, HdrMaxNits, HdrPaperWhite, MfgUnlocker, FgHudless,
        DlssPreset, Cvv, Controls, Prompts, MouseCamera, MouseCameraSens, MapMouse, DualSense, DsTriggers,
        DsLightbar, LoadMods, Trainer, HostName, PreloadThreads, PipelineWait, DsWorkers, DsStaging, NoAdvisor,
        AmdGlass, LeaveOut, D3D12Debug,
    ];
}

/// <summary>One option of the game's data\7952987A\settings.ini, described by the comments above it.</summary>
public sealed class GameSetting
{
    public string Section { get; init; } = "";
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
    public string Applies { get; init; } = "";
    public string? EnvOverride { get; init; }
    public List<string> Values { get; init; } = [];
    public string Value { get; set; } = "default";

    public static List<GameSetting> Parse(IniDoc doc)
    {
        var list = new List<GameSetting>();
        var comments = new List<string>();
        string section = "";
        foreach (var raw in doc.Lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) { comments.Clear(); continue; }
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); comments.Clear(); continue; }
            if (line.StartsWith(';') || line.StartsWith('#')) { comments.Add(line.TrimStart(';', '#').Trim()); continue; }
            if (!IniDoc.TryParse(line, out var key, out var value)) continue;

            var valuesLine = comments.FirstOrDefault(c => c.StartsWith("Values:", StringComparison.OrdinalIgnoreCase));
            var desc = string.Join(" ", comments.Where(c => c != valuesLine));
            string label = key, rest = desc;
            int dot = desc.IndexOf(". ", StringComparison.Ordinal);
            if (dot > 0) { label = desc[..dot]; rest = desc[(dot + 2)..]; }
            else if (desc.Length > 0) { label = desc.TrimEnd('.'); rest = ""; }

            var values = new List<string>();
            string applies = "";
            string? env = null;
            if (valuesLine != null)
            {
                var text = valuesLine["Values:".Length..].Trim();
                int end = text.IndexOf(". ", StringComparison.Ordinal);
                var listText = end >= 0 ? text[..end] : text.TrimEnd('.');
                values = listText.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                if (end >= 0)
                {
                    var tail = text[(end + 2)..];
                    var m = Regex.Match(tail, @"(LARP_[A-Z0-9_]+) wins over it\.?");
                    if (m.Success) { env = m.Groups[1].Value; tail = tail.Remove(m.Index, m.Length); }
                    applies = tail.Trim();
                }
            }
            if (!values.Contains("default", StringComparer.OrdinalIgnoreCase)) values.Insert(0, "default");

            list.Add(new GameSetting
            {
                Section = section, Key = key, Label = label, Description = rest, Applies = applies,
                EnvOverride = env, Values = values, Value = value,
            });
            comments.Clear();
        }
        return list;
    }
}

public static class Catalog
{
    /// <summary>One plain line per known graphics setting; untested keys fall back to the game's own comment.</summary>
    public static readonly Dictionary<string, string> GraphicsHelp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["language"] = "",
        ["resolution"] = "The size the game draws at. Applies at the next start.",
        ["frame_rate"] = "The game's frame cap.",
        ["upscaler"] = "DLSS or FSR in place of the game's own upscaling.",
        ["upscaler_mode"] = "Quality looks sharpest; Performance runs fastest.",
        ["upscaler_sharpening"] = "",
        ["exposure"] = "",
        ["frame_generation"] = "Extra frames between real ones. Needs DLSS or FSR.",
        ["frame_generator"] = "",
        ["reflex"] = "Lower input lag on NVIDIA cards.",
        ["texture_detail"] = "Lower it if the VRAM row of the F9 panel fills up.",
        ["nvapi_cvv"] = "For RTX 20, or RTX 30–50 on Windows 10. Applies at the next start.",
        ["first_person"] = "",
        ["scaling_mode"] = "The game's own render scale when DLSS and FSR are off.",
        ["taa"] = "The game's anti-aliasing. 0 turns it off.",
        ["motion_blur"] = "",
        ["motion_blur_limit"] = "",
        ["motion_blur_scale"] = "",
        ["gamma"] = "15 is the game's default.",
        ["sync_interval"] = "Only used when the frame cap is 0.",
    };
}

public static class ControlsCatalog
{
    public sealed record Bind(string Key, string Label, string Group, string Default);

    public static readonly Bind[] Binds =
    [
        new("move_up", "Move forward", "Movement", "W"),
        new("move_down", "Move back", "Movement", "S"),
        new("move_left", "Move left", "Movement", "A"),
        new("move_right", "Move right", "Movement", "D"),
        new("sprint", "Sprint", "Movement", "SHIFT"),
        new("jump", "Jump / handbrake", "Movement", "SPACE"),
        new("crouch", "Crouch / stealth", "Movement", "CTRL"),
        new("cover", "Take cover", "Movement", "Q"),
        new("aim_key", "Aim / brake (key fallback)", "Combat & driving", "Z"),
        new("shoot_key", "Shoot / accelerate (key fallback)", "Combat & driving", "X"),
        new("reload", "Reload", "Combat & driving", "R"),
        new("weapon_wheel", "Weapon wheel", "Combat & driving", "TAB"),
        new("enter_vehicle", "Enter / exit vehicle", "Combat & driving", "F"),
        new("look_behind", "Look behind", "Combat & driving", "C"),
        new("interact", "Interact", "Combat & driving", "E"),
        new("view", "Camera view", "Combat & driving", "V"),
        new("confirm", "Confirm", "Menus", "ENTER"),
        new("cancel", "Cancel / back", "Menus", "BACKSPACE"),
        new("menu", "Menu", "Menus", "ESC"),
        new("pause", "Pause", "Menus", "P"),
        new("map", "Map", "Menus", "M"),
        new("dpad_up", "Phone / D-pad up", "D-pad", "UP"),
        new("dpad_down", "D-pad down", "D-pad", "DOWN"),
        new("dpad_left", "D-pad left", "D-pad", "LEFT"),
        new("dpad_right", "D-pad right", "D-pad", "RIGHT"),
    ];

    /// <summary>The key name larp's controls.ini parser accepts for a WPF key, or null if it has none.</summary>
    public static string? KeyName(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return "NUMPAD" + (key - Key.NumPad0);
        if (key >= Key.F1 && key <= Key.F12) return "F" + (key - Key.F1 + 1);
        return key switch
        {
            Key.Space => "SPACE",
            Key.LeftShift or Key.RightShift => "SHIFT",
            Key.LeftCtrl or Key.RightCtrl => "CTRL",
            Key.LeftAlt or Key.RightAlt => "ALT",
            Key.Tab => "TAB",
            Key.Enter => "ENTER",
            Key.Escape => "ESC",
            Key.Back => "BACKSPACE",
            Key.Up => "UP",
            Key.Down => "DOWN",
            Key.Left => "LEFT",
            Key.Right => "RIGHT",
            Key.CapsLock => "CAPSLOCK",
            Key.Insert => "INSERT",
            Key.Delete => "DELETE",
            Key.Home => "HOME",
            Key.End => "END",
            Key.PageUp => "PAGEUP",
            Key.PageDown => "PAGEDOWN",
            Key.OemMinus or Key.Subtract => "MINUS",
            Key.OemPlus or Key.Add => "EQUALS",
            Key.OemComma => "COMMA",
            Key.OemPeriod or Key.Decimal => "PERIOD",
            Key.OemQuestion or Key.Divide => "SLASH",
            Key.OemSemicolon => "SEMICOLON",
            Key.OemOpenBrackets => "LBRACKET",
            Key.OemCloseBrackets => "RBRACKET",
            Key.OemPipe or Key.OemBackslash => "BACKSLASH",
            Key.OemTilde => "GRAVE",
            Key.OemQuotes => "QUOTE",
            _ => null,
        };
    }
}
