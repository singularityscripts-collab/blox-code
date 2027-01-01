using System.Diagnostics;

namespace BloxCode.Core;

/// <summary>
/// Programs that open together with Roblox (OBS, an FPS counter, a macro tool) and, if wanted, close
/// when the last Roblox window does, like Bloxstrap's custom integrations. A program that is already
/// open isn't started twice, and only the copies Blox Code started are ever closed: each is
/// remembered by process ID and start time, so a reused ID never closes someone else's program.
/// </summary>
public static class Integrations
{
    private const string LockName = "BloxCode-Integrations";

    /// <summary>Starts every configured program that isn't running yet. Never throws: one bad entry must not stop a launch.</summary>
    public static void StartAll()
    {
        if (Store.Settings.Integrations.Count == 0)
            return;
        // Roblox reopened right away: the watcher of the last game may be closing them now. Its turn first;
        // otherwise they would be taken for open here, and closed a moment later.
        using var turn = Store.CrossProcessLock(LockName, seconds: 30);
        Store.SaveState();   // Also brings what that watcher wrote.
        foreach (var app in Store.Settings.Integrations.ToList())
        {
            try
            {
                if (!File.Exists(app.Path))
                {
                    Logger.Warn("Integrations::Start", $"{app.Name}: {app.Path} no longer exists");
                    continue;
                }
                if (IsRunning(app.Path))
                {
                    Logger.Info("Integrations::Start", $"{app.Name} is already open");
                    continue;
                }
                var process = Process.Start(new ProcessStartInfo(app.Path, app.Arguments ?? "")
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(app.Path)!,
                });
                if (process is null)
                    continue;
                Logger.Info("Integrations::Start", $"Started {app.Name} (PID {process.Id})");
                if (app.CloseWithRoblox)
                {
                    Store.State.IntegrationProcesses.Add(new StartedIntegration { Pid = process.Id, StartedAt = process.StartTime.ToUniversalTime(), Path = app.Path });
                    Store.SaveState();
                }
                process.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn("Integrations::Start", $"{app.Name}: {ex.Message}");
            }
        }
    }

    /// <summary>Closes the programs Blox Code started (politely first), once Roblox is closed. Opened again meanwhile, it keeps the ones still open.</summary>
    public static void CloseAll()
    {
        if (Store.State.IntegrationProcesses.Count == 0)
            return;
        using var turn = Store.CrossProcessLock(LockName, seconds: 30);
        Store.SaveState();   // Another Blox Code may have opened or closed some.
        var started = Store.State.IntegrationProcesses.ToList();
        int done = 0;
        var closing = new List<(Process Process, string Name)>();
        foreach (var entry in started)
        {
            if (Optimizer.Pc.Processes(Optimizer.PlayerProcess).Count > 0)
            {
                Logger.Info("Integrations::Close", "Roblox is open again; leaving the rest for when it closes");
                break;
            }
            done++;
            Process? process = null;
            try
            {
                process = Process.GetProcessById(entry.Pid);
                var since = process.StartTime.ToUniversalTime();
                if (process.HasExited || Math.Abs((since - entry.StartedAt).TotalSeconds) > 2)
                {
                    process.Dispose();
                    continue;   // gone, or the ID now belongs to another program
                }
                // Opened just now, its window may not be there to be asked yet.
                while (DateTime.UtcNow - since < StartingUp && !IsOnScreen(process) && !process.HasExited)
                    Thread.Sleep(100);
                string name = $"{Path.GetFileName(entry.Path)} (PID {entry.Pid})";
                Logger.Info("Integrations::Close", $"Asking {name} to close");
                // One near the clock has its window hidden, and answers all the same.
                Windows.AskToClose(new ProcessEntry(entry.Pid, process.ProcessName, since), hidden: !IsOnScreen(process));
                closing.Add((process, name));
            }
            catch (ArgumentException)
            {
                // Already closed.
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                process?.Dispose();
                Logger.Warn("Integrations::Close", $"PID {entry.Pid}: {ex.Message}");
            }
        }
        var asked = Stopwatch.StartNew();
        foreach (var (process, name) in closing)
            using (process)
                Finish(process, name, TimeToSave - asked.Elapsed);
        Store.State.IntegrationProcesses = started.Skip(done).ToList();
        Store.SaveState();
    }

    /// <summary>
    /// What is still open then is only ended when it has nothing on the screen (it hid near the clock, or never had a window).
    /// A window still there is asking something or saving, and ending it would lose a recording or a file.
    /// </summary>
    private static void Finish(Process process, string name, TimeSpan patience)
    {
        try
        {
            if (process.WaitForExit(patience > TimeSpan.Zero ? patience : TimeSpan.Zero))
                return;
            if (IsOnScreen(process))
            {
                Logger.Info("Integrations::Close", $"{name} is still busy, or asking something; leaving it to the person");
                return;
            }
            process.Kill();
            process.WaitForExit(2000);   // Still ending, it would pass for open to a launch waiting its turn.
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Logger.Warn("Integrations::Close", $"{name}: {ex.Message}");
        }
    }

    private static readonly TimeSpan TimeToSave = TimeSpan.FromSeconds(10), StartingUp = TimeSpan.FromSeconds(4);

    /// <summary>The real ones: these programs were started for real too, whatever the optimizer is looking at.</summary>
    private static readonly WindowsOptimizerSystem Windows = new();

    /// <summary>It has a window to be seen. Yes too when Windows doesn't say: then nothing is ended.</summary>
    private static bool IsOnScreen(Process process) => Windows.WindowOwners()?.Contains(process.Id) != false;

    public static bool WantsWatcher => Store.Settings.Integrations.Any(i => i.CloseWithRoblox);

    private static bool IsRunning(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    return true;   // can't look inside (elevated): same name is close enough to not start a second one
                }
            }
        }
        return false;
    }
}
