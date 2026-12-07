// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LarpLauncher;

/// <summary>
/// First-run setup: one step on screen at a time, Next dark until the step's check passes.
/// Steps that don't apply to this PC are left out.
/// </summary>
public sealed class SetupWizard : Window
{
    PackagePaths? paths;
    ProfileStore? store;
    string installParent;
    readonly List<Gpu> gpus = SystemProbe.Gpus();
    Gpu? Gpu => SystemProbe.Primary(gpus);
    CancellationTokenSource? cts;
    Task? docs;   // larp's docs for the installed release: GPU advice comes from them

    sealed record Step(string Key, string Title, Action<StackPanel> Enter);
    readonly List<Step> steps = [];
    int index = -1;
    bool passed;

    readonly TextBlock stepText = new(), statusText = new();
    readonly NeonLabel titleSign = new("", 56, "Teal") { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border statusTube = new() { Width = 5, Height = 24, CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel body = new(), tubes = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Button back = new() { Content = "Back", Padding = new Thickness(22, 8, 22, 8), VerticalAlignment = VerticalAlignment.Center };
    readonly Button next = new() { Content = "Next" };

    public SetupWizard(PackagePaths? paths, string installParent)
    {
        this.paths = paths;
        this.installParent = installParent;
        if (paths != null) { store = new ProfileStore(paths); store.Load(); docs = LarpDocs.Refresh(paths); }

        steps.Add(new("download", "Get larp", EnterDownload));
        steps.Add(new("game", "Game folder", EnterGame));
        steps.Add(new("gpu", "Graphics card", EnterGpu));
        if (Gpu?.Vendor == "NVIDIA") steps.Add(new("heap", "Shader heap", EnterHeap));
        if (SystemProbe.OtherPortSaves().Count > 0) steps.Add(new("saves", "Saves", EnterSaves));
        steps.Add(new("done", "Done", EnterDone));

        Title = "LARP Setup";
        Width = 960; Height = 680; MinWidth = 860; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Res("GroundBrush");
        Foreground = Res("TextBrush");
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        FontSize = 15;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        try { Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/launcher.ico")); } catch { }
        SourceInitialized += (_, _) => MainWindow.DarkChrome(this);
        Content = BuildChrome();

        back.Click += (_, _) => { if (index > 0) Show(index - 1); };
        next.Click += (_, _) => Advance();
        Closing += (_, _) => cts?.Cancel();
        Loaded += (_, _) => Show(StartIndex());
    }

    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    static System.Windows.Media.Effects.Effect Glow(string c) => (System.Windows.Media.Effects.Effect)Application.Current.FindResource(c + "Glow");

    UIElement BuildChrome()
    {
        var root = new Grid { ClipToBounds = true };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var wash = new System.Windows.Shapes.Ellipse
        {
            Width = 520, Height = 300, Margin = new Thickness(-160, -140, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Fill = new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x50, 0xFF, 0x3E, 0xA5), 0), new(Color.FromArgb(0x14, 0xFF, 0x3E, 0xA5), 0.55), new(Color.FromArgb(0, 0xFF, 0x3E, 0xA5), 1),
            }),
        };
        Grid.SetRowSpan(wash, 2);
        root.Children.Add(wash);

        var head = new Grid { Margin = new Thickness(44, 26, 44, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new NeonLabel("LARP", 38, "Pink");
        Fx.Breathe(brand.Bloom, 0.6, 0.9, 3.1);
        head.Children.Add(brand);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stepText.Foreground = Res("TextDimBrush");
        stepText.Margin = new Thickness(0, 0, 18, 0);
        stepText.VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(stepText);
        right.Children.Add(tubes);
        Grid.SetColumn(right, 2);
        head.Children.Add(right);
        root.Children.Add(head);

        var main = new StackPanel { Margin = new Thickness(44, 30, 44, 24), MaxWidth = 820 };
        titleSign.Margin = new Thickness(0, 0, 0, 30);
        Fx.Breathe(titleSign.Bloom, 0.62, 0.86, 3.6);
        main.Children.Add(titleSign);
        main.Children.Add(body);
        var scroll = new ScrollViewer { Content = main, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var floor = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x1F, 0x45)), BorderThickness = new Thickness(0, 1, 0, 0),
            Background = new LinearGradientBrush(Color.FromRgb(0x17, 0x0C, 0x2A), Color.FromRgb(0x0C, 0x05, 0x17), 90),
            Padding = new Thickness(44, 22, 44, 22),
        };
        var fg = new Grid();
        fg.ColumnDefinitions.Add(new ColumnDefinition());
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(statusTube);
        statusText.Margin = new Thickness(14, 0, 24, 0);
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.MaxWidth = 520;
        statusText.VerticalAlignment = VerticalAlignment.Center;
        status.Children.Add(statusText);
        fg.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        next.Style = (Style)Application.Current.FindResource("NeonSign");
        next.FontSize = 30;
        next.Margin = new Thickness(18, 0, 0, 0);
        buttons.Children.Add(back);
        buttons.Children.Add(next);
        Grid.SetColumn(buttons, 1);
        fg.Children.Add(buttons);
        floor.Child = fg;
        Grid.SetRow(floor, 2);
        root.Children.Add(floor);
        var scene = new Scene(this, root);
        scene.Parallax(wash, 34);
        scene.Sign(brand);
        scene.Sign(titleSign);
        Fx.Tilt(next, 6);
        return root;
    }

    // ---------------------------------------------------------------- flow

    int IndexOf(string key) => steps.FindIndex(s => s.Key == key);

    int StartIndex()
    {
        if (paths == null || !PackagePaths.IsPackage(paths.Root)) return 0;
        if (!PackagePaths.IsGameDir(paths.ReadGameDir())) return IndexOf("game");
        return Math.Clamp(SetupState.Load(paths).Reached, 0, steps.Count - 1);
    }

    void Show(int i)
    {
        if (steps[Math.Max(index, 0)].Key == "download" && i != index) cts?.Cancel();
        index = i;
        passed = false;
        body.Children.Clear();
        titleSign.Text = steps[i].Title;
        stepText.Text = $"{i + 1} / {steps.Count}";
        back.Visibility = i == 0 || steps[i].Key == "done" ? Visibility.Hidden : Visibility.Visible;
        next.Content = steps[i].Key == "done" ? "Open launcher" : "Next";
        RenderTubes();
        SetStatus("", Tube.Dark);
        next.IsEnabled = false;
        steps[i].Enter(body);
        if (IsLoaded) Fx.Arrive(body);
    }

    void RenderTubes()
    {
        tubes.Children.Clear();
        for (int t = 0; t < steps.Count; t++)
        {
            var b = new Border { Width = 22, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(4, 0, 0, 0) };
            var state = t < index || (t == index && passed) ? Tube.Lit : t == index ? Tube.Next : Tube.Dark;
            b.Background = state switch { Tube.Lit => Res("TealCoreBrush"), Tube.Next => Res("AmberCoreBrush"), _ => Res("DarkTubeBrush") };
            if (state != Tube.Dark) b.Effect = Glow(state == Tube.Lit ? "Teal" : "Amber");
            tubes.Children.Add(b);
        }
    }

    void Pass(string msg)
    {
        passed = true;
        SetStatus(msg, Tube.Lit);
        next.IsEnabled = true;
        RenderTubes();
        if (paths != null)
        {
            var s = SetupState.Load(paths);
            if (s.Reached < index) { s.Reached = index; SetupState.Save(paths, s); }
        }
    }

    void Fail(string msg) { passed = false; next.IsEnabled = false; SetStatus(msg, Tube.Fail); RenderTubes(); }
    void Todo(string msg) { passed = false; next.IsEnabled = false; SetStatus(msg, Tube.Next); RenderTubes(); }
    void Working(string msg) { passed = false; next.IsEnabled = false; SetStatus(msg, Tube.Dark); }

    void SetStatus(string msg, Tube state)
    {
        statusText.Text = msg;
        statusTube.Visibility = msg.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        statusText.Foreground = Res(state switch { Tube.Fail => "RedTextBrush", Tube.Next => "AmberTextBrush", Tube.Lit => "TextBrush", _ => "TextDimBrush" });
        statusTube.Background = state switch
        {
            Tube.Lit => Res("TealCoreBrush"), Tube.Next => Res("AmberCoreBrush"), Tube.Fail => Res("RedCoreBrush"), _ => Res("DarkTubeBrush"),
        };
        statusTube.Effect = state == Tube.Dark ? null : Glow(state switch { Tube.Lit => "Teal", Tube.Next => "Amber", _ => "Red" });
    }

    void Advance()
    {
        if (!passed) return;
        if (steps[index].Key == "done")
        {
            var main = new MainWindow(paths!);
            Application.Current.MainWindow = main;
            main.Show();
            Close();
            return;
        }
        var s = SetupState.Load(paths!);
        s.Reached = Math.Max(s.Reached, index + 1);
        SetupState.Save(paths!, s);
        Show(index + 1);
    }

    // ---------------------------------------------------------------- building blocks

    static TextBlock Mono(string s) => new()
    {
        Text = s, FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"), FontSize = 14,
        Foreground = Res("TextDimBrush"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    static Button Btn(string text, Action onClick)
    {
        var b = new Button { Content = text, Padding = new Thickness(18, 8, 18, 8) };
        b.Click += (_, _) => onClick();
        return b;
    }

    static Grid Line(string label, UIElement value, Button? action = null)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, Foreground = Res("TextMuteBrush"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(value, 1);
        g.Children.Add(value);
        if (action != null)
        {
            action.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(action, 2);
            g.Children.Add(action);
        }
        return g;
    }

    static Grid CheckLine(string text, bool ok)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new Border
        {
            Width = 5, Height = 18, CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Center,
            Background = Res(ok ? "TealCoreBrush" : "RedCoreBrush"), Effect = Glow(ok ? "Teal" : "Red"),
        });
        var tb = new TextBlock { Text = text, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        return g;
    }

    // ---------------------------------------------------------------- Get larp

    Border barFill = new();
    TextBlock barText = new();

    string PackageDir => Path.Combine(installParent, "Larp");

    void EnterDownload(StackPanel b)
    {
        if (paths != null && PackagePaths.IsPackage(paths.Root))
        {
            b.Children.Add(Line("Installed in", Mono(paths.Root)));
            b.Children.Add(Line("Version", Mono(paths.BuildInfo())));
            var missing = new[] { "shader-replace", "dlss", "fsr" }.Where(d => !Directory.Exists(Path.Combine(paths.Bin, d))).ToList();
            if (missing.Count == 0) Pass("Installed");
            else
            {
                Fail("Incomplete: no " + string.Join(", ", missing));
                b.Children.Add(Btn("Download again", () => { paths = null; Show(0); }));
            }
            return;
        }

        b.Children.Add(Line("Install to", Mono(PackageDir), Btn("Change", () =>
        {
            var dlg = new OpenFolderDialog { Title = "Install larp in" };
            if (dlg.ShowDialog(this) != true) return;
            installParent = dlg.FolderName;
            Show(0);
        })));

        barFill = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(4), Width = 0, Background = Res("TealCoreBrush"), Effect = Glow("Teal") };
        barText = new TextBlock { Margin = new Thickness(0, 12, 0, 0), Foreground = Res("TextDimBrush") };
        var track = new Grid { Height = 8, Margin = new Thickness(0, 22, 0, 0) };
        track.Children.Add(new Border { Background = Res("DarkTubeBrush"), CornerRadius = new CornerRadius(4) });
        track.Children.Add(barFill);
        b.Children.Add(track);
        b.Children.Add(barText);

        var have = new Button { Style = (Style)Application.Current.FindResource("LinkButton"), Content = "Use an existing Larp folder", Margin = new Thickness(0, 28, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        have.Click += (_, _) => PickExisting();
        b.Children.Add(have);

        _ = StartDownload(Gpu?.Vendor == "AMD" ? "amd" : "nvidia", track);
    }

    void SetBar(FrameworkElement track, double f) => barFill.Width = Math.Clamp(f, 0, 1) * Math.Max(0, track.ActualWidth);

    async Task StartDownload(string vendor, FrameworkElement track)
    {
        cts?.Cancel();
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        string? part = null;
        try
        {
            if (PackagePaths.IsPackage(PackageDir)) { Installed(PackageDir); return; }
            var drive = Path.GetPathRoot(Path.GetFullPath(installParent));
            if (drive != null && new DriveInfo(drive).AvailableFreeSpace < 600L * 1024 * 1024)
            {
                Fail($"Not enough space on {drive}. larp needs 600 MB.");
                return;
            }

            Working("Finding the latest release");
            var asset = await Installer.FindLatest(vendor, ct);
            Working("Downloading " + asset.Tag);
            Directory.CreateDirectory(installParent);
            part = Path.Combine(installParent, asset.Name + ".part");
            var started = DateTime.Now;
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                SetBar(track, (double)p.Done / Math.Max(1, p.Total));
                var secs = Math.Max(0.5, (DateTime.Now - started).TotalSeconds);
                barText.Text = $"{p.Done / 1048576.0:0} / {p.Total / 1048576.0:0} MB   {p.Done / 1048576.0 / secs:0.0} MB/s";
            });
            var sha = await Installer.Download(asset, part, progress, ct);
            if (asset.Sha256 != null && !sha.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                Fail("Download damaged");
                AddRetry(vendor, track);
                return;
            }

            Working("Unpacking");
            var unpack = new Progress<double>(f => SetBar(track, f));
            var dir = installParent;
            var pkg = await Task.Run(() => Installer.Extract(part, dir, unpack, ct), ct);
            File.Delete(part);
            try { InstallRecord.Write(new PackagePaths(pkg), asset, sha, "download"); } catch { /* reports then fall back to BUILD.txt */ }
            Installed(pkg);
        }
        catch (OperationCanceledException) { TryDelete(part); }
        catch (Exception ex)
        {
            TryDelete(part);
            Fail(ex.Message);
            AddRetry(vendor, track);
        }
    }

    static void TryDelete(string? f) { try { if (f != null && File.Exists(f)) File.Delete(f); } catch { } }

    void AddRetry(string vendor, FrameworkElement track)
    {
        if (steps[index].Key != "download") return;
        Button? retry = null;
        retry = Btn("Retry", () => { body.Children.Remove(retry); _ = StartDownload(vendor, track); });
        retry.HorizontalAlignment = HorizontalAlignment.Left;
        retry.Margin = new Thickness(0, 18, 0, 0);
        body.Children.Add(retry);
    }

    /// <summary>The package is in place: put the launcher in it, add shortcuts, remember where it is.</summary>
    void Installed(string root)
    {
        paths = new PackagePaths(root);
        store = new ProfileStore(paths);
        store.Load();
        docs = LarpDocs.Refresh(paths);
        try { AppInstall.Register(paths); } catch { /* shortcuts are a convenience */ }
        if (gpus.Count >= 2)
        {
            try { SystemProbe.SetHighPerformance(paths.LarpExe); } catch { }
        }
        if (steps[index].Key == "download")
        {
            barFill.Width = double.NaN;
            barFill.HorizontalAlignment = HorizontalAlignment.Stretch;
            barText.Text = paths.BuildInfo();
        }
        Pass("Installed");
    }

    void PickExisting()
    {
        var dlg = new OpenFolderDialog { Title = "Your Larp folder" };
        if (dlg.ShowDialog(this) != true) return;
        var found = PackagePaths.IsPackage(dlg.FolderName) ? dlg.FolderName
            : PackagePaths.IsPackage(Path.Combine(dlg.FolderName, "Larp")) ? Path.Combine(dlg.FolderName, "Larp") : null;
        if (found == null) { Fail("No bin\\larp.exe in that folder"); return; }
        cts?.Cancel();
        Installed(found);
        Show(0);
    }

    // ---------------------------------------------------------------- Game folder

    void EnterGame(StackPanel b)
    {
        var dir = paths!.ReadGameDir();
        b.Children.Add(Line("Folder", Mono(dir.Length > 0 ? dir : "—"), Btn(dir.Length > 0 ? "Change" : "Choose", () =>
        {
            var dlg = new OpenFolderDialog { Title = "Game folder" };
            var cur = paths!.ReadGameDir();
            if (Directory.Exists(cur)) dlg.InitialDirectory = cur;
            if (dlg.ShowDialog(this) != true) return;
            var picked = dlg.FolderName;
            if (!PackagePaths.IsGameDir(picked))
                picked = Directory.EnumerateDirectories(picked).FirstOrDefault(PackagePaths.IsGameDir) ?? picked;
            try { paths.WriteGameDir(Path.GetFullPath(picked)); }
            catch (Exception ex) { Fail(ex.Message); return; }
            Show(index);
        })));
        b.Children.Add(new Border { Height = 10 });

        if (dir.Length == 0) { Todo("Choose the game folder"); return; }
        var exe = File.Exists(Path.Combine(dir, PackagePaths.TitleExeName));
        var rpf = File.Exists(Path.Combine(dir, "appdata0.rpf"));
        var ttdb = Path.Combine(dir, "data", "ttdb", "graphics", "ttdb_graphics.ttpf");
        var size = File.Exists(ttdb) ? new FileInfo(ttdb).Length : 0;
        b.Children.Add(CheckLine(PackagePaths.TitleExeName, exe));
        b.Children.Add(CheckLine("appdata0.rpf", rpf));
        b.Children.Add(CheckLine("ttdb_graphics.ttpf, 34,411,776 bytes", size == 34_411_776));

        if (!exe) Fail("No " + PackagePaths.TitleExeName + " in this folder");
        else if (!rpf) Fail("appdata0.rpf is missing");
        else if (size == 0) Fail("ttdb_graphics.ttpf is missing");
        else if (size != 34_411_776) Fail("ttdb_graphics.ttpf is incomplete");
        else Pass("Checked");
    }

    // ---------------------------------------------------------------- Graphics card

    void EnterGpu(StackPanel b)
    {
        if (docs is { IsCompleted: false })
        {
            Working("Reading larp's advice for this card");
            var at = index;
            docs.ContinueWith(_ => Dispatcher.BeginInvoke(() => { if (index == at) Show(at); }));
            return;
        }
        var gpu = Gpu;
        if (gpu != null)
        {
            b.Children.Add(Line("Card", Mono($"{gpu.Name} · {gpu.VramText}")));
            if (gpu.Name.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            {
                Fail("GTX cards can't run the game: no ray tracing");
                return;
            }
        }
        var advice = GpuAdvice.For(paths);
        var rec = gpu != null ? advice.Recommend(gpu) : ("series-x", "", "");
        if (gpu != null)
            b.Children.Add(Line("Advice", Mono($"{advice.Source}: {rec.Item3} → Xbox {(rec.Item1 == "series-x" ? "Series X" : "Series S")}"
                                               + (rec.Item2.Length > 0 ? $", stream budget {rec.Item2} MB" : ""))));
        var active = store!.Profiles.FirstOrDefault(p => p.Name == store.Settings.ActiveProfile) ?? store.Profiles[0];
        var current = SetupState.Load(paths!).Reached > index ? active.Console : rec.Item1;

        b.Children.Add(new Border { Height = 10 });
        foreach (var (value, label, vram) in new[] { ("series-x", "Xbox Series X", "16 GB VRAM or more"), ("series-s", "Xbox Series S", "8–12 GB VRAM") })
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, FontSize = 16, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = vram, Foreground = Res("TextDimBrush"), Margin = new Thickness(0, 2, 0, 0) });
            g.Children.Add(sp);
            if (gpu != null && value == rec.Item1)
            {
                var tag = new TextBlock { Text = "Recommended", Foreground = Res("TealTextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0) };
                Grid.SetColumn(tag, 1);
                g.Children.Add(tag);
            }
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("ChoiceRow"), Content = g, GroupName = "wizconsole", IsChecked = current == value, Width = 560, HorizontalAlignment = HorizontalAlignment.Left };
            var v = value;
            rb.Checked += (_, _) => ChooseConsole(v, rec.Item1 == v ? rec.Item2 : "");
            b.Children.Add(rb);
        }
        ChooseConsole(current, current == rec.Item1 ? rec.Item2 : "");
    }

    void ChooseConsole(string console, string budget)
    {
        var name = console == "series-s" ? "Series S" : "Series X";
        var p = store!.Profiles.FirstOrDefault(x => x.Name == name);
        if (p == null) { p = store.NewDefault(name, console); store.Add(p); }
        p.Console = console;
        if (budget.Length > 0) p.StreamBudget = budget;
        store.Save(p);
        store.Settings.ActiveProfile = p.Name;
        store.SaveSettings();
        Pass(name);
    }

    // ---------------------------------------------------------------- Shader heap (NVIDIA)

    void EnterHeap(StackPanel b)
    {
        var rec = GpuAdvice.For(paths).Heap(Gpu!);
        var value = Mono("…");
        var set = Btn($"Set to {rec} MB", () => _ = SetHeap(rec));
        set.IsEnabled = false;
        b.Children.Add(Line("Current", value, set));
        _ = CheckHeap(value, set, rec);
    }

    async Task CheckHeap(TextBlock value, Button set, int rec)
    {
        Working("Checking");
        var key = steps[index].Key;
        int mib;
        try { mib = await LarpTools.HeapMiB(paths!); }
        catch (Exception ex) { Fail(ex.Message); set.IsEnabled = true; return; }
        if (steps[index].Key != key) return;
        value.Text = mib > 0 ? $"{mib} MiB" : "512 MiB";
        set.IsEnabled = true;
        if (mib >= 1024) { set.Visibility = Visibility.Collapsed; Pass($"{mib} MiB"); }
        else Todo($"Set it to {rec} MB");
    }

    async Task SetHeap(int mb)
    {
        Working("Waiting for Windows");
        var err = await LarpTools.SetHeap(paths!, mb);
        if (err != null) { Todo(err); return; }
        Show(index);
    }

    // ---------------------------------------------------------------- Saves (only when another port left some)

    void EnterSaves(StackPanel b)
    {
        foreach (var (name, dir) in SystemProbe.OtherPortSaves())
            b.Children.Add(Line(name, Mono(dir), Btn("Import", () =>
            {
                try { LarpTools.ImportSaves(paths!, dir); Pass("Imported from " + name); }
                catch (Exception ex) { Fail(ex.Message); }
            })));
        Pass("Optional");
    }

    // ---------------------------------------------------------------- Done

    void EnterDone(StackPanel b)
    {
        var s = SetupState.Load(paths!);
        s.Completed = true;
        s.CompletedAt = DateTime.Now.ToString("s");
        SetupState.Save(paths!, s);
        Pass("");
    }
}

/// <summary>Makes the installed package behave like an installed app: launcher inside it, shortcuts, a pointer to find it.</summary>
public static class AppInstall
{
    public static string DefaultParent =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    static string PointerFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LARP Launcher", "location.txt");

    public static string? KnownPackage()
    {
        try
        {
            if (File.Exists(PointerFile))
            {
                var p = File.ReadAllText(PointerFile).Trim();
                if (PackagePaths.IsPackage(p)) return p;
            }
        }
        catch { }
        var def = Path.Combine(DefaultParent, "Larp");
        return PackagePaths.IsPackage(def) ? def : null;
    }

    public static void Register(PackagePaths paths)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PointerFile)!);
        File.WriteAllText(PointerFile, paths.Root);

        var self = Environment.ProcessPath;
        var target = Path.Combine(paths.Root, "LarpLauncher.exe");
        if (self != null && !string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            File.Copy(self, target, true);

        var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LARP Launcher.lnk");
        var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LARP Launcher.lnk");
        Shortcut(startMenu, target, paths.Root);
        Shortcut(desktop, target, paths.Root);
    }

    static void Shortcut(string lnk, string target, string workDir)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic sc = shell.CreateShortcut(lnk);
        sc.TargetPath = target;
        sc.WorkingDirectory = workDir;
        sc.IconLocation = target + ",0";
        sc.Description = "LARP Launcher";
        sc.Save();
    }
}
