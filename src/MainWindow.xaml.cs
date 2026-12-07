// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LarpLauncher;

public partial class MainWindow : Window
{
    readonly PackagePaths paths;
    readonly ProfileStore store;
    readonly GameRunner runner = new();
    readonly DispatcherTimer relaunchWatch = new() { Interval = TimeSpan.FromSeconds(2) };
    Profile profile;
    bool loading;
    bool watchingRelaunch;
    string runningProfile = "";

    // Pages
    readonly StackPanel ProfilePage = NewPage(), GamePage = NewPage(), GraphicsPage = NewPage(), DisplayPage = NewPage(),
        ControlsPage = NewPage(), ModsPage = NewPage(), SettingsPage = NewPage();
    // Settings is three blocks, each rebuilt on its own: setup status, launcher and larp options, tools.
    readonly StackPanel SetupPage = new(), AdvancedPage = new(), ToolsPage = new();
    readonly List<(string Name, StackPanel Page, ScrollViewer Scroll, RadioButton Nav)> pages = [];
    string currentPage = "";

    static StackPanel NewPage() => new() { Margin = new Thickness(48, 10, 48, 36), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Stretch };

    public MainWindow(PackagePaths paths)
    {
        this.paths = paths;
        InitializeComponent();
        scene = new Scene(this, Root);
        scene.Parallax(BrandWash, 30);
        scene.Parallax(TitleWash, 46);
        scene.Parallax(LaunchWash, 34);
        brand = new NeonLabel("LARP", 58, "Pink");
        BrandHost.Children.Add(brand);
        scene.Sign(brand);
        Fx.Breathe(brand.Bloom, 0.6, 0.9, 3.1);
        pageSign = new NeonLabel("", 54, "Teal") { HorizontalAlignment = HorizontalAlignment.Center };
        PageSignHost.Children.Add(pageSign);
        scene.Sign(pageSign);
        Fx.Breathe(pageSign.Bloom, 0.62, 0.86, 3.6);
        Fx.Tilt(LaunchBtn, 6);
        Fx.Glow(LaunchBtn, LaunchBloom, 0.5, 0.95);

        SettingsPage.Children.Add(SetupPage);
        SettingsPage.Children.Add(SupportPage);
        SettingsPage.Children.Add(ToolsPage);
        SettingsPage.Children.Add(AdvancedPage);

        store = new ProfileStore(paths);
        store.Load();
        profile = store.Profiles.FirstOrDefault(p => p.Name == store.Settings.ActiveProfile) ?? store.Profiles[0];
        BuildText.Text = paths.BuildInfo();

        foreach (var (name, page) in new[]
                 {
                     ("Profiles", ProfilePage), ("Game", GamePage), ("Graphics", GraphicsPage), ("Display", DisplayPage),
                     ("Controls", ControlsPage), ("Mods", ModsPage), ("Settings", SettingsPage),
                 })
        {
            var scroll = new ScrollViewer
            {
                Content = page, Visibility = Visibility.Collapsed, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            };
            PageHost.Children.Add(scroll);
            // Name when the rail is open, icon when it is folded.
            var label = new TextBlock { Text = name };
            var icon = new TextBlock
            {
                Text = NavIcons[name], FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20,
                Opacity = 0, Margin = new Thickness(1, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            var navContent = new Grid();
            navContent.Children.Add(label);
            navContent.Children.Add(icon);
            navParts.Add((label, icon));
            var nav = new RadioButton { Content = navContent, GroupName = "nav", Style = (Style)FindResource("NavItem"), HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(nav, name);
            Fx.Glide(scroll);
            var key = name;
            nav.Checked += (_, _) => ShowPage(key);
            NavPanel.Children.Add(nav);
            pages.Add((name, page, scroll, nav));
        }

        // A game started earlier (a .cmd file, an earlier launcher) still running; checked before our own larp checks start.
        if (GameRunner.LarpProcesses(paths).Count > 0)
        {
            watchingRelaunch = true;
            relaunchWatch.Start();
        }

        BuildAllPages();
        BuildToolsPage();

        LaunchBtn.Click += (_, _) => Launch();
        ForceQuitBtn.Click += (_, _) => ForceQuit();
        StatusLogBtn.Click += (_, _) => OpenPath(paths.PlayLog);
        runner.Exited += code => Dispatcher.BeginInvoke(() => OnGameExited(code));
        relaunchWatch.Tick += (_, _) => WatchRelaunch();

        RailToggle.Click += (_, _) => SetRail(!store.Settings.RailCollapsed, true);
        SetRail(store.Settings.RailCollapsed, false);
        Select("Profiles");
        UpdateRunState();
        Loaded += (_, _) =>
        {
            _ = RefreshDocs();
            _ = CheckUpdates(false);
            MoveNavTube(false);
            Ignite(BrandHost, null, TimeSpan.FromMilliseconds(150));
            Ignite(PageSignHost, null, TimeSpan.FromMilliseconds(330));
            if (LaunchBtn.IsEnabled) Ignite(LaunchBtn, LaunchWash, TimeSpan.FromMilliseconds(520));
        };
    }

    void Select(string name) => pages.First(p => p.Name == name).Nav.IsChecked = true;

    readonly NeonLabel brand, pageSign;
    readonly List<(TextBlock Label, TextBlock Icon)> navParts = [];

    static readonly Dictionary<string, string> NavIcons = new()
    {
        ["Profiles"] = "\uE77B", ["Game"] = "\uE768", ["Graphics"] = "\uEB9F", ["Display"] = "\uE7F4",
        ["Controls"] = "\uE7FC", ["Mods"] = "\uEA86", ["Settings"] = "\uE713",
    };

    const double RailOpen = 270, RailFolded = 88;

    /// <summary>Folds the rail to an icon strip or opens it again: names fade into icons in place as it narrows.</summary>
    void SetRail(bool collapsed, bool animate)
    {
        store.Settings.RailCollapsed = collapsed;
        if (animate) TrySaveSettings();
        animate &= !ReducedMotion;
        RailToggleIcon.Text = collapsed ? "\uE76C" : "\uE76B";
        RailToggle.ToolTip = collapsed ? "Open the side bar" : "Collapse the side bar";

        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        var time = TimeSpan.FromMilliseconds(animate ? 360 : 0);
        void Fade(UIElement el, double to)
        {
            if (!animate) { el.BeginAnimation(OpacityProperty, null); el.Opacity = to; return; }
            el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(to, time) { EasingFunction = ease });
        }
        for (int i = 0; i < navParts.Count; i++)
        {
            Fade(navParts[i].Label, collapsed ? 0 : 1);
            Fade(navParts[i].Icon, collapsed ? 1 : 0);
            pages[i].Nav.ToolTip = collapsed ? pages[i].Name : null;
        }

        // The profile block can't fit the strip: it fades out, then leaves the layout.
        if (!collapsed) ProfileBlock.Visibility = Visibility.Visible;
        if (animate)
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(collapsed ? 0 : 1, TimeSpan.FromMilliseconds(collapsed ? 160 : 360)) { EasingFunction = ease };
            if (collapsed) fade.Completed += (_, _) => { if (store.Settings.RailCollapsed) ProfileBlock.Visibility = Visibility.Collapsed; };
            ProfileBlock.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            ProfileBlock.BeginAnimation(OpacityProperty, null);
            ProfileBlock.Opacity = collapsed ? 0 : 1;
            ProfileBlock.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        double to = collapsed ? RailFolded : RailOpen;
        if (!animate) { Rail.BeginAnimation(WidthProperty, null); Rail.Width = to; }
        else Rail.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(to, time) { EasingFunction = ease });
        Dispatcher.BeginInvoke(() => MoveNavTube(animate), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Slides the one navigation tube under the selected page's name (or its icon when folded).</summary>
    void MoveNavTube(bool animate)
    {
        int i = pages.FindIndex(p => p.Name == currentPage);
        if (i < 0 || !pages[i].Nav.IsLoaded) return;
        var nav = pages[i].Nav;
        var at = nav.TranslatePoint(new Point(0, nav.ActualHeight - 6), NavPanel);
        double width = store.Settings.RailCollapsed ? 24 : Math.Max(12, navParts[i].Label.ActualWidth);
        if (!animate || ReducedMotion)
        {
            NavTubeAt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            NavTube.BeginAnimation(WidthProperty, null);
            NavTubeAt.Y = at.Y;
            NavTube.Width = width;
            return;
        }
        var ease = new System.Windows.Media.Animation.ExponentialEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Exponent = 6 };
        NavTubeAt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(at.Y, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        NavTube.BeginAnimation(WidthProperty,
            new System.Windows.Media.Animation.DoubleAnimation(width, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
    }

    void ShowPage(string name)
    {
        currentPage = name;
        pageSign.Text = name;
        if (IsLoaded) Ignite(PageSignHost, null, TimeSpan.Zero);
        foreach (var p in pages) p.Scroll.Visibility = p.Name == name ? Visibility.Visible : Visibility.Collapsed;
        if (name == "Graphics") BuildGraphicsPage();
        if (name == "Settings") BuildSetupPage();
        var shown = pages.First(p => p.Name == name);
        shown.Scroll.ScrollToTop();
        if (IsLoaded) { Fx.Arrive(shown.Page); MoveNavTube(true); }
    }

    // ---------------------------------------------------------------- window chrome

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static void DarkChrome(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        int dark = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        int caption = 0x00240A14;   // #140A24 as COLORREF (0x00BBGGRR)
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
        int text = 0x00FFEEF5;
        DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkChrome(this);
    }

    // ---------------------------------------------------------------- profiles

    /// <summary>Makes a profile the active one: every page then shows and edits it, and Launch uses it.</summary>
    void PickProfile(Profile next)
    {
        if (next == profile) return;
        profile = next;
        store.Settings.ActiveProfile = profile.Name;
        TrySaveSettings();
        // Rebuilt after the click that chose it has finished with the old rows.
        Dispatcher.BeginInvoke(BuildAllPages);
    }

    void NewProfile()
    {
        var name = Prompt.Ask(this, "New profile", $"Name for the new profile. It starts as a copy of {profile.Name}.",
            UniqueName(profile.Name + " copy"), n => ValidateProfileName(n, null));
        if (name == null) return;
        var p = profile.Clone(name);
        store.Add(p);
        profile = p;
        store.Settings.ActiveProfile = p.Name;
        TrySaveSettings();
        BuildAllPages();
    }

    void RenameProfile()
    {
        var name = Prompt.Ask(this, "Rename profile", $"New name for {profile.Name}:", profile.Name, n => ValidateProfileName(n, profile));
        if (name == null || name == profile.Name) return;
        store.Rename(profile, name);
        store.Settings.ActiveProfile = name;
        TrySaveSettings();
        BuildAllPages();
    }

    void DeleteProfile()
    {
        if (store.Profiles.Count <= 1) return;
        if (MessageBox.Show(this, $"Delete the profile {profile.Name}?", "Delete profile",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        store.Delete(profile);
        profile = store.Profiles[0];
        store.Settings.ActiveProfile = profile.Name;
        TrySaveSettings();
        BuildAllPages();
    }

    string? ValidateProfileName(string name, Profile? except)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name.";
        if (name.Length > 60) return "Keep it under 60 characters.";
        if (store.NameTaken(name, except)) return "A profile with that name already exists.";
        return null;
    }

    string UniqueName(string baseName)
    {
        var name = baseName;
        for (int i = 2; store.NameTaken(name); i++) name = $"{baseName} {i}";
        return name;
    }

    /// <summary>Every edit of a profile option ends here: saved at once, previews refreshed.</summary>
    void Changed()
    {
        if (loading) return;
        try { store.Save(profile); }
        catch (Exception ex) { SetStatus("Could not save the profile", ex.Message, Tube.Fail); }
        RefreshPreview();
        UpdateRunState();
        BuildSupportPage();
    }

    void TrySaveSettings()
    {
        try { store.SaveSettings(); } catch { }
    }

    string ProfileSummary()
    {
        var parts = new List<string> { profile.Name, profile.Console == "series-s" ? "Xbox Series S" : "Xbox Series X", profile.FrameRate + " fps" };
        if (profile.GetEnv(EnvCatalog.DisplayMode.Key) == "borderless") parts.Add("borderless");
        if (profile.GetEnv(EnvCatalog.Hdr.Key) == "1") parts.Add("HDR");
        if (!string.IsNullOrWhiteSpace(profile.StreamBudget)) parts.Add($"budget {profile.StreamBudget} MB");
        if (profile.GetEnv(EnvCatalog.LoadMods.Key) == "1") parts.Add("mods off");
        return string.Join(" · ", parts);
    }

    // ---------------------------------------------------------------- launch

    List<string> ValidateLaunch(string gameDir)
    {
        var errors = new List<string>();
        if (!File.Exists(paths.LarpExe)) errors.Add($"larp.exe is missing from {paths.Bin}.");
        else if (PackageIntegrity is { State: PackageState.Broken } broken)
            errors.Add($"The Larp folder is incomplete ({broken.Summary}). Update larp in Settings to restore it.");
        if (!PackagePaths.IsGameDir(gameDir)) errors.Add("Pick the game folder in Settings.");
        if (profile.FrameRate is not ("30" or "40" or "60")) errors.Add("Frame rate must be 30, 40 or 60.");
        if (!BudgetOk(profile.StreamBudget)) errors.Add("Stream budget must be empty or a number of MB.");
        if (!BudgetOk(profile.CardBudget)) errors.Add("Card budget must be empty or a number of MB.");
        foreach (var o in EnvCatalog.All)
        {
            var v = profile.GetEnv(o.Key);
            if (!o.IsValid(v)) errors.Add($"{o.Label}: {v} is not valid. {o.Help}");
        }
        foreach (var (_, text, line, ok) in LaunchPlan.ParseExtra(profile.ExtraEnv))
            if (!ok) errors.Add($"Extra variables, line {line}: {text} is not NAME=value.");
        return errors;
    }

    static bool BudgetOk(string v) => string.IsNullOrWhiteSpace(v) || Regex.IsMatch(v.Trim(), "^[1-9][0-9]{0,6}$");

    void Launch()
    {
        if (GameRunning) return;
        var gameDir = paths.ReadGameDir();
        var errors = ValidateLaunch(gameDir);
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n\n", errors), "Can't launch yet", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var warnings = new List<string>();
        var others = GameRunner.LarpProcesses(paths);
        if (others.Count > 0) warnings.Add("larp is already running. A second copy shares the same saves and cache.");
        others.ForEach(p => p.Dispose());
        if (Drift.Count > 0)
            warnings.Add("This larp version changed something the launcher copies from bin\\launch.ps1, so this launch may not match a stock one:\n- "
                         + string.Join("\n- ", Drift) + "\n\nA launcher update usually follows; the stock launch test in Settings always works.");
        if (profile.GetEnv(EnvCatalog.MfgUnlocker.Key) == "1" && FindMfgDll() == null)
        {
            try { Task.Run(() => Installer.InstallMfgUnlocker(paths, CancellationToken.None)).GetAwaiter().GetResult(); }
            catch (Exception ex) { warnings.Add("MFG Unlocker could not be downloaded: " + ex.Message); }
        }
        if (warnings.Count > 0 &&
            MessageBox.Show(this, string.Join("\n\n", warnings) + "\n\nLaunch anyway?", "Launch",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        var modErrors = ApplyMods(profile);
        if (modErrors.Count > 0 &&
            MessageBox.Show(this, "These mods could not be switched:\n\n" + string.Join("\n", modErrors) + "\n\nLaunch anyway?",
                "Mods", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            Directory.CreateDirectory(paths.Cache);
            Directory.CreateDirectory(paths.Data);
            Directory.CreateDirectory(paths.Logs);
            BeginRun("profile", profile, StockCompare.Diff(paths, store.Stock, profile).Count);
            runner.Start(LaunchPlan.StartInfo(paths, profile, Path.Combine(gameDir, PackagePaths.TitleExeName)));
        }
        catch (Exception ex)
        {
            StartFailed(ex);
            MessageBox.Show(this, ex.Message, "larp did not start", MessageBoxButton.OK, MessageBoxImage.Error);
            BuildSupportPage();
            return;
        }

        runningProfile = profile.Name;
        UpdateRunState();
        BuildModsPage();
        BuildSupportPage();
        if (store.Settings.AfterLaunch == "minimize") WindowState = WindowState.Minimized;
    }

    string? FindMfgDll()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        [
            Path.Combine(paths.Bin, "mfg", "winmm.dll"), Path.Combine(paths.Root, "mfg", "winmm.dll"),
            Path.Combine(local, "larp", "mfg", "winmm.dll"), Path.Combine(local, "darner", "mfg", "winmm.dll"),
        ];
        var explicitPath = profile.GetEnv("LARP_MFG_UNLOCKER_DLL");
        if (explicitPath.Length > 0 && File.Exists(explicitPath)) return explicitPath;
        return candidates.FirstOrDefault(File.Exists);
    }

    void OnGameExited(int code)
    {
        if (GameRunner.LarpProcesses(paths) is { Count: > 0 } still)
        {
            still.ForEach(p => p.Dispose());
            watchingRelaunch = true;
            relaunchWatch.Start();
            UpdateRunState();
            return;
        }
        Finished(code);
    }

    void WatchRelaunch()
    {
        var still = GameRunner.LarpProcesses(paths);
        still.ForEach(p => p.Dispose());
        if (still.Count > 0) return;
        relaunchWatch.Stop();
        watchingRelaunch = false;
        Finished(null);
    }

    void Finished(int? code)
    {
        UpdateRunState();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        var played = DateTime.Now - runner.StartedAt;
        var playedText = runner.StartedAt == default ? "" :
            played.TotalHours >= 1 ? $"Played {(int)played.TotalHours} h {played.Minutes} min" :
            $"Played {Math.Max(1, (int)played.TotalMinutes)} min";
        var kind = runKind;
        var verdict = EndRun(code);
        if (code is null or 0)
            SetStatus(kind == "stock" ? "Stock launch closed" : "Game closed", playedText, Tube.Dark, showLog: true);
        else
        {
            var codeText = code is < 0 or > 0xFFFF ? $"0x{unchecked((uint)code.Value):X8}" : code.Value.ToString();
            var whose = verdict.Owner switch
            {
                Side.Larp => "larp's problem: Settings › Problem report",
                Side.Launcher => "the launcher's problem: Settings › Problem report",
                _ => "test with the stock launch in Settings to see whose it is",
            };
            SetStatus($"{(kind == "stock" ? "Stock launch" : "larp")} exited with code {codeText}",
                (playedText.Length > 0 ? playedText + " · " : "") + whose, Tube.Fail, showLog: true);
        }
        BuildSetupPage();
        BuildSupportPage();
        if (currentPage == "Graphics") BuildGraphicsPage();
    }

    bool GameRunning => runner.IsRunning || watchingRelaunch;
    bool statusPinned;

    void UpdateRunState()
    {
        bool running = GameRunning;
        LaunchBtn.IsEnabled = !running && PackagePaths.IsGameDir(paths.ReadGameDir()) && File.Exists(paths.LarpExe);
        LaunchBtn.Content = running ? "Running" : "Launch";
        LaunchWash.Visibility = LaunchBtn.IsEnabled ? Visibility.Visible : Visibility.Hidden;
        LaunchBloom.Visibility = LaunchWash.Visibility;
        ForceQuitBtn.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (running)
        {
            var since = runner.StartedAt != default && runner.IsRunning ? $" · since {runner.StartedAt:HH:mm}" : "";
            SetStatus("Game running", (runningProfile.Length > 0 ? runningProfile : "larp") + since, Tube.Lit, showLog: true, pinned: false);
        }
        else if (!statusPinned)
        {
            if (!PackagePaths.IsGameDir(paths.ReadGameDir())) SetStatus("Not set up", "Finish setup in Settings.", Tube.Next, pinned: false);
            else SetStatus("Ready", ProfileSummary(), Tube.Lit, pinned: false);
        }
    }

    void ForceQuit()
    {
        if (MessageBox.Show(this, "Force the game to close? Progress since the last save is lost.", "Force quit",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        runner.Kill();
        foreach (var p in GameRunner.LarpProcesses(paths))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            p.Dispose();
        }
    }

    /// <summary>The floor's status line. A message from an action stays until the next action or launch.</summary>
    void SetStatus(string title, string sub, Tube kind, bool showLog = false, bool pinned = true)
    {
        statusPinned = pinned && !GameRunning;
        StatusText.Text = title;
        StatusSub.Text = sub;
        StatusSub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (GameRunning && title == "Game running")
        {
            StatusTube.Background = Res("PinkCoreBrush");
            StatusTube.Effect = Glow("Pink");
        }
        else SetTube(StatusTube, kind);
        StatusLogBtn.Visibility = showLog && File.Exists(paths.PlayLog) ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        relaunchWatch.Stop();
        base.OnClosing(e);
    }

    void OpenPath(string path)
    {
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                SetStatus("Not found", path, Tube.Fail);
                return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { SetStatus("Could not open", ex.Message, Tube.Fail); }
    }
}
