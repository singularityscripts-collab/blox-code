using Avalonia;
using Avalonia.Controls;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>For --self-test --ui: whatever moves ends in its place, also when it is cut short, and no timer goes on.</summary>
internal static class MotionTest
{
    public static async Task RunAsync()
    {
        bool animations = Store.Settings.Animations;
        var list = new StackPanel { Width = 200 };
        var chart = new Grid { Height = 100, Children = { new Border { Child = new Border { Height = 60 } } } };
        var window = new Window { Width = 300, Height = 400, SystemDecorations = SystemDecorations.None, ShowInTaskbar = false, ShowActivated = false,
            Content = new StackPanel { Children = { list, chart } } };
        try
        {
            Store.Settings.Animations = true;
            window.Show();
            await Until(() => list.IsLoaded);
            Fill(list, 1, 2, 3, 4);
            Expect(Motion.Running > 0, "nothing moved");
            await Task.Delay(60);
            Fill(list, 4, 1, 2, 3);   // Again, in the middle of it.
            Motion.Raise(chart);
            await Task.Delay(60);
            Fill(list, 3, 5);
            await Until(() => Motion.Running == 0);
            Still("after moving");

            Fill(list, 5, 3);
            Motion.Raise(new Grid { Children = { new Border { Child = new Border { Height = 60 } } } });   // Made, never shown.
            Store.Settings.Animations = false;   // Turned off halfway.
            await Until(() => Motion.Running == 0);
            Still("turned off");

            Fill(list, 3, 5, 6);
            Expect(Motion.Running == 0, "it moved with animations off");
            Still("off");
        }
        finally
        {
            Store.Settings.Animations = animations;
            window.Close();
        }

        void Still(string when)
        {
            Expect(Motion.Running == 0, $"a timer is left, {when}");
            foreach (var child in list.Children.Append(((Border)chart.Children[0]).Child!))
                Expect(child.RenderTransform is null && child.ZIndex == 0, $"something is out of its place, {when}");
            Expect(list.Children.OfType<Meter>().All(m => m.Shown == 0.5), $"a meter says something else, {when}");
        }
    }

    /// <summary>At most five seconds, for a slow PC.</summary>
    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++)
            await Task.Delay(50);
    }

    private static void Fill(Panel list, params int[] what)
    {
        using var _ = Motion.Rebuilding(list, c => c.Tag, new Vector(12, 0), travels: true);
        list.Children.Clear();
        list.Children.AddRange(what.Select(i => new Meter(0.5) { Tag = i, Height = 20 }));
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException("Motion: " + what);
    }
}
