using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class AboutPage : UserControl
{
    public AboutPage()
    {
        InitializeComponent();
        Localizer.Apply(this);
        VersionText.Text = L.F($"Version {App.Version}");
        VersionText.ToolTip = $".NET {Environment.Version}";
        // Bit beside the words, or over them when the window is narrow.
        Columns.SizeChanged += (_, e) =>
        {
            bool narrow = Columns.ActualWidth < 620;
            DockPanel.SetDock(BitButton, narrow ? Dock.Top : Dock.Left);
            BitButton.Margin = narrow ? new Thickness(0, 0, 0, 16) : new Thickness(0, 0, 28, 0);
            BitButton.HorizontalAlignment = HorizontalAlignment.Left;
        };
        SourceButton.Visibility = Updater.Homepage is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPoke(object sender, RoutedEventArgs e) => Mascot.Hop();

    private void Open(string target) => Shell.Open(target, Window.GetWindow(this));

    private void OnOpenBase(object sender, RoutedEventArgs e) => Open(Paths.Base);
    private void OnOpenLogs(object sender, RoutedEventArgs e) => Open(Paths.Logs);

    private async void OnSaveReport(object sender, RoutedEventArgs e)
    {
        ReportButton.IsEnabled = false;
        await Shell.SaveReportAsync(Window.GetWindow(this));
        ReportButton.IsEnabled = true;
    }

    private void OnWhatsNew(object sender, RoutedEventArgs e) => MessageDialog.ShowNotes(Window.GetWindow(this), Updater.Current);

    private void OnSource(object sender, RoutedEventArgs e)
    {
        if (Updater.Homepage is { } url)
            Open(url);
    }

    private void OnBloxstrap(object sender, RoutedEventArgs e) => Open("https://github.com/bloxstraplabs/bloxstrap");
}
