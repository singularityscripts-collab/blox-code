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
        VersionText.Text = L.F($"Version {App.Version}, .NET {Environment.Version}");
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

    private void OnSource(object sender, RoutedEventArgs e)
    {
        if (Updater.Homepage is { } url)
            Open(url);
    }

    private void OnBloxstrap(object sender, RoutedEventArgs e) => Open("https://github.com/bloxstraplabs/bloxstrap");
}
