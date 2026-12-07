// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace LarpLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        string? root = null;
        bool forceSetup = false;
        string installParent = AppInstall.DefaultParent;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--root", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length) root = e.Args[i + 1];
            if (e.Args[i].Equals("--setup", StringComparison.OrdinalIgnoreCase)) forceSetup = true;
            if (e.Args[i].Equals("--install-parent", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length) installParent = e.Args[i + 1];
        }

        // larp next to the launcher (its folder, a Larp folder beside it, one level up), else where setup installed it.
        var exeDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        bool installed = false;   // found through the install pointer, not --root or a folder beside the exe
        if (root == null)
        {
            foreach (var c in new[] { exeDir, Path.Combine(exeDir, "Larp"), Path.GetDirectoryName(exeDir) ?? exeDir })
                if (PackagePaths.IsPackage(c)) { root = c; break; }
            if (root == null && installParent == AppInstall.DefaultParent)
            {
                root = AppInstall.KnownPackage();
                installed = root != null;
            }
        }

        var paths = root != null && PackagePaths.IsPackage(root) ? new PackagePaths(root) : null;
        LauncherUpdate.CleanUp();
        // A newer launcher run from Downloads takes the place of the one in the package; profiles stay where they are.
        if (installed && paths != null && SetupState.Load(paths).Completed) LauncherUpdate.AdoptInto(paths);
        Window first = paths != null && !forceSetup && SetupState.Load(paths).Completed
            ? new MainWindow(paths)
            : new SetupWizard(paths, installParent);
        MainWindow = first;
        first.Show();
    }

    static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "LARP Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
