// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LarpLauncher;

public sealed record Gpu(string Name, string Vendor, long Vram, bool Integrated)
{
    public double VramGb => Vram / 1073741824.0;
    public string VramText => Vram > 0 ? $"{Math.Round(VramGb):0} GB" : "VRAM unknown";
}

/// <summary>What the PC has: graphics cards, the Windows GPU preference, saves left by other ports.</summary>
public static class SystemProbe
{
    const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    const string PrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static List<Gpu> Gpus()
    {
        var list = new List<Gpu>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (cls == null) return list;
            foreach (var sub in cls.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
            {
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    var id = (k?.GetValue("MatchingDeviceId") as string ?? "").ToLowerInvariant();
                    var name = k?.GetValue("DriverDesc") as string ?? "";
                    if (!id.StartsWith(@"pci\ven_") || name.Length == 0) continue;
                    var vendor = id.Contains("ven_10de") ? "NVIDIA" : id.Contains("ven_1002") ? "AMD" : id.Contains("ven_8086") ? "Intel" : "Other";
                    long vram = 0;
                    var q = k!.GetValue("HardwareInformation.qwMemorySize");
                    if (q != null) vram = Convert.ToInt64(q);
                    else if (k.GetValue("HardwareInformation.MemorySize") is byte[] b && b.Length >= 4) vram = BitConverter.ToUInt32(b, 0);
                    else if (k.GetValue("HardwareInformation.MemorySize") is int i) vram = (uint)i;
                    bool integrated = (vendor == "Intel" && !name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                                      || (vendor == "AMD" && vram > 0 && vram < 2.5 * 1073741824.0);
                    if (list.All(g => g.Name != name)) list.Add(new Gpu(name, vendor, vram, integrated));
                }
                catch { /* a key we may not read */ }
            }
        }
        catch { }
        return list;
    }

    public static Gpu? Primary(List<Gpu> gpus) =>
        gpus.Where(g => !g.Integrated).OrderByDescending(g => g.Vram).FirstOrDefault() ?? gpus.OrderByDescending(g => g.Vram).FirstOrDefault();

    /// <summary>Console model and stream budget the larp docs recommend for this much VRAM.</summary>
    public static (string Console, string Budget, string Why) Recommend(Gpu g)
    {
        var gb = g.VramGb;
        if (gb >= 15) return ("series-x", "", "16 GB or more");
        if (gb >= 11) return ("series-s", "", "12 GB");
        if (gb >= 7) return ("series-s", "2500", "8–10 GB");
        return ("series-s", "1500", "6 GB");
    }

    public static bool HighPerformanceSet(string exe)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(PrefKey);
            return k?.GetValue(exe) is string v && Regex.IsMatch(v, @"(^|;)GpuPreference=2;");
        }
        catch { return false; }
    }

    /// <summary>What Settings > Display > Graphics writes for "High performance".</summary>
    public static void SetHighPerformance(string exe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(PrefKey);
        var old = k.GetValue(exe) as string ?? "";
        var parts = old.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("GpuPreference=")).ToList();
        parts.Add("GpuPreference=2");
        k.SetValue(exe, string.Join(";", parts) + ";");
    }

    public static List<(string Name, string Dir)> OtherPortSaves()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var list = new List<(string, string)>();
        foreach (var (name, sub) in new[] { ("Darner", "darner"), ("VIctory", "victory") })
        {
            var dir = Path.Combine(local, sub, "data", PackagePaths.TitleId);
            if (Directory.Exists(Path.Combine(dir, "saves"))) list.Add((name, dir));
        }
        return list;
    }
}

public partial class MainWindow
{
    sealed class Step
    {
        public required string Title;
        public Tube State;
        public string Value = "";
        public string Word = "";
        public string? Detail;
        public Button? Action;
        public bool Required = true;
        public bool Plain;   // a plain word rather than a measured value or path
    }

    const long TtdbBytes = 34_411_776;
    readonly Dictionary<string, Tube> lastTubes = new();
    bool setupIgnited;
    string? heapText;        // cached `larp nv-profile` reading
    bool heapChecking;

    List<Gpu>? gpus;
    List<Gpu> GpuList => gpus ??= SystemProbe.Gpus();

    /// <summary>Required steps all lit: the launcher opens on Play instead of Setup.</summary>
    bool SetupComplete => BuildSteps().Where(s => s.Required).All(s => s.State == Tube.Lit || s.State == Tube.Dark);

    List<Step> BuildSteps()
    {
        var steps = new List<Step>();

        // 1. Larp files
        var missing = new[] { ("larp.exe", File.Exists(paths.LarpExe)), ("shader-replace", Directory.Exists(Path.Combine(paths.Bin, "shader-replace"))),
                              ("dlss", Directory.Exists(Path.Combine(paths.Bin, "dlss"))), ("fsr", Directory.Exists(Path.Combine(paths.Bin, "fsr"))) }
            .Where(x => !x.Item2).Select(x => x.Item1).ToList();
        steps.Add(missing.Count == 0
            ? new Step { Title = "Larp files", State = Tube.Lit, Value = "larp.exe · shader-replace · dlss · fsr", Word = "" }
            : new Step
            {
                Title = "Larp files", State = Tube.Fail, Value = "missing: " + string.Join(", ", missing), Word = "MISSING",
                Detail = "Run setup again to reinstall.",
            });

        // 2. Game folder
        var dir = paths.ReadGameDir();
        var change = Btn(dir.Length == 0 ? "Choose folder" : "Change", PickGameFolder);
        var game = new Step { Title = "Game folder", Value = dir.Length > 0 ? dir : "not set", Plain = dir.Length == 0, Action = change };
        var ttdb = Path.Combine(dir, "data", "ttdb", "graphics", "ttdb_graphics.ttpf");
        if (dir.Length == 0) { game.State = Tube.Next; game.Word = "TO DO"; game.Detail = "Pick the folder that holds " + PackagePaths.TitleExeName + "."; }
        else if (!PackagePaths.IsGameDir(dir)) { game.State = Tube.Fail; game.Word = "FIX"; game.Detail = "No " + PackagePaths.TitleExeName + " in this folder."; }
        else if (!File.Exists(Path.Combine(dir, "appdata0.rpf"))) { game.State = Tube.Fail; game.Word = "FIX"; game.Detail = "appdata0.rpf must sit in the same folder as the game exe."; }
        else if (!File.Exists(ttdb)) { game.State = Tube.Fail; game.Word = "FIX"; game.Detail = @"data\ttdb\graphics\ttdb_graphics.ttpf is missing. Recheck your download."; }
        else if (new FileInfo(ttdb).Length != TtdbBytes) { game.State = Tube.Fail; game.Word = "FIX"; game.Detail = $"ttdb_graphics.ttpf is {new FileInfo(ttdb).Length:N0} bytes, not {TtdbBytes:N0}. Recheck your download."; }
        else { game.State = Tube.Lit; game.Word = ""; }
        steps.Add(game);

        // 3. Graphics card
        var gpu = SystemProbe.Primary(GpuList);
        if (gpu == null)
            steps.Add(new Step { Title = "Graphics card", State = Tube.Dark, Plain = true, Value = "not detected", Word = "UNKNOWN", Required = false });
        else if (gpu.Name.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            steps.Add(new Step
            {
                Title = "Graphics card", State = Tube.Fail, Value = gpu.Name + " · " + gpu.VramText, Word = "UNSUPPORTED",
                Detail = "GTX cards have no hardware ray tracing, which the game needs.",
            });
        else
        {
            var (console, budget, why) = SystemProbe.Recommend(gpu);
            var label = console == "series-x" ? "Series X" : "Series S";
            bool matches = profile.Console == console && (budget.Length == 0 || profile.StreamBudget == budget);
            var s = new Step { Title = "Graphics card", Value = $"{gpu.Name} · {gpu.VramText}" };
            if (matches) { s.State = Tube.Lit; s.Word = label.ToUpperInvariant(); }
            else
            {
                s.State = Tube.Next; s.Word = "ADJUST";
                s.Detail = $"For {why}: Xbox {label}" + (budget.Length > 0 ? $", stream budget {budget} MB." : ".");
                s.Action = Btn("Use for " + profile.Name, () =>
                {
                    profile.Console = console;
                    if (budget.Length > 0) profile.StreamBudget = budget;
                    Changed();
                    BuildAllPages();
                });
            }
            steps.Add(s);
        }

        // 4. NVIDIA shader heap
        if (gpu?.Vendor != "NVIDIA")
            steps.Add(new Step { Title = "NVIDIA shader heap", State = Tube.Dark, Plain = true, Value = "not an NVIDIA card", Word = "N/A", Required = false });
        else
        {
            var rec = gpu.VramGb >= 11 ? 2048 : 1024;
            var s = new Step { Title = "NVIDIA shader heap" };
            var mib = heapText == null ? -1 : int.TryParse(Regex.Match(heapText, @"shader heap (\d+) MiB").Groups[1].Value, out var n) ? n : 0;
            if (heapText == null)
            {
                s.State = Tube.Dark; s.Plain = true; s.Value = "checking…"; s.Word = "…";
                if (!heapChecking) _ = CheckHeap();
            }
            else if (mib >= 1024) { s.State = Tube.Lit; s.Value = $"{mib} MiB"; s.Word = ""; }
            else
            {
                s.State = Tube.Next; s.Word = "TO DO";
                s.Value = mib > 0 ? $"{mib} MiB" : "driver default (512 MiB)";
                s.Action = Btn($"Set {rec} MB", () => _ = SetHeap(rec));
            }
            steps.Add(s);
        }

        // 5. GPU preference: only on PCs with two graphics chips
        if (GpuList.Count < 2) { }
        else if (SystemProbe.HighPerformanceSet(paths.LarpExe))
            steps.Add(new Step { Title = "GPU preference", State = Tube.Lit, Plain = true, Value = "high performance", Word = "" });
        else
            steps.Add(new Step
            {
                Title = "GPU preference", State = Tube.Next, Plain = true, Value = "Windows decides", Word = "TO DO",
                Action = Btn("Use high performance", () =>
                {
                    try { SystemProbe.SetHighPerformance(paths.LarpExe); }
                    catch (Exception ex) { SetStatus("Could not set the GPU preference", ex.Message, Tube.Fail); }
                    BuildSetupPage();
                }),
            });

        // 6. Saves from another port (optional)
        var have = Directory.Exists(Path.Combine(paths.Data, PackagePaths.TitleId, "saves")) &&
                   Directory.EnumerateFileSystemEntries(Path.Combine(paths.Data, PackagePaths.TitleId, "saves")).Any();
        var sources = SystemProbe.OtherPortSaves();
        var saves = new Step { Title = "Saves", Required = false };
        if (sources.Count == 0 && !have) { }
        else if (sources.Count > 0)
        {
            var (name, src) = sources[0];
            saves.State = have ? Tube.Lit : Tube.Next; saves.Word = have ? "" : "OPTIONAL";
            saves.Plain = true; saves.Value = $"found in {name}";
            saves.Action = Btn($"Copy from {name}", () => CopySaves(src));
        }
        else
        {
            saves.State = have ? Tube.Lit : Tube.Dark; saves.Word = have ? "" : "SKIP";
            saves.Plain = true; saves.Value = have ? "saves present" : "none from Darner or VIctory";
            saves.Action = Btn("From folder", () =>
            {
                var dlg = new OpenFolderDialog { Title = "Pick the folder that holds saves and storage" };
                if (dlg.ShowDialog(this) == true) CopySaves(dlg.FolderName);
            });
        }
        if (sources.Count > 0 || have) steps.Add(saves);

        // 7. First launch
        var pipelines = Path.Combine(paths.Cache, "pipelines");
        bool built = Directory.Exists(pipelines) && Directory.EnumerateFiles(pipelines, "*", SearchOption.AllDirectories).Any();
        steps.Add(built
            ? new Step { Title = "First launch", State = Tube.Lit, Plain = true, Value = "shader cache built", Word = "" }
            : new Step
            {
                Title = "First launch", State = Tube.Next, Plain = true, Value = "not run yet", Word = "NEXT",
                Action = LaunchStepButton(),
            });
        return steps;
    }

    Button LaunchStepButton()
    {
        var b = Btn("Launch", Launch);
        b.IsEnabled = PackagePaths.IsGameDir(paths.ReadGameDir()) && File.Exists(paths.LarpExe) && !GameRunning;
        return b;
    }

    void BuildSetupPage()
    {
        var page = SetupPage;
        page.Children.Clear();
        var steps = BuildSteps();
        var counted = steps.Where(s => s.Required && s.State != Tube.Dark).ToList();
        var lit = counted.Count(s => s.State == Tube.Lit);
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock
        {
            Text = $"{lit} of {counted.Count} done", FontSize = 14, Foreground = Res("TextDimBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0),
        });
        head.Children.Add(Btn("Run setup again", RunSetupAgain));
        var list = Section(page, "Setup", null, head);
        int i = 0;
        foreach (var s in steps)
        {
            var (row, tube, wash) = StepRow(s);
            list.Children.Add(row);
            bool newlyLit = s.State == Tube.Lit && lastTubes.TryGetValue(s.Title, out var before) && before != Tube.Lit;
            if (s.State == Tube.Lit && (!setupIgnited || newlyLit)) Ignite(tube, wash, TimeSpan.FromMilliseconds(newlyLit ? 0 : 120 + i * 110));
            lastTubes[s.Title] = s.State;
            i++;
        }
        setupIgnited = true;

        UpdateRunState();
    }

    (Border Row, Border Tube, Border Wash) StepRow(Step s)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tube = TubeBar(s.State, 28);
        grid.Children.Add(tube);

        var title = new TextBlock { Text = s.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(20, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        var value = s.Plain
            ? new TextBlock { Text = s.Value, FontSize = 14, Foreground = Res(s.State == Tube.Dark ? "TextMuteBrush" : "TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
            : Mono(s.Value, s.State == Tube.Dark ? "TextMuteBrush" : "TextDimBrush");
        value.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);

        var word = new TextBlock
        {
            Text = s.Word, FontFamily = Font("LabelFont"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 96, TextAlignment = TextAlignment.Right,
            Foreground = Res(s.State switch { Tube.Lit => "TealTextBrush", Tube.Next => "AmberTextBrush", Tube.Fail => "RedTextBrush", _ => "TextMuteBrush" }),
        };
        Grid.SetColumn(word, 3);
        grid.Children.Add(word);

        if (s.Action != null)
        {
            s.Action.Margin = new Thickness(18, 0, 0, 0);
            s.Action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(s.Action, 4);
            grid.Children.Add(s.Action);
        }

        if (s.Detail != null)
        {
            var d = Dim(s.Detail, 13, 8);
            d.Margin = new Thickness(20, 8, 16, 0);
            Grid.SetRow(d, 1);
            Grid.SetColumn(d, 1);
            Grid.SetColumnSpan(d, 2);
            grid.Children.Add(d);
        }

        var wash = new Border { Background = RowWash(s.State) };
        var holder = new Grid();
        holder.Children.Add(wash);
        holder.Children.Add(new Border { Padding = new Thickness(18, 14, 18, 14), Child = grid });
        var edge = s.State switch { Tube.Next => "AmberColor", Tube.Fail => "RedColor", _ => "" };
        var row = new Border
        {
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8), Child = holder,
            BorderBrush = edge.Length == 0
                ? Res("LineBrush")
                : new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)Application.Current.FindResource(edge)) { Opacity = 0.55 },
        };
        Fx.Lift(row);
        return (row, tube, wash);
    }

    void RunSetupAgain()
    {
        var wizard = new SetupWizard(paths, Path.GetDirectoryName(paths.Root) ?? paths.Root);
        Application.Current.MainWindow = wizard;
        wizard.Show();
        Close();
    }

    void PickGameFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Pick the game folder (the one with " + PackagePaths.TitleExeName + ")" };
        var cur = paths.ReadGameDir();
        if (Directory.Exists(cur)) dlg.InitialDirectory = cur;
        if (dlg.ShowDialog(this) != true) return;
        var picked = dlg.FolderName;
        if (!PackagePaths.IsGameDir(picked))
        {
            // People often pick the parent; look one level down.
            var child = Directory.EnumerateDirectories(picked).FirstOrDefault(PackagePaths.IsGameDir);
            if (child != null) picked = child;
        }
        try { paths.WriteGameDir(Path.GetFullPath(picked)); }
        catch (Exception ex) { SetStatus("Could not write game-dir.txt", ex.Message, Tube.Fail); }
        BuildSetupPage();
        RefreshPreview();
    }

    async Task CheckHeap()
    {
        heapChecking = true;
        try
        {
            var (_, output) = await GameRunner.Capture(paths, ["nv-profile"]);
            heapText = output;
        }
        catch (Exception ex) { heapText = "error: " + ex.Message; }
        finally { heapChecking = false; }
        if (IsLoaded) BuildSetupPage();
    }

    async Task SetHeap(int mb)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(paths.LarpExe, $"nv-profile --mb {mb}")
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = paths.Root, WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p != null) { GameRunner.ToolPids[p.Id] = 0; await p.WaitForExitAsync(); GameRunner.ToolPids.TryRemove(p.Id, out _); }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            SetStatus("Shader heap not changed", "Administrator permission was declined.", Tube.Next);
            return;
        }
        catch (Exception ex)
        {
            SetStatus("Could not set the shader heap", ex.Message, Tube.Fail);
            return;
        }
        heapText = null;
        await CheckHeap();
    }

    void CopySaves(string src)
    {
        if (GameRunning)
        {
            MessageBox.Show(this, "Close the game first.", "Import saves", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!Directory.Exists(Path.Combine(src, "saves")))
        {
            var nested = Path.Combine(src, PackagePaths.TitleId);
            if (Directory.Exists(Path.Combine(nested, "saves"))) src = nested;
            else
            {
                MessageBox.Show(this, "That folder has no saves folder in it.", "Import saves", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        var dst = Path.Combine(paths.Data, PackagePaths.TitleId);
        bool existing = Directory.Exists(Path.Combine(dst, "saves")) || Directory.Exists(Path.Combine(dst, "storage"));
        var msg = $"Copy saves and storage from\n{src}\ninto Larp?" + (existing ? "\n\nYour current Larp saves move to a backup folder first." : "");
        if (MessageBox.Show(this, msg, "Import saves", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            Directory.CreateDirectory(dst);
            if (existing)
            {
                var backup = Path.Combine(dst, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(backup);
                foreach (var d in new[] { "saves", "storage" })
                    if (Directory.Exists(Path.Combine(dst, d))) Directory.Move(Path.Combine(dst, d), Path.Combine(backup, d));
            }
            CopyDir(Path.Combine(src, "saves"), Path.Combine(dst, "saves"));
            if (Directory.Exists(Path.Combine(src, "storage"))) CopyDir(Path.Combine(src, "storage"), Path.Combine(dst, "storage"));
            SetStatus("Saves imported", Path.Combine(dst, "saves"), Tube.Lit);
        }
        catch (Exception ex) { SetStatus("Could not import saves", ex.Message, Tube.Fail); }
        BuildSetupPage();
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.EnumerateDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
