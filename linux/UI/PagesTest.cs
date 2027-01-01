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
        window.Navigate("Home");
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

    private static async Task Until(Func<bool> done, string otherwise)
    {
        for (int i = 0; i < 100; i++, await Task.Delay(30))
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
