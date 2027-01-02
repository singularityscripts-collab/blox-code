using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>For --self-test --ui: what a page does when it is used, where only a window can tell.</summary>
internal static class PagesTest
{
    public static async Task RunAsync(MainWindow window)
    {
        await ModIsAskedAbout(window);
        await DaysHaveNames(window);
        await LaunchGoesOnUnseen();
        await NoteOutlivesTheGame(window);
        window.Navigate("Home");
    }

    /// <summary>Cancel once Sober is starting stops nothing: the window goes, and what watches the game still has to come.</summary>
    private static async Task LaunchGoesOnUnseen()
    {
        string folder = Directory.CreateDirectory(Path.Combine(Paths.Cache, "self-test")).FullName;
        // Anything that goes on running for a while, like Sober does, and answers `flatpak info`.
        bool windows = OperatingSystem.IsWindows();
        string fake = Path.Combine(folder, windows ? "flatpak.cmd" : "flatpak.sh"), up = Path.Combine(folder, "up");
        File.WriteAllText(fake, windows
            ? $"@if \"%1\"==\"info\" (echo Version: 1.0& exit /b 0)\r\n@echo up> \"{up}\"\r\n@ping -n 3 127.0.0.1 > nul\r\n"
            : "[ \"$1\" = info ] && { echo Version: 1.0; exit 0; }\necho up > '" + up + "'\nsleep 2\n");
        string? real = Environment.GetEnvironmentVariable("BLOXCODE_FLATPAK");
        Environment.SetEnvironmentVariable("BLOXCODE_FLATPAK", windows ? fake : "sh|" + fake);
        var (remember, location) = (Store.Settings.RememberGames, Store.Settings.ShowServerLocation);
        (Store.Settings.RememberGames, Store.Settings.ShowServerLocation) = (false, false);   // Nothing to watch: this window is what is tested.
        try
        {
            var launch = LaunchWindow.ForLaunch(LaunchSettings.ForPlayer());
            bool closed = false;
            launch.Closed += (_, _) => closed = true;
            launch.Show();
            await Until(() => File.Exists(up), "the stand-in for Sober didn't start");
            launch.Close();
            Expect(!launch.IsVisible && !closed, $"closed while Sober starts: on screen {launch.IsVisible}, gone {closed}");
            await Until(() => closed, "the hidden window never went away", tries: 400);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BLOXCODE_FLATPAK", real);
            (Store.Settings.RememberGames, Store.Settings.ShowServerLocation) = (remember, location);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Roblox closing ends the program that watched it, but not a note somebody is reading.</summary>
    private static async Task NoteOutlivesTheGame(MainWindow window)
    {
        var note = NoteWindow.Show(new GameNote { PlaceId = 1, Game = "self-test" }, overGame: true);
        window.Hide();
        var waiting = App.ExitOnceUnused();
        await Task.Delay(1300);
        bool stayed = note.IsVisible;
        waiting?.Stop();
        window.Show();
        note.Close();
        Expect(waiting is not null && stayed, "the note went with the game");
    }

    /// <summary>Removing a mod deletes the person's file: never at one click.</summary>
    private static async Task ModIsAskedAbout(MainWindow window)
    {
        string file = Path.Combine(Directory.CreateDirectory(Paths.Modifications).FullName, "self-test.txt");
        File.WriteAllText(file, "x");
        try
        {
            window.Navigate("Mods");
            Button? bin = null;
            await Until(() => (bin = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Tag as string == "self-test.txt")) is not null, "the mod isn't listed");
            bin!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !File.Exists(file) || window.OwnedWindows.Count > 0, "nothing was asked");
            Expect(File.Exists(file), "the mod was deleted without asking");
            window.OwnedWindows.Single().Close();
            await Task.Delay(50);
            Expect(File.Exists(file), "closing the question isn't a yes");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>The time of each day, for who has no mouse or doesn't see the chart.</summary>
    private static async Task DaysHaveNames(MainWindow window)
    {
        if (GameHistory.LoadAll().Count > 0)
            return;   // Somebody's own.
        bool remember = Store.Settings.RememberGames;
        Store.Settings.RememberGames = true;
        var joined = DateTime.UtcNow.AddHours(-1);
        var session = new GameSession(1, "self-test", "", ServerKind.Public, 1, joined);
        GameHistory.Joined(session, null);
        GameHistory.Left(session, joined.AddMinutes(30));
        try
        {
            window.Navigate("Stats");
            var days = new List<DayColumn>();
            await Until(() => (days = window.GetVisualDescendants().OfType<DayColumn>().ToList()).Count == 7, "no days in the chart");
            Expect(days.All(d => d.Focusable && AutomationProperties.GetName(d) is { Length: > 4 }), "a day without a name");
            days[6].Focus(Avalonia.Input.NavigationMethod.Tab);
            Expect(days[6].IsFocused && ToolTip.GetIsOpen(days[6]), "the keyboard doesn't show the day's time");
        }
        finally
        {
            GameHistory.Clear();
            Store.Settings.RememberGames = remember;
        }
    }

    private static async Task Until(Func<bool> done, string otherwise, int tries = 100)
    {
        for (int i = 0; i < tries; i++, await Task.Delay(30))
            if (done())
                return;
        throw new InvalidOperationException(otherwise);
    }

    private static void Expect(bool condition, string otherwise)
    {
        if (!condition)
            throw new InvalidOperationException(otherwise);
    }
}
