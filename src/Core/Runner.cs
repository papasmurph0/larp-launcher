// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpLauncher;

/// <summary>Builds larp's command line and environment from a profile, the way bin\launch.ps1 does.</summary>
public static class LaunchPlan
{
    public static List<string> Args(Profile p, string titleExe)
    {
        var a = new List<string> { "run", titleExe, "--execute" };
        if (p.Console == "series-s") a.AddRange(["--console", "series-s"]);
        if (!string.IsNullOrWhiteSpace(p.StreamBudget)) a.AddRange(["--stream-budget", p.StreamBudget.Trim()]);
        if (!string.IsNullOrWhiteSpace(p.CardBudget)) a.AddRange(["--card-budget", p.CardBudget.Trim()]);
        a.Add("--");
        if (p.SkipIntro) a.Add("-skipToIIS");
        return a;
    }

    static readonly Regex ExtraLine = new(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$");

    /// <summary>KEY=VALUE lines; blank lines and lines starting with # or ; are skipped.</summary>
    public static List<(string Key, string Value, int Line, bool Ok)> ParseExtra(string text)
    {
        var list = new List<(string, string, int, bool)>();
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#') || t.StartsWith(';')) continue;
            var m = ExtraLine.Match(t);
            list.Add(m.Success ? (m.Groups[1].Value, m.Groups[2].Value.Trim(), i + 1, true) : ("", t, i + 1, false));
        }
        return list;
    }

    public static List<(string Key, string Value)> Env(PackagePaths paths, Profile p)
    {
        var env = new List<(string, string)>
        {
            ("LARP_CACHE_DIR", paths.Cache),
            ("LARP_DATA_DIR", paths.Data),
            ("LARP_FRAME_RATE", p.FrameRate),
            ("LARP_DLSS_PATH", Path.Combine(paths.Bin, "dlss")),
            ("LARP_FSR_PATH", Path.Combine(paths.Bin, "fsr")),
        };
        foreach (var kv in p.Env.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            if (!string.IsNullOrWhiteSpace(kv.Value)) env.Add((kv.Key.ToUpperInvariant(), kv.Value.Trim()));
        foreach (var (k, v, _, ok) in ParseExtra(p.ExtraEnv))
            if (ok) env.Add((k, v));

        // A later entry wins, as it would in a script that sets the same variable twice.
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var (k, v) in env)
        {
            if (!merged.ContainsKey(k)) order.Add(k);
            merged[k] = v;
        }
        return order.Select(k => (k, merged[k])).ToList();
    }

    public static string Preview(PackagePaths paths, Profile p, string titleExe)
    {
        static string Q(string s) => s.Contains(' ') || s.Length == 0 ? $"\"{s}\"" : s;
        var sb = new StringBuilder();
        foreach (var (k, v) in Env(paths, p)) sb.AppendLine($"set {k}={v}");
        sb.AppendLine();
        sb.Append(Q(paths.LarpExe)).Append(' ').AppendLine(string.Join(" ", Args(p, titleExe).Select(Q)));
        return sb.ToString();
    }

    static string Quote(string a) =>
        a.Length > 0 && !a.Any(c => char.IsWhiteSpace(c) || c == '"') ? a : "\"" + a.Replace("\"", "\\\"") + "\"";

    /// <summary>
    /// larp under a hidden cmd.exe whose redirection writes logs\play.log, as launch.ps1 does: larp's output
    /// goes to a file, not through the launcher, so closing the launcher never touches the running game.
    /// </summary>
    public static ProcessStartInfo StartInfo(PackagePaths paths, Profile p, string titleExe)
    {
        var line = "\"" + paths.LarpExe + "\" " + string.Join(" ", Args(p, titleExe).Select(Quote))
                   + " > \"" + paths.PlayLog + "\" 2>&1";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            // /s: cmd takes everything between the outer quotes literally.
            Arguments = "/d /s /c \"" + line + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = paths.Root,
        };
        // Only these switches: none taken over from the environment the launcher was started in.
        foreach (var k in psi.Environment.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToList())
            psi.Environment.Remove(k);
        foreach (var (k, v) in Env(paths, p)) psi.Environment[k] = v;
        return psi;
    }
}

/// <summary>Runs larp and reports when it ends.</summary>
public sealed class GameRunner
{
    Process? proc;

    public event Action<int>? Exited;
    public bool IsRunning { get { try { return proc is { HasExited: false }; } catch { return false; } } }
    public DateTime StartedAt { get; private set; }

    public void Start(ProcessStartInfo psi)
    {
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.Exited += (_, _) =>
        {
            int code = -1;
            try { code = p.ExitCode; } catch { }
            Exited?.Invoke(code);
        };
        p.Start();
        StartedAt = DateTime.Now;
        proc = p;
    }

    public void Kill()
    {
        try { proc?.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>larp runs the launcher started for its own checks (nv-profile, zip-logs, config): not the game.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> ToolPids = new();

    /// <summary>larp.exe processes from this package still running (a title can relaunch larp).</summary>
    public static List<Process> LarpProcesses(PackagePaths paths)
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName("larp"))
        {
            if (ToolPids.ContainsKey(p.Id)) { p.Dispose(); continue; }
            try
            {
                var file = p.MainModule?.FileName;
                if (file == null || file.Equals(paths.LarpExe, StringComparison.OrdinalIgnoreCase)) list.Add(p);
                else p.Dispose();
            }
            catch { list.Add(p); }
        }
        return list;
    }

    /// <summary>Runs a larp tool command (zip-logs, nv-profile, config) and returns what it printed.</summary>
    public static async Task<(int Code, string Output)> Capture(PackagePaths paths, IEnumerable<string> args,
        IEnumerable<(string, string)>? env = null)
    {
        var psi = new ProcessStartInfo(paths.LarpExe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = paths.Root,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env != null) foreach (var (k, v) in env) psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        ToolPids[p.Id] = 0;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        ToolPids.TryRemove(p.Id, out _);
        var text = (await o).TrimEnd() + Environment.NewLine + (await e).TrimEnd();
        return (p.ExitCode, StripAnsi(text).Trim());
    }

    public static string StripAnsi(string s) => Regex.Replace(s, @"\x1B\[[0-9;?]*[A-Za-z]", "");
}
