// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace LarpLauncher;

/// <summary>
/// Settings blocks that keep the launcher and larp apart: what is installed, how the profile differs from a stock
/// launch, whose problem a failed run is, the problem report, updates, and every larp switch its docs list.
/// </summary>
public partial class MainWindow
{
    readonly StackPanel SupportPage = new();
    ReleaseAsset? larpUpdate;
    LauncherUpdate.Release? launcherUpdate;
    string updateNote = "";
    bool updating;
    string runKind = "profile";
    RunRecord? currentRun;

    Integrity PackageIntegrity => Integrity.Check(paths);
    List<string> Drift => store.Stock.Drift;

    Verdict CurrentVerdict() => Boundary.Judge(paths, RunRecord.Load(paths, "profile"), RunRecord.Load(paths, "stock"),
        PackageIntegrity, store.Stock);

    string GpuText()
    {
        var g = SystemProbe.Primary(GpuList);
        return g == null ? "not detected" : $"{g.Name}, {g.VramText}";
    }

    // ================================================================ Settings: package, launcher, problems

    void BuildSupportPage()
    {
        var page = SupportPage;
        page.Children.Clear();
        var integrity = PackageIntegrity;
        var rec = InstallRecord.Load(paths);

        var pkg = Section(page, "larp package");
        Row(pkg, "Version", rec?.Asset is { Length: > 0 } a ? a : "Installed before this launcher kept a record", Mono(paths.BuildInfo()), 420);
        Row(pkg, "Files", integrity.State switch
        {
            PackageState.Official => null,
            PackageState.Modified => "Reports about this package can't go to larp. Reinstall below restores its own files.",
            PackageState.Broken => "Reinstall below restores the missing files.",
            _ => null,
        }, StateText(integrity.State switch
        {
            PackageState.Official => ("As released · " + integrity.Summary, Tube.Lit),
            PackageState.Modified => ("Modified · " + integrity.Summary, Tube.Next),
            PackageState.Broken => ("Incomplete · " + integrity.Summary, Tube.Fail),
            _ => ("Unverified · " + integrity.Summary, Tube.Dark),
        }), 420);
        Row(pkg, "Launcher match", Drift.Count == 0 ? null : string.Join("\n", Drift),
            StateText(Drift.Count == 0
                ? (store.Stock.FromPackage ? "Launches exactly as bin\\launch.ps1" : "Using built-in stock values", Tube.Lit)
                : ($"{Drift.Count} change(s) in this larp the launcher doesn't mirror", Tube.Next)), 420);

        bool repair = integrity.State is PackageState.Modified or PackageState.Broken;
        var upd = larpUpdate != null ? Btn($"Update to {larpUpdate.Tag}", () => _ = UpdateLarp(larpUpdate, false))
            : repair ? Btn("Reinstall", () => _ = RepairLarp())
            : Btn("Check", () => _ = CheckUpdates(true));
        upd.IsEnabled = !updating && !GameRunning;
        Row(pkg, "Updates", updateNote.Length > 0 ? updateNote
            : "Keeps game-dir.txt, options.ini, controls.ini, saves, settings, shader cache, logs and mods.", upd, 200);

        var launcher = Section(page, "Launcher");
        var lupd = launcherUpdate != null
            ? Btn($"Update to {launcherUpdate.Tag}", () => _ = UpdateLauncher())
            : Btn("Check", () => _ = CheckUpdates(true));
        lupd.IsEnabled = !updating;
        Row(launcher, "Version " + ProblemReport.LauncherVersion, "Profiles and settings stay in Larp\\launcher\\ across updates.", lupd, 200);

        var v = CurrentVerdict();
        var diff = StockCompare.Diff(paths, store.Stock, profile);
        var probs = Section(page, "Problems");
        if (v.Owner != Side.None)
            probs.Children.Add(Notice($"{v.Title}. {v.Why}", v.Owner switch { Side.Larp => Tube.Fail, Side.Launcher => Tube.Fail, _ => Tube.Next }));
        Row(probs, $"Differences from stock: {(diff.Count == 0 ? "none" : diff.Count.ToString())}",
            diff.Count == 0 ? $"{profile.Name} launches exactly as {(profile.Console == "series-s" ? "series-s.cmd" : "series-x.cmd")} would."
                            : string.Join("\n", diff.Select(d => $"{d.What}: stock {d.Stock}, {profile.Name} {d.Profile}")),
            Btn("Copy", () => { Clipboard.SetText(string.Join("\n", diff.Select(d => $"{d.What}: stock {d.Stock}, profile {d.Profile}"))); SetStatus("Copied", "", Tube.Dark); }),
            120);
        var stockBtn = Btn("Run " + (profile.Console == "series-s" ? "series-s" : "series-x"), LaunchStock);
        stockBtn.IsEnabled = !GameRunning && PackagePaths.IsGameDir(paths.ReadGameDir()) && File.Exists(Path.Combine(paths.Bin, "launch.ps1"));
        Row(probs, "Test with stock launch",
            "Runs larp's own bin\\launch.ps1 with none of the launcher's settings. Fails too: larp's problem. Works: the launcher's.",
            stockBtn, 200);
        Row(probs, "Problem report",
            "A zip with the release asset, checksums, the exact command, differences from stock, both runs and larp's zip-logs. " +
            "Opens the tracker the verdict points to.",
            Btn("Create", () => _ = CreateReport()), 200);
    }

    static FrameworkElement StateText((string Text, Tube Kind) s)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var tube = TubeBar(s.Kind, 18);
        tube.Margin = new Thickness(0, 0, 12, 0);
        sp.Children.Add(tube);
        sp.Children.Add(new TextBlock { Text = s.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 });
        return sp;
    }

    // ================================================================ runs and verdicts

    void BeginRun(string kind, Profile p, int differences)
    {
        runKind = kind;
        currentRun = new RunRecord
        {
            Kind = kind, Profile = kind == "stock" ? "stock bin\\launch.ps1" : p.Name, Console = p.Console,
            Started = DateTime.Now.ToString("s"), Differences = differences,
        };
    }

    void StartFailed(Exception ex)
    {
        if (currentRun == null) return;
        currentRun.StartFailed = true;
        currentRun.StartError = ex.Message;
        currentRun.Save(paths);
        currentRun = null;
    }

    /// <summary>Records how the run ended and returns whose problem a failure is.</summary>
    Verdict EndRun(int? code)
    {
        if (currentRun != null && DateTime.TryParse(currentRun.Started, out var started))
        {
            currentRun.ExitCode = code;
            currentRun.Minutes = (DateTime.Now - started).TotalMinutes;
            currentRun.LogWritten = Boundary.LogWritten(paths, started);
            currentRun.Save(paths);
        }
        currentRun = null;
        return CurrentVerdict();
    }

    /// <summary>series-x.cmd / series-s.cmd without its closing pause: bin\launch.ps1, in its own console window.</summary>
    void LaunchStock()
    {
        if (GameRunning) return;
        var console = profile.Console == "series-s" ? "series-s" : "series-x";
        if (MessageBox.Show(this,
                $"Start the game the stock way ({console}.cmd): larp's own bin\\launch.ps1, with options.ini and none of the launcher's settings. " +
                "Mods the profile switched off are switched back on, as they are without the launcher.\n\nPlay until the problem shows or clearly doesn't, then close the game.",
                "Test with stock launch", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        var modErrors = ApplyMods(new Profile());
        if (modErrors.Count > 0) SetStatus("Some mods could not be switched back on", string.Join(", ", modErrors), Tube.Next);
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, WorkingDirectory = paths.Root,
        };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(paths.Bin, "launch.ps1") }) psi.ArgumentList.Add(a);
        if (console == "series-s") psi.ArgumentList.Add("-SeriesS");
        BeginRun("stock", profile, 0);
        try { runner.Start(psi); }
        catch (Exception ex)
        {
            StartFailed(ex);
            MessageBox.Show(this, ex.Message, "The stock launch did not start", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        runningProfile = $"Stock launch ({console}.cmd)";
        UpdateRunState();
        BuildModsPage();
        BuildSupportPage();
    }

    async Task CreateReport()
    {
        SetCursorWait(true);
        try
        {
            var since = DateTime.Now;
            string? zipLogs = null;
            try
            {
                await GameRunner.Capture(paths, ["zip-logs"]);
                zipLogs = ProblemReport.NewestZipLogs(paths, since);
            }
            catch { /* the report still has the launcher's side */ }
            var v = CurrentVerdict();
            var text = ProblemReport.Text(paths, profile, store.Stock, v, PackageIntegrity, StockCompare.Diff(paths, store.Stock, profile), Drift, GpuText());
            var file = ProblemReport.Write(paths, text, profile, zipLogs);
            Clipboard.SetText(text);
            OpenPath(paths.Logs);
            switch (v.Owner)
            {
                case Side.Launcher:
                    OpenUrl(ProblemReport.LauncherIssueUrl(v, text));
                    SetStatus("Report for the launcher", Path.GetFileName(file) + " · summary copied; attach the zip to the issue", Tube.Lit);
                    break;
                case Side.Larp:
                    OpenUrl(ProblemReport.LarpIssues);
                    SetStatus("Report for larp", Path.GetFileName(file) + " · summary copied; attach the zip to the issue", Tube.Lit);
                    break;
                default:
                    SetStatus("Report created", "Whose problem it is isn't known yet: run the stock launch test first.", Tube.Next);
                    break;
            }
        }
        catch (Exception ex) { SetStatus("Could not create the report", ex.Message, Tube.Fail); }
        finally { SetCursorWait(false); }
        BuildSupportPage();
    }

    void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { SetStatus("Could not open the browser", ex.Message, Tube.Fail); }
    }

    // ================================================================ updates

    async Task CheckUpdates(bool userAsked)
    {
        if (updating) return;
        try
        {
            if (userAsked) updateNote = "Checking…";
            if (userAsked) BuildSupportPage();
            larpUpdate = await LarpUpdate.Available(paths, CancellationToken.None);
            try { launcherUpdate = await LauncherUpdate.Available(CancellationToken.None); }
            catch { launcherUpdate = null; }
            updateNote = larpUpdate != null ? $"{larpUpdate.Tag} is out ({larpUpdate.Name}). The first start after it recompiles shaders." :
                userAsked ? "larp is up to date." : "";
            if (!userAsked && (larpUpdate != null || launcherUpdate != null) && !statusPinned && !GameRunning)
                SetStatus("Update available",
                    string.Join(" · ", new[] { larpUpdate != null ? "larp " + larpUpdate.Tag : null, launcherUpdate != null ? "launcher " + launcherUpdate.Tag : null }
                        .Where(s => s != null)) + " · Settings", Tube.Next);
        }
        catch (Exception ex) { if (userAsked) updateNote = "Couldn't check: " + ex.Message; }
        BuildSupportPage();
    }

    /// <summary>Puts the released files back: the newest release of the same build, even when it is the installed one.</summary>
    async Task RepairLarp()
    {
        ReleaseAsset asset;
        try
        {
            SetCursorWait(true);
            asset = await Installer.FindLatest(LarpUpdate.Flavor(paths), CancellationToken.None);
        }
        catch (Exception ex) { SetStatus("Couldn't find the larp release", ex.Message, Tube.Fail); return; }
        finally { SetCursorWait(false); }
        await UpdateLarp(asset, true);
    }

    async Task UpdateLarp(ReleaseAsset? target, bool reinstall)
    {
        if (target == null || updating) return;
        var running = GameRunner.LarpProcesses(paths);
        bool busy = GameRunning || running.Count > 0;
        running.ForEach(p => p.Dispose());
        if (busy)
        {
            MessageBox.Show(this, "Close the game first.", "Update larp", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this,
                $"{(reinstall ? "Reinstall larp from" : "Update larp to")} {target.Tag}?\n\nDownloads {target.Name} ({target.Size / 1048576.0:0} MB) and replaces bin\\ and larp's scripts. " +
                "Your game folder setting, options.ini, controls.ini, saves, settings, shader cache, logs, mods and profiles stay. " +
                "The current bin\\ is kept in launcher\\backup\\ until the next update.",
                reinstall ? "Reinstall larp" : "Update larp", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        updating = true;
        try
        {
            var progress = new Progress<(string Step, double Fraction)>(p =>
            {
                updateNote = $"{p.Step} · {p.Fraction * 100:0}%";
                SetStatus("Updating larp", updateNote, Tube.Dark);
            });
            BuildSupportPage();
            await LarpUpdate.Apply(paths, target, progress, CancellationToken.None);
            larpUpdate = null;
            updateNote = $"{(reinstall ? "Reinstalled" : "Updated to")} {target.Tag}.";
            store.Load();
            profile = store.Profiles.FirstOrDefault(p => p.Name == profile.Name) ?? store.Profiles[0];
            BuildText.Text = paths.BuildInfo();
            _ = RefreshDocs();
            SetStatus("larp updated", target.Tag + " · the first start recompiles shaders", Tube.Lit);
        }
        catch (Exception ex)
        {
            updateNote = "Update failed: " + ex.Message;
            SetStatus("larp was not updated", ex.Message, Tube.Fail);
        }
        finally { updating = false; }
        BuildAllPages();
        BuildSupportPage();
    }

    async Task UpdateLauncher()
    {
        if (launcherUpdate == null || updating) return;
        updating = true;
        try
        {
            SetStatus("Updating the launcher", launcherUpdate.Tag, Tube.Dark);
            await LauncherUpdate.Apply(launcherUpdate, CancellationToken.None);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            SetStatus("The launcher was not updated", ex.Message, Tube.Fail);
            updating = false;
            BuildSupportPage();
        }
    }

    async Task RefreshDocs()
    {
        bool got;
        try { got = await LarpDocs.Refresh(paths); } catch { got = false; }
        if (got)
        {
            loading = true;
            try { BuildAdvancedPage(); } finally { loading = false; }
            BuildSetupPage();
        }
    }

    // ================================================================ every switch larp documents

    static readonly HashSet<string> NotOffered = new(StringComparer.OrdinalIgnoreCase)
    {
        "LARP_GAME_DIR", "LARP_DXC_JOBS",   // set by the launcher from game-dir.txt / build-time only
    };

    /// <summary>
    /// The switches of larp's environment-variables.md for the installed release that the pages above don't
    /// offer. A switch larp adds shows up here with its docs, without a launcher update. Nothing is set unless
    /// the player sets it.
    /// </summary>
    void BuildMoreSwitches(Panel page)
    {
        var (md, from) = LarpDocs.CachedWithSource(paths, LarpDocs.EnvFile);
        var known = new HashSet<string>(EnvCatalog.All.Select(o => o.Key), StringComparer.OrdinalIgnoreCase);
        known.UnionWith(StockLaunch.Managed);
        known.UnionWith(NotOffered);
        var docs = md == null ? [] : DocSwitch.Parse(md).Where(d => !known.Contains(d.Key)).ToList();
        int set = docs.Count(d => profile.GetEnv(d.Key).Length > 0);

        var list = new StackPanel { Visibility = set > 0 ? Visibility.Visible : Visibility.Collapsed };
        var toggle = Btn(list.Visibility == Visibility.Visible ? "Hide" : "Show", () => { });
        toggle.Click += (_, _) =>
        {
            list.Visibility = list.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            toggle.Content = list.Visibility == Visibility.Visible ? "Hide" : "Show";
        };
        var note = md == null
            ? "larp's docs for this release haven't been downloaded yet."
            : $"{docs.Count} more from larp's docs ({(from == "main" ? "main branch, from the mirror: GitHub was unreachable" : from)})" + (set > 0 ? $", {set} set in this profile" : "") + ". Empty = larp's default.";
        var sec = Section(page, "All larp switches", note, md == null ? null : toggle);
        if (md == null) return;

        var filter = new TextBox { Margin = new Thickness(0, 4, 0, 10) };
        var filterHost = new Grid();
        filterHost.Children.Add(filter);
        var hint = new TextBlock
        {
            Text = "Filter", Foreground = Res("TextMuteBrush"), IsHitTestVisible = false, Margin = new Thickness(11, 4, 0, 10),
            VerticalAlignment = VerticalAlignment.Center,
        };
        filterHost.Children.Add(hint);
        list.Children.Add(filterHost);
        sec.Children.Add(list);

        var rows = new List<(DocSwitch Doc, FrameworkElement Row)>();
        string group = "";
        foreach (var d in docs)
        {
            if (d.Group != group)
            {
                group = d.Group;
                list.Children.Add(Dim(group, 12.5, 14));
            }
            var key = d.Key;
            var choices = d.Choices;
            FrameworkElement control = choices.Count > 0
                ? Combo(new[] { new Choice("", "larp default") }.Concat(choices.Select(c => new Choice(c, c))), profile.GetEnv(key),
                    v => { profile.SetEnv(key, v); Changed(); })
                : TextField(profile.GetEnv(key), "larp default", null, v => { profile.SetEnv(key, v); Changed(); }, mono: true);
            var help = DocSwitch.Plain($"Default {d.Default}. {d.Description}");
            if (help.Length > 400) help = help[..400].TrimEnd() + "…";
            var before = list.Children.Count;
            Row(list, key, help, control, 220);
            rows.Add((d, (FrameworkElement)list.Children[before]));
        }
        filter.TextChanged += (_, _) =>
        {
            var q = filter.Text.Trim();
            hint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (d, row) in rows)
                row.Visibility = q.Length == 0 || d.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || d.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;
        };
    }
}
