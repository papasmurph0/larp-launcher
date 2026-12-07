// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace LarpLauncher;

public partial class MainWindow
{
    TextBox? previewBox;
    TextBlock? extraErrors;

    void BuildAllPages()
    {
        loading = true;
        try
        {
            BuildSetupPage();
            BuildProfilePage();
            BuildGamePage();
            BuildGraphicsPage();
            BuildDisplayPage();
            BuildControlsPage();
            BuildModsPage();
            BuildAdvancedPage();
            BuildSupportPage();
        }
        finally { loading = false; }
        RefreshPreview();
        UpdateRunState();
    }

    // ================================================================ Play

    void BuildProfilePage()
    {
        var page = ProfilePage;
        page.Children.Clear();

        var delete = DangerBtn("Delete", DeleteProfile);
        delete.IsEnabled = store.Profiles.Count > 1;
        delete.Margin = new Thickness(24, 0, 0, 0);
        var manage = Buttons(Btn("New", NewProfile), Btn("Rename", RenameProfile));
        manage.Children.Add(delete);
        PageHeader(page, "Profiles", null, manage);
        var list = new StackPanel();
        page.Children.Add(list);
        foreach (var p in store.Profiles)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = p.Name, FontSize = 15.5, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(Dim($"{(p.Console == "series-s" ? "Xbox Series S" : "Xbox Series X")} · {p.FrameRate} fps", 13, 2));
            var rb = new RadioButton { Style = (Style)FindResource("ChoiceRow"), Content = sp, GroupName = "profiles", IsChecked = p == profile };
            var pick = p;
            rb.Checked += (_, _) => PickProfile(pick);
            Fx.Lift(rb);
            list.Children.Add(rb);
        }
    }

    // ================================================================ Game

    void BuildGamePage()
    {
        var page = GamePage;
        page.Children.Clear();
        PageHeader(page, "Game", profile.Name);

        var console = Section(page, "Console");
        console.Children.Add(ConsoleChoice("series-x", "Xbox Series X", "16 GB VRAM or more"));
        console.Children.Add(ConsoleChoice("series-s", "Xbox Series S", "8–12 GB VRAM"));

        var session = Section(page, "Session");
        Row(session, "Frame rate", null,
            Combo([new("30", "30 fps"), new("40", "40 fps"), new("60", "60 fps")], profile.FrameRate,
                v => { profile.FrameRate = v; Changed(); RefreshProfileList(); }));
        Row(session, "Skip the intro video", null, Toggle(profile.SkipIntro, v => { profile.SkipIntro = v; Changed(); }));
    }

    /// <summary>The profile list shows each profile's console and frame rate; keep it current after an edit.</summary>
    void RefreshProfileList()
    {
        loading = true;
        try { BuildProfilePage(); } finally { loading = false; }
    }

    RadioButton ConsoleChoice(string value, string title, string text)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 15.5, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(Dim(text, 13, 2));
        var rb = new RadioButton
        {
            Style = (Style)FindResource("ChoiceRow"), Content = sp, GroupName = "console", IsChecked = profile.Console == value,
        };
        rb.Checked += (_, _) => { profile.Console = value; Changed(); BuildSetupPage(); RefreshProfileList(); };
        Fx.Lift(rb);
        return rb;
    }

    // ================================================================ Graphics (settings.ini)

    void BuildGraphicsPage()
    {
        var page = GraphicsPage;
        page.Children.Clear();
        var file = paths.SettingsIni;

        PageHeader(page, "Graphics", null, File.Exists(file)
            ? Buttons(Btn("Open file", () => OpenPath(file)), DangerBtn("Reset all", ResetGraphics))
            : null);

        if (!File.Exists(file))
        {
            page.Children.Add(Notice("The game writes these settings the first time it starts. Launch once, then come back."));
            return;
        }

        bool running = GameRunning;
        if (running) page.Children.Add(Notice("The game is running. Use F10 in game; these unlock when it closes."));

        IniDoc doc;
        List<GameSetting> settings;
        try
        {
            doc = IniDoc.Load(file);
            settings = GameSetting.Parse(doc);
        }
        catch (Exception ex)
        {
            page.Children.Add(Notice("settings.ini could not be read: " + ex.Message, Tube.Fail));
            return;
        }

        var host = new StackPanel { IsEnabled = !running };
        page.Children.Add(host);

        var known = settings.Where(s => !s.Section.Equals("untested", StringComparison.OrdinalIgnoreCase)).ToList();
        var untested = settings.Except(known).ToList();

        var picture = Section(host, "Picture");
        foreach (var s in known) SettingRow(picture, s, doc);

        if (untested.Count > 0)
        {
            var more = new StackPanel { Visibility = Visibility.Collapsed };
            var toggle = new Button { Style = (Style)FindResource("LinkButton"), Content = $"Show {untested.Count}" };
            toggle.Click += (_, _) =>
            {
                bool show = more.Visibility != Visibility.Visible;
                more.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                toggle.Content = show ? "Hide" : $"Show {untested.Count}";
            };
            var sec = Section(host, "Untested", null, toggle);
            sec.Children.Add(more);
            foreach (var s in untested) SettingRow(more, s, doc);
        }
    }

    static string FirstSentence(string text)
    {
        int i = text.IndexOf(". ", StringComparison.Ordinal);
        return i > 0 ? text[..(i + 1)] : text;
    }

    void SettingRow(Panel section, GameSetting s, IniDoc doc)
    {
        var choices = s.Values.Select(v => new Choice(v, v.Equals("default", StringComparison.OrdinalIgnoreCase) ? "Game default" : v));
        string? overridden = null;
        if (s.EnvOverride == "LARP_FRAME_RATE") overridden = "Set by the frame rate on the Game page.";
        else if (s.EnvOverride != null &&
                 (profile.GetEnv(s.EnvOverride).Length > 0 ||
                  LaunchPlan.ParseExtra(profile.ExtraEnv).Any(e => e.Ok && e.Key.Equals(s.EnvOverride, StringComparison.OrdinalIgnoreCase))))
            overridden = "Set by this profile.";

        var combo = Combo(choices, s.Value, v =>
        {
            s.Value = v;
            doc.Set(s.Key, v);
            try { doc.Save(); }
            catch (Exception ex) { SetStatus("Could not save settings.ini", ex.Message, Tube.Fail); }
        });
        var help = Catalog.GraphicsHelp.TryGetValue(s.Key, out var plain) ? plain : FirstSentence(s.Description);
        var g = Row(section, s.Label, help, combo, 220);
        if (overridden != null && g.Children[0] is StackPanel left)
            left.Children.Add(new TextBlock { Text = overridden, FontSize = 12.5, Foreground = Res("AmberTextBrush"), Margin = new Thickness(0, 3, 0, 0) });
    }

    void ResetGraphics()
    {
        if (GameRunning) return;
        if (MessageBox.Show(this, "Set every graphics setting back to the game's own value?", "Reset graphics",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var doc = IniDoc.Load(paths.SettingsIni);
            foreach (var s in GameSetting.Parse(doc)) doc.Set(s.Key, "default");
            doc.Save();
        }
        catch (Exception ex) { SetStatus("Could not reset settings.ini", ex.Message, Tube.Fail); }
        BuildGraphicsPage();
    }

    // ================================================================ Display & GPU

    void BuildDisplayPage()
    {
        var page = DisplayPage;
        page.Children.Clear();
        PageHeader(page, "Display", profile.Name);

        var window = Section(page, "Window");
        EnvRow(window, EnvCatalog.DisplayMode);
        EnvRow(window, EnvCatalog.DarkTitle);
        EnvRow(window, EnvCatalog.Language);
        EnvRow(window, EnvCatalog.PerfOverlay);

        var hdr = Section(page, "HDR");
        EnvRow(hdr, EnvCatalog.Hdr);
        EnvRow(hdr, EnvCatalog.HdrMaxNits);
        EnvRow(hdr, EnvCatalog.HdrPaperWhite);

        var fg = Section(page, "Frame generation");
        EnvRow(fg, EnvCatalog.FgHudless);
        EnvRow(fg, EnvCatalog.DlssPreset);
        if (GpuList.Any(g => System.Text.RegularExpressions.Regex.IsMatch(g.Name, @"RTX\s*(20|30|40)\d\d")))
            Row(fg, EnvCatalog.MfgUnlocker.Label, EnvCatalog.MfgUnlocker.Help, MfgToggle());

        var mem = Section(page, "Video memory");
        Row(mem, "Stream budget (MB)", "Below 6236 (Series X) or 3977 (Series S).",
            TextField(profile.StreamBudget, "default", BudgetOk, v => { profile.StreamBudget = v; Changed(); }));
        Row(mem, "Card budget (MB)", null,
            TextField(profile.CardBudget, "whole card", BudgetOk, v => { profile.CardBudget = v; Changed(); }));
    }

    /// <summary>Switching MFG Unlocker on fetches and installs it when it isn't there yet.</summary>
    CheckBox MfgToggle()
    {
        var key = EnvCatalog.MfgUnlocker.Key;
        CheckBox box = null!;
        box = Toggle(profile.GetEnv(key) == "1", async on =>
        {
            if (on && FindMfgDll() == null)
            {
                box.IsEnabled = false;
                SetStatus("Downloading MFG Unlocker", "", Tube.Dark);
                try
                {
                    var tag = await Installer.InstallMfgUnlocker(paths, CancellationToken.None);
                    SetStatus("MFG Unlocker installed", tag, Tube.Lit);
                }
                catch (Exception ex)
                {
                    box.IsChecked = false;
                    box.IsEnabled = true;
                    SetStatus("MFG Unlocker didn't download", ex.Message, Tube.Fail);
                    return;
                }
                box.IsEnabled = true;
            }
            profile.SetEnv(key, on ? "1" : "");
            Changed();
        });
        return box;
    }

    // ================================================================ Controls

    IniDoc? controlsDoc;
    Button? capturing;
    string capturingOld = "";

    void BuildControlsPage()
    {
        var page = ControlsPage;
        page.Children.Clear();
        PageHeader(page, "Controls", profile.Name);

        var input = Section(page, "Input");
        EnvRow(input, EnvCatalog.Controls);
        EnvRow(input, EnvCatalog.Prompts);
        EnvRow(input, EnvCatalog.MouseCamera);
        EnvRow(input, EnvCatalog.MouseCameraSens);
        EnvRow(input, EnvCatalog.MapMouse);

        var ps = Section(page, "PlayStation controllers");
        EnvRow(ps, EnvCatalog.DualSense);
        EnvRow(ps, EnvCatalog.DsTriggers);
        Row(ps, EnvCatalog.DsLightbar.Label, null,
            new LightbarPicker(profile.GetEnv(EnvCatalog.DsLightbar.Key), v => { profile.SetEnv(EnvCatalog.DsLightbar.Key, v); Changed(); }));

        controlsDoc = IniDoc.Load(paths.ControlsIni, paths.ControlsExample);
        var doc = controlsDoc;
        string Get(string key, string def) => doc.Get(key) is { Length: > 0 } v ? v : def;

        var kb = Section(page, "Keyboard and mouse", null,
            Buttons(Btn("Open file", () => OpenPath(File.Exists(paths.ControlsIni) ? paths.ControlsIni : paths.Root)),
                DangerBtn("Reset keys", ResetControls)));

        Row(kb, "Mouse sensitivity", null,
            TextField(doc.Get("sensitivity") ?? "", "1.0",
                v => double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d >= 0.01,
                v => SetControl("sensitivity", v.Length == 0 ? "1.0" : v)), 120);
        Row(kb, "Invert vertical look", null, Toggle(Get("invert_y", "0") == "1", v => SetControl("invert_y", v ? "1" : "0")));
        Row(kb, "Invert scroll wheel", null, Toggle(Get("wheel_invert", "0") == "1", v => SetControl("wheel_invert", v ? "1" : "0")));
        Row(kb, "Vehicle camera re-centres", null,
            Toggle(Get("vehicle_auto_center", "1") != "0", v => SetControl("vehicle_auto_center", v ? "1" : "0")));

        foreach (var group in ControlsCatalog.Binds.GroupBy(b => b.Group))
        {
            kb.Children.Add(new TextBlock
            {
                Text = group.Key, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("TextDimBrush"),
                Margin = new Thickness(0, 22, 0, 6),
            });
            var grid = new UniformGrid { Columns = 2 };
            foreach (var b in group)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 28, 4) };
                var keyBtn = KeyButton(b.Key, Get(b.Key, b.Default));
                DockPanel.SetDock(keyBtn, Dock.Right);
                row.Children.Add(keyBtn);
                row.Children.Add(new TextBlock { Text = b.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(row);
            }
            kb.Children.Add(grid);
        }
    }

    Button KeyButton(string key, string current)
    {
        var b = new Button { Style = (Style)FindResource("KeyButton"), Content = current, Tag = key };
        b.Click += (_, _) =>
        {
            if (capturing == b) return;
            CancelCapture();
            capturing = b;
            capturingOld = b.Content as string ?? "";
            b.Content = "press a key";
            b.BorderBrush = Res("AmberBrush");
            b.Foreground = Res("AmberTextBrush");
            b.Focus();
        };
        b.PreviewKeyDown += (_, e) =>
        {
            if (capturing != b) return;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k is Key.ImeProcessed or Key.DeadCharProcessed or Key.None) return;
            e.Handled = true;
            var name = ControlsCatalog.KeyName(k);
            if (name == null)
            {
                SetStatus($"{k} can't be bound", "larp doesn't read that key.", Tube.Next);
                return;
            }
            capturing = null;
            b.ClearValue(Control.BorderBrushProperty);
            b.ClearValue(Control.ForegroundProperty);
            b.Content = name;
            SetControl(key, name);
            var clash = ControlsCatalog.Binds.Where(x => x.Key != key && controlsDoc != null &&
                                                         string.Equals(controlsDoc.Get(x.Key) ?? x.Default, name, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Label).ToList();
            if (clash.Count > 0) SetStatus($"{name} is also {string.Join(", ", clash)}", "Both fire when you press it.", Tube.Next);
        };
        b.LostKeyboardFocus += (_, _) => { if (capturing == b) CancelCapture(); };
        return b;
    }

    void CancelCapture()
    {
        if (capturing == null) return;
        capturing.Content = capturingOld;
        capturing.ClearValue(Control.BorderBrushProperty);
        capturing.ClearValue(Control.ForegroundProperty);
        capturing = null;
    }

    void SetControl(string key, string value)
    {
        if (loading || controlsDoc == null) return;
        controlsDoc.Set(key, value);
        try { controlsDoc.Save(); }
        catch (Exception ex) { SetStatus("Could not save controls.ini", ex.Message, Tube.Fail); }
    }

    void ResetControls()
    {
        if (MessageBox.Show(this, "Put every key and mouse setting back to the default?", "Reset keys",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var doc = IniDoc.Load(paths.ControlsIni, paths.ControlsExample);
        doc.Set("sensitivity", "1.0");
        doc.Set("invert_y", "0");
        doc.Set("wheel_invert", "0");
        doc.Set("vehicle_auto_center", "1");
        foreach (var b in ControlsCatalog.Binds) doc.Set(b.Key, b.Default);
        try { doc.Save(); }
        catch (Exception ex) { SetStatus("Could not save controls.ini", ex.Message, Tube.Fail); }
        loading = true;
        try { BuildControlsPage(); } finally { loading = false; }
    }

    // ================================================================ Mods

    sealed record ModFile(string Name, string FilePath, bool FileEnabled, long Size);

    List<ModFile> ScanMods()
    {
        var list = new List<ModFile>();
        if (!Directory.Exists(paths.Mods)) return list;
        foreach (var f in Directory.EnumerateFiles(paths.Mods))
        {
            var name = Path.GetFileName(f);
            var lower = name.ToLowerInvariant();
            long size = 0;
            try { size = new FileInfo(f).Length; } catch { }
            if (lower.EndsWith(".dll") || lower.EndsWith(".asi")) list.Add(new ModFile(name, f, true, size));
            else if (lower.EndsWith(".dll.disabled") || lower.EndsWith(".asi.disabled"))
            {
                var baseName = name[..^".disabled".Length];
                if (!File.Exists(Path.Combine(paths.Mods, baseName))) list.Add(new ModFile(baseName, f, false, size));
            }
        }
        return list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Renames mod files so what loads matches the profile (x.dll ⇄ x.dll.disabled).</summary>
    List<string> ApplyMods(Profile p)
    {
        var errors = new List<string>();
        foreach (var m in ScanMods())
        {
            bool want = !p.DisabledMods.Contains(m.Name, StringComparer.OrdinalIgnoreCase);
            if (want == m.FileEnabled) continue;
            var target = Path.Combine(paths.Mods, want ? m.Name : m.Name + ".disabled");
            try
            {
                if (File.Exists(target)) { errors.Add($"{m.Name}: {Path.GetFileName(target)} already exists"); continue; }
                File.Move(m.FilePath, target);
            }
            catch (Exception ex) { errors.Add($"{m.Name}: {ex.Message}"); }
        }
        return errors;
    }

    void BuildModsPage()
    {
        var page = ModsPage;
        page.Children.Clear();
        PageHeader(page, "Mods", null,
            Buttons(Btn("Refresh", () => { loading = true; try { BuildModsPage(); } finally { loading = false; } }),
                Btn("Open folder", () => { Directory.CreateDirectory(paths.Mods); OpenPath(paths.Mods); })));

        var loadSec = Section(page, "Loading");
        EnvRow(loadSec, EnvCatalog.LoadMods);
        EnvRow(loadSec, EnvCatalog.Trainer);

        var mods = ScanMods();
        var list = Section(page, "Installed");
        if (mods.Count == 0) list.Children.Add(Dim("No mods installed.", 13.5, 4));
        foreach (var m in mods)
        {
            bool on = !profile.DisabledMods.Contains(m.Name, StringComparer.OrdinalIgnoreCase);
            Row(list, m.Name, $"{m.Size / 1024.0:N0} KB", Toggle(on, v =>
            {
                profile.DisabledMods.RemoveAll(n => n.Equals(m.Name, StringComparison.OrdinalIgnoreCase));
                if (!v) profile.DisabledMods.Add(m.Name);
                Changed();
            }));
        }

        if (!Directory.Exists(paths.Mods)) return;
        foreach (var ini in Directory.EnumerateFiles(paths.Mods, "*.ini").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            IniDoc doc;
            try { doc = IniDoc.Load(ini); } catch { continue; }
            var sec = Section(page, Path.GetFileName(ini), null, Btn("Open file", () => OpenPath(ini)));
            var entries = doc.Entries().ToList();
            if (entries.Count == 0) sec.Children.Add(Dim("No settings in this file.", 13, 4));
            foreach (var (k, v) in entries)
            {
                var key = k;
                Row(sec, key, null, TextField(v, "", null, nv =>
                {
                    if (loading) return;
                    doc.Set(key, nv);
                    try { doc.Save(); }
                    catch (Exception ex) { SetStatus("Could not save " + Path.GetFileName(ini), ex.Message, Tube.Fail); }
                }, mono: true), 200);
            }
        }
    }

    // ================================================================ Advanced

    void BuildAdvancedPage()
    {
        var page = AdvancedPage;
        page.Children.Clear();

        var perf = Section(page, "Performance");
        EnvRow(perf, EnvCatalog.PreloadThreads);
        if (GpuList.Any(g => g.Vendor == "NVIDIA")) EnvRow(perf, EnvCatalog.Cvv);
        EnvRow(perf, EnvCatalog.PipelineWait);
        EnvRow(perf, EnvCatalog.DsWorkers);
        EnvRow(perf, EnvCatalog.DsStaging);

        var trouble = Section(page, "Troubleshooting");
        EnvRow(trouble, EnvCatalog.NoAdvisor);
        EnvRow(trouble, EnvCatalog.AmdGlass);
        EnvRow(trouble, EnvCatalog.LeaveOut);
        EnvRow(trouble, EnvCatalog.D3D12Debug);

        var launcher = Section(page, "Launcher");
        Row(launcher, "While playing", null,
            Combo([new("minimize", "Minimize the launcher"), new("stay", "Keep it open")], store.Settings.AfterLaunch,
                v => { store.Settings.AfterLaunch = v; TrySaveSettings(); }));

        var extra = Section(page, "Extra variables");
        var box = new TextBox
        {
            Text = profile.ExtraEnv, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 100,
            VerticalContentAlignment = VerticalAlignment.Top, FontFamily = Font("MonoFont"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        extraErrors = new TextBlock { Foreground = Res("RedTextBrush"), FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        box.TextChanged += (_, _) => { profile.ExtraEnv = box.Text; Changed(); };
        extra.Children.Add(box);
        extra.Children.Add(extraErrors);

        var cmd = Section(page, "Launch command", null,
            Btn("Copy", () => { if (previewBox != null) { Clipboard.SetText(previewBox.Text); SetStatus("Copied", "", Tube.Dark); } }));
        previewBox = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Font("MonoFont"), FontSize = 12.5,
            Padding = new Thickness(12, 10, 12, 10), Foreground = Res("TextDimBrush"),
        };
        cmd.Children.Add(previewBox);

        var compat = Section(page, "Mod compatibility");
        EnvRow(compat, EnvCatalog.HostName);

        BuildMoreSwitches(page);
    }

    void RefreshPreview()
    {
        if (previewBox != null)
        {
            var gameDir = paths.ReadGameDir();
            var title = Path.Combine(gameDir.Length > 0 ? gameDir : "<game folder>", PackagePaths.TitleExeName);
            previewBox.Text = LaunchPlan.Preview(paths, profile, title).TrimEnd();
        }
        if (extraErrors != null)
        {
            var bad = LaunchPlan.ParseExtra(profile.ExtraEnv).Where(e => !e.Ok).Select(e => $"Line {e.Line} is not NAME=value: {e.Value}").ToList();
            extraErrors.Text = string.Join("\n", bad);
            extraErrors.Visibility = bad.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ================================================================ Tools

    TextBox? toolOutput;

    void BuildToolsPage()
    {
        var page = ToolsPage;
        page.Children.Clear();

        var folders = Section(page, "Folders");
        var fw = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        void F(string text, Func<string> path)
        {
            var b = Btn(text, () => OpenPath(path()));
            b.Margin = new Thickness(0, 0, 8, 8);
            fw.Children.Add(b);
        }
        F("Larp", () => paths.Root);
        F("Game", () => paths.ReadGameDir());
        F("Saves and settings", () => Path.Combine(paths.Data, PackagePaths.TitleId));
        F("Logs", () => paths.Logs);
        F("Mods", () => paths.Mods);
        folders.Children.Add(fw);

        var logs = Section(page, "Logs");
        Row(logs, "Last game log", null, Btn("Open", () => OpenPath(paths.PlayLog)), 160);
        Row(logs, "Bug report zip", null,
            Btn("Create", async () => { await RunTool(["zip-logs"]); OpenPath(paths.Logs); }), 160);

        var nv = Section(page, "NVIDIA shader heap");
        var nvButtons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var b in new[]
                 {
                     Btn("Check", async () => await RunTool(["nv-profile"])),
                     Btn("Set 2048 MB", () => RunElevated("nv-profile --mb 2048")),
                     Btn("Set 1024 MB", () => RunElevated("nv-profile --mb 1024")),
                 })
        {
            b.Margin = new Thickness(0, 0, 8, 8);
            nvButtons.Children.Add(b);
        }
        var remove = DangerBtn("Remove", () => RunElevated("nv-profile --remove"));
        remove.Margin = new Thickness(24, 0, 0, 8);
        nvButtons.Children.Add(remove);
        nv.Children.Add(nvButtons);

        var cache = Section(page, "Shader cache");
        Row(cache, "Clear compiled shaders", null,
            DangerBtn("Clear", ClearShaderCache), 160);
        Row(cache, "Check paths", null,
            Btn("Run", async () => await RunTool(["config"], [
                ("LARP_GAME_DIR", paths.ReadGameDir()), ("LARP_CACHE_DIR", paths.Cache), ("LARP_DATA_DIR", paths.Data)])), 160);

        var outSec = Section(page, "Output");
        toolOutput = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Font("MonoFont"), FontSize = 12.5,
            MinHeight = 140, MaxHeight = 320, VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Foreground = Res("TextDimBrush"),
        };
        outSec.Children.Add(toolOutput);
    }

    async Task RunTool(string[] args, (string, string)[]? env = null)
    {
        if (toolOutput == null) return;
        toolOutput.Text = $"larp {string.Join(" ", args)}\n";
        SetCursorWait(true);
        try
        {
            var (code, output) = await GameRunner.Capture(paths, args, env);
            toolOutput.Text += output + (code != 0 ? $"\n\nexit code {code}" : "");
        }
        catch (Exception ex) { toolOutput.Text += "Failed: " + ex.Message; }
        finally { SetCursorWait(false); }
        toolOutput.ScrollToEnd();
    }

    async void RunElevated(string arguments)
    {
        if (toolOutput == null) return;
        toolOutput.Text = $"larp {arguments} (administrator)\n";
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(paths.LarpExe, arguments)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = paths.Root,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            });
            if (p == null) return;
            GameRunner.ToolPids[p.Id] = 0;
            await p.WaitForExitAsync();
            GameRunner.ToolPids.TryRemove(p.Id, out _);
            toolOutput.Text += $"exit code {p.ExitCode}\n\n";
            var (_, output) = await GameRunner.Capture(paths, ["nv-profile"]);
            toolOutput.Text += output;
            heapText = output;
            BuildSetupPage();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            toolOutput.Text += "Permission declined; nothing changed.";
        }
        catch (Exception ex) { toolOutput.Text += "Failed: " + ex.Message; }
        toolOutput.ScrollToEnd();
    }

    void ClearShaderCache()
    {
        if (GameRunning)
        {
            MessageBox.Show(this, "Close the game first.", "Clear shader cache", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, "Delete the compiled shaders? The next start rebuilds them, which takes a while.",
                "Clear shader cache", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        long freed = 0;
        var errors = new List<string>();
        foreach (var sub in new[] { "shaders", "pipelines" })
        {
            var dir = Path.Combine(paths.Cache, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { var len = new FileInfo(f).Length; File.Delete(f); freed += len; }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                try { Directory.Delete(d); } catch { }
        }
        var msg = $"Freed {freed / (1024.0 * 1024.0):N0} MB.";
        if (toolOutput != null) toolOutput.Text = msg + (errors.Count > 0 ? $"\n{errors.Count} files could not be deleted:\n" + string.Join("\n", errors.Take(10)) : "");
        SetStatus("Shader cache cleared", msg, errors.Count > 0 ? Tube.Fail : Tube.Dark);
        BuildSetupPage();
    }
}
