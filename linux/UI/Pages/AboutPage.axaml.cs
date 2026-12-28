using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Interactivity;
using BloxCode.Core;
using BloxCode.Linux.Platform;

namespace BloxCode.Linux.UI.Pages;

public partial class AboutPage : UserControl
{
    public AboutPage()
    {
        InitializeComponent();
        Localizer.Apply(this);
        VersionText.Text = L.F($"Version {Updater.Current}, on {Distro.Current.Name}");
        // Bit beside the words, or over them when the window is narrow.
        Columns.SizeChanged += (_, _) =>
        {
            bool narrow = Columns.Bounds.Width < 620;
            DockPanel.SetDock(BitButton, narrow ? Dock.Top : Dock.Left);
            BitButton.Margin = narrow ? new Thickness(0, 0, 0, 16) : new Thickness(0, 0, 28, 0);
            BitButton.HorizontalAlignment = HorizontalAlignment.Left;
        };
        RepoButton.IsVisible = Updater.Homepage is not null;
    }

    private void OnPoke(object? sender, RoutedEventArgs e) => Mascot.Hop();

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    private void OnRepo(object? sender, RoutedEventArgs e)
    {
        if (Updater.Homepage is { } url)
            Shell.Open(url, Owner);
    }

    // The notes are compiled in from CHANGELOG.md, so this works with no website at all.
    private async void OnChangelog(object? sender, RoutedEventArgs e)
    {
        var notes = ReleaseNotes.For(Updater.Current);
        await MessageDialog.ShowAsync(Owner, L.F($"What's new in v{Updater.Current}") + (notes is { Title.Length: > 0 } n ? $": {n.Title}" : ""),
            notes?.Body ?? L.T("This build has no notes."));
    }

    private void OnSober(object? sender, RoutedEventArgs e) => Shell.Open("https://sober.vinegarhq.org/", Owner);
}
