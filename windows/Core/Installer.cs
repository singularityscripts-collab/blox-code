using System.Diagnostics;
using Microsoft.Win32;

namespace BloxCode.Core;

/// <summary>
/// Installs Blox Code per-user (no admin): copies itself to %LocalAppData%\BloxCode, registers the
/// roblox / roblox-player protocols, an Apps &amp; Features entry and shortcuts. Same registry layout
/// that Bloxstrap.Installer was observed to use.
/// </summary>
public static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BloxCode";
    private static readonly string[] Protocols = { "roblox", "roblox-player" };

    public static string DesktopShortcut => Path.Combine(Paths.Desktop, "Blox Code.lnk");
    public static string StartMenuShortcut => Path.Combine(Paths.StartMenu, "Blox Code.lnk");
    public static string PlayShortcut => Path.Combine(Paths.StartMenu, "Play Roblox (Blox Code).lnk");

    public static bool IsInstalled
    {
        get
        {
            // In a test folder: the registry entries belong to the real installation, not to this copy.
            if (Paths.IsXdg)
                return false;
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key is not null && File.Exists(Paths.Application);
        }
    }

    /// <summary>The command currently registered for roblox-player:, if any.</summary>
    public static string? CurrentProtocolHandler() => ProtocolHandler("roblox-player");

    private static string? ProtocolHandler(string protocol) => ProtocolHandler(protocol, Registry.CurrentUser);

    private static string? ProtocolHandler(string protocol, RegistryKey user)
    {
        using var key = user.OpenSubKey($@"Software\Classes\{protocol}\shell\open\command");
        return key?.GetValue("") as string;
    }

    private static bool IsOurs(string? handler) =>
        handler?.Contains(Paths.Application, StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsDefaultLauncher => IsOurs(CurrentProtocolHandler());

    /// <summary>
    /// Roblox's own player and updater register roblox: and roblox-player: for themselves whenever
    /// they install, update or start, which silently undoes Blox Code's links. Like Bloxstrap, an
    /// installed Blox Code takes them back: on every run, and while it watches Roblox (see
    /// <see cref="ActivityWatcher"/>). Each link is checked on its own, as Roblox may take only one.
    /// Another launcher (Bloxstrap, Fishstrap…) is left alone and the Home banner asks instead.
    /// Returns true when a link was taken back.
    /// </summary>
    public static bool ReclaimLinksFromRoblox()
    {
        const string ident = "Installer::ReclaimLinksFromRoblox";
        try
        {
            if (!IsInstalled)
                return false;
            var handlers = Protocols.ToDictionary(p => p, ProtocolHandler);
            if (handlers.Values.All(IsOurs))
                return false;
            // Some other launcher has the links: that's the user's choice, not Roblox's doing.
            if (handlers.Values.Any(h => h is not null && !IsOurs(h) && !IsRobloxsOwn(h)))
                return false;

            var taken = handlers.Where(h => !IsOurs(h.Value)).ToList();
            foreach (var (protocol, _) in taken)
                RegisterProtocol(protocol);
            Logger.Info(ident, "Registered Blox Code again for " +
                string.Join(", ", taken.Select(h => $"{h.Key}: (was {h.Value ?? "nothing"})")));
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Warn(ident, ex.Message);
            return false;
        }
    }

    /// <summary>A command that starts Roblox's own player or launcher rather than another bootstrapper.</summary>
    public static bool IsRobloxsOwn(string command) =>
        command.Contains("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase)
        || command.Contains("RobloxPlayerLauncher.exe", StringComparison.OrdinalIgnoreCase)
        || command.Contains(@"\Roblox\Versions\", StringComparison.OrdinalIgnoreCase);

    public static void Install(bool desktopShortcut)
    {
        const string ident = "Installer::Install";
        Paths.EnsureCreated();

        if (!Paths.IsRunningInstalled)
            Paths.InstallExecutable(Paths.Process, Paths.Application);

        RegisterProtocols();

        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            string version = typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            key.SetValue("DisplayName", "Blox Code");
            key.SetValue("DisplayIcon", IconLocation);
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", "Blox Code");
            key.SetValue("InstallLocation", Paths.Base);
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("UninstallString", $"\"{Paths.Application}\" -uninstall");
            key.SetValue("QuietUninstallString", $"\"{Paths.Application}\" -uninstall -quiet");
            key.SetValue("ModifyPath", $"\"{Paths.Application}\" -settings");
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        // A shortcut failing (locked file, odd shell setup) shouldn't leave a half-done install.
        TryShortcut(StartMenuShortcut, "", L.T("Blox Code settings"));
        TryShortcut(PlayShortcut, "-player", L.T("Play Roblox with Blox Code"));
        if (desktopShortcut)
            TryShortcut(DesktopShortcut, "", "Blox Code");
        RefreshIcons();

        File.WriteAllText(Path.Combine(Paths.Modifications, "README.txt"),
            L.T("Files placed here are copied over the Roblox installation every launch.") + "\r\n" +
            L.T("Mirror Roblox's folder layout, e.g. content\\sounds\\ouch.ogg.") + "\r\n" +
            L.T("Delete a file to restore the original.") + "\r\n");

        Logger.Info(ident, "Installation finished");
    }

    /// <summary>The icon picked in Appearance (copied next to Blox Code), when there is one.</summary>
    public static string? CustomIcon => Store.Settings.CustomIcon is { } icon && File.Exists(icon) ? icon : null;

    private static string IconLocation => CustomIcon is { } icon ? $"{icon},0" : $"{Paths.Application},0";

    /// <summary>Uses <paramref name="source"/> (an .ico) for the shortcuts and the Apps entry; null goes back to Bit.</summary>
    public static void SetCustomIcon(string? source)
    {
        string target = Path.Combine(Paths.Base, "CustomIcon.ico");
        if (source is null)
        {
            Store.Settings.CustomIcon = null;
            try { SafeFile.Delete(target); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        else
        {
            if (!string.Equals(Path.GetFullPath(source), target, StringComparison.OrdinalIgnoreCase))
                SafeFile.Copy(source, target);
            Store.Settings.CustomIcon = target;
        }
        Store.SaveSettings();
        if (!IsInstalled)
            return;

        // Re-create the shortcuts that exist with the new icon, and point Apps & Features at it.
        if (File.Exists(StartMenuShortcut)) TryShortcut(StartMenuShortcut, "", L.T("Blox Code settings"));
        if (File.Exists(PlayShortcut)) TryShortcut(PlayShortcut, "-player", L.T("Play Roblox with Blox Code"));
        if (File.Exists(DesktopShortcut)) TryShortcut(DesktopShortcut, "", "Blox Code");
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true);
            key?.SetValue("DisplayIcon", IconLocation);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.Warn("Installer::SetCustomIcon", ex.Message);
        }
        RefreshIcons();
    }

    private static void TryShortcut(string lnkPath, string arguments, string description)
    {
        try
        {
            ShellLink.Create(lnkPath, Paths.Application, arguments, description, CustomIcon);
        }
        catch (Exception ex)
        {
            Logger.Warn("Installer::TryShortcut", $"Couldn't create {lnkPath}: {ex.Message}");
        }
    }

    /// <summary>
    /// After a self-update: keep Apps &amp; Features showing the right version, and make the
    /// shortcuts show the new exe's icon (Explorer keeps the old one cached per path otherwise).
    /// </summary>
    public static void RefreshAfterUpgrade()
    {
        if (Paths.IsXdg)
            return;
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true))
            key?.SetValue("DisplayVersion", Updater.Current.ToString());
        RefreshIcons();
    }

    /// <summary>
    /// Rewrites the shortcuts that exist (a deleted desktop icon stays deleted) and tells the shell
    /// the exe, the shortcuts and the icon associations changed, so it extracts the icon again.
    /// </summary>
    public static void RefreshIcons()
    {
        var shortcuts = new (string Path, string Arguments, string Description)[]
        {
            (StartMenuShortcut, "", L.T("Blox Code settings")),
            (PlayShortcut, "-player", L.T("Play Roblox with Blox Code")),
            (DesktopShortcut, "", "Blox Code"),
        };
        foreach (var (lnk, arguments, description) in shortcuts)
            if (File.Exists(lnk))
                TryShortcut(lnk, arguments, description);

        try
        {
            ShellLink.NotifyChanged(Paths.Application);
            foreach (var (lnk, _, _) in shortcuts)
                if (File.Exists(lnk))
                    ShellLink.NotifyChanged(lnk);
            ShellLink.NotifyAssociationsChanged();
        }
        catch (Exception ex)
        {
            Logger.Warn("Installer::RefreshIcons", ex.Message);
        }
    }

    public static void RegisterProtocols()
    {
        foreach (string protocol in Protocols)
            RegisterProtocol(protocol);
    }

    private static void RegisterProtocol(string protocol)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{protocol}");
        key.SetValue("", $"URL: {protocol} Protocol");
        key.SetValue("URL Protocol", "");

        using (var icon = key.CreateSubKey("DefaultIcon"))
            icon.SetValue("", $"{Paths.Application},0");
        using (var command = key.CreateSubKey(@"shell\open\command"))
            command.SetValue("", $"\"{Paths.Application}\" -player \"%1\"");
    }

    /// <summary>
    /// Drops the links that still point at us; another launcher may have taken over. Each on its own, as
    /// Roblox may take only one: the other, left behind, would point at a program that isn't there.
    /// </summary>
    private static void RemoveProtocols(RegistryKey user)
    {
        foreach (string protocol in Protocols)
            if (IsOurs(ProtocolHandler(protocol, user)))
                user.DeleteSubKeyTree($@"Software\Classes\{protocol}", throwOnMissingSubKey: false);
    }

    /// <summary>What uninstalling takes with it: the whole BloxCode folder, so the mods and settings too.</summary>
    public static string UninstallWarning =>
        L.F($"This removes Blox Code, its shortcuts and the Roblox files it downloaded, along with your settings, Fast Flags, mods (the files in {Paths.Modifications}), play time, game notes and timers. To keep them, make a backup in Settings first.");

    public static string RobloxOpenWarning =>
        L.T("Its files can't be removed while it's running. Uninstalling closes it now; anything not saved in Roblox Studio is lost.");

    /// <summary>What runs from Blox Code's folder besides this process: Roblox, and Blox Code watching a game.</summary>
    private static List<Process> StillRunning()
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Paths.Base)) + Path.DirectorySeparatorChar;
        var running = new List<Process>();
        foreach (var process in Process.GetProcesses())
        {
            if (process.Id != Environment.ProcessId && WindowsOptimizerSystem.PathOf(process.Id) is { } file && file.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                running.Add(process);
            else
                process.Dispose();
        }
        return running;
    }

    private static bool IsBloxCode(Process process) => process.ProcessName.StartsWith("BloxCode", StringComparison.OrdinalIgnoreCase);

    /// <summary>Roblox or Studio is open from the folder that uninstalling removes.</summary>
    public static bool IsRobloxOpen()
    {
        var running = StillRunning();
        bool open = running.Any(p => !IsBloxCode(p));
        running.ForEach(p => p.Dispose());
        return open;
    }

    /// <summary>Closes what would keep files of the folder in use. Blox Code first: the one watching a game would note its end, and make the folder again.</summary>
    public static void CloseRunning()
    {
        foreach (var process in StillRunning().OrderByDescending(IsBloxCode))
            using (process)
                try
                {
                    Logger.Info("Installer::CloseRunning", $"Closing {process.ProcessName} ({process.Id})");
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Logger.Warn("Installer::CloseRunning", ex.Message); }
    }

    /// <summary>
    /// Removes the folder once this process is gone. `timeout` refuses to run without a console, so ping
    /// is the delay. What is still in use (an antivirus looking at it, Roblox's web view closing) gets
    /// more tries, for about a minute and a half.
    /// </summary>
    public static string RemovalCommand(string folder) =>
        $"/d /c ping -n 4 127.0.0.1 >nul & for /L %i in (1,1,30) do @if exist \"{folder}\" (rmdir /S /Q \"{folder}\" 2>nul & if exist \"{folder}\" ping -n 4 127.0.0.1 >nul)";

    public static void Uninstall()
    {
        const string ident = "Installer::Uninstall";

        CloseRunning();
        // While the notes on what to put back still exist.
        try { Optimizer.RestoreSystem(); } catch (Exception ex) { Logger.Warn(ident, ex.Message); }

        // In a test folder: these belong to the real installation, not to this copy.
        if (!Paths.IsXdg)
        {
            RemoveProtocols(Registry.CurrentUser);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);

            foreach (string lnk in new[] { DesktopShortcut, StartMenuShortcut, PlayShortcut })
            {
                try { File.Delete(lnk); } catch { }
            }
            try { GameShortcuts.RemoveAll(); } catch (Exception ex) { Logger.Warn(ident, ex.Message); }
        }

        // Junctions first, so nothing can walk through them into the version folders.
        try { MultiInstance.RemoveIdleJunctions(); } catch (Exception ex) { Logger.Warn(ident, ex.Message); }
        // Updates and previews it downloaded, in the temporary folder.
        try { if (Directory.Exists(Paths.Cache)) SafeFile.DeleteFolder(Paths.Cache); } catch (Exception ex) { Logger.Warn(ident, ex.Message); }
        Logger.Info(ident, "Removing install folder after exit");
        Store.Uninstalled = true;   // Nothing is saved on the way out: that would make the folder again.

        // The running exe can't delete itself, so cmd does it after we exit.
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), RemovalCommand(Paths.Base))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,   // Not its own folder, which couldn't be removed then.
        });
    }
}
