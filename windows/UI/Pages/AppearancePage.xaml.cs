using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class AppearancePage : UserControl
{
    private readonly MainWindow _window;
    private readonly bool _ready;

    public AppearancePage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);

        StyleManual.Content = new StylePreview(AppStyle.Manual);
        StyleFase.Content = new StylePreview(AppStyle.Fase);
        StyleVirada.Content = new StylePreview(AppStyle.Virada);
        (Store.Settings.Style switch
        {
            AppStyle.Fase => StyleFase,
            AppStyle.Virada => StyleVirada,
            _ => StyleManual,
        }).IsChecked = true;
        if (ThemeManager.IsNewYear)
            ThemeRow.Description = L.T("Dark is midnight, light is the first sunrise of the year. System follows Windows' app mode.");
        (Store.Settings.Theme switch
        {
            AppTheme.Light => ThemeLight,
            AppTheme.Dark => ThemeDark,
            _ => ThemeSystem,
        }).IsChecked = true;
        (Store.Settings.FrameBackdrop switch
        {
            WindowBackdrop.Mica => BackdropMica,
            WindowBackdrop.Acrylic => BackdropAcrylic,
            _ => BackdropOff,
        }).IsChecked = true;
        BackdropChoice.IsEnabled = ThemeManager.Style == AppStyle.Manual;
        (Store.Settings.Language switch
        {
            AppLanguage.English => LanguageEnglish,
            AppLanguage.Portuguese => LanguagePortuguese,
            _ => LanguageSystem,
        }).IsChecked = true;
        RefreshBackdropText();
        Animate.IsChecked = Store.Settings.AnimateMascot;
        Animations.IsChecked = Store.Settings.Animations;
        BuildAccentSwatches();
        BuildLaunchThemes();
        RefreshIcon();
        _ready = true;
    }

    private void BuildLaunchThemes()
    {
        foreach (var theme in Enum.GetValues<LaunchTheme>())
        {
            var segment = new RadioButton { Content = L.T(theme.ToString()), GroupName = "launchTheme" + GetHashCode(), IsChecked = Store.Settings.LaunchTheme == theme };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) =>
            {
                Store.Settings.LaunchTheme = theme;
                Store.SaveSettings();
                RefreshLaunchThemeText();
            };
            LaunchThemeSegments.Children.Add(segment);
        }
        RefreshLaunchThemeText();
    }

    private void RefreshLaunchThemeText() => LaunchSection.Description = Store.Settings.LaunchTheme switch
    {
        LaunchTheme.Minimal => L.T("Just what is happening and a thin bar."),
        LaunchTheme.Terminal => L.T("A progress bar drawn in text, like a terminal."),
        _ => L.T("Bit keeps you company while Roblox downloads and opens."),
    } + L.T(" The preview fakes a download and launches nothing.");

    private void BuildAccentSwatches()
    {
        AccentSwatches.Children.Clear();
        foreach (var accent in Enum.GetValues<AccentColor>())
        {
            string name = accent == AccentColor.Mint ? L.T("The style's own colour") : L.T(accent.ToString());
            if (ThemeManager.IsNewYear)
                name = NewYear.Brings(accent, NewYear.Year(NewYear.Now()));
            var ring = new StyleBox
            {
                Width = 32, Height = 32, Background = Brushes.Transparent, BorderThickness = 2, Padding = new Thickness(5),
                Child = new StyleBox { Background = ThemeManager.Swatch(accent) },
            };
            if (accent == Store.Settings.Accent)
                ring.SetResourceReference(StyleBox.BorderBrushProperty, "Brush.Text");
            var button = new Button { Content = ring, ToolTip = name, Cursor = System.Windows.Input.Cursors.Hand };
            button.SetResourceReference(FocusVisualStyleProperty, "Focus.Ring");
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                Store.Settings.Accent = accent;
                ThemeManager.ApplyAccent(accent);
                Store.SaveSettings();
                BuildAccentSwatches();
                // The one clicked was made again: with the keyboard, the way goes on from here.
                AccentSwatches.Children[Array.IndexOf(Enum.GetValues<AccentColor>(), accent)].Focus();
            };
            AccentSwatches.Children.Add(button);
        }
    }

    private void RefreshIcon()
    {
        string? custom = Installer.CustomIcon;
        IconSection.Description = custom is null
            ? L.T("Bit, on the Start menu, desktop and Apps & Features.")
            : Installer.IsInstalled ? L.T("Your icon, on the Start menu, desktop and Apps & Features.") : L.T("Your icon, used once Blox Code is installed.");
        ResetIconButton.Visibility = custom is null ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.UriSource = custom is null ? new Uri("pack://application:,,,/BloxCode;component/Resources/BloxCode.ico") : new Uri(custom);
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
            image.EndInit();
            IconPreview.Source = image;
        }
        catch (Exception ex)
        {
            Logger.Warn("AppearancePage::RefreshIcon", ex.Message);
            IconPreview.Source = null;
        }
    }

    private void OnChooseIcon(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Icons (*.ico)|*.ico") };
        if (dialog.ShowDialog(_window) != true)
            return;
        try
        {
            Installer.SetCustomIcon(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageDialog.Show(_window, L.T("Couldn't use that icon"), SafeFile.Explain(ex));
        }
        RefreshIcon();
    }

    private void OnResetIcon(object sender, RoutedEventArgs e)
    {
        Installer.SetCustomIcon(null);
        RefreshIcon();
    }

    private void OnAnimationsChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.Animations = Animations.IsChecked == true;
        Store.SaveSettings();
    }

    private void OnStyleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.Style = StyleVirada.IsChecked == true ? AppStyle.Virada : StyleFase.IsChecked == true ? AppStyle.Fase : AppStyle.Manual;
        Store.SaveSettings();
        // After this click is done with: the window it belongs to is replaced.
        Dispatcher.BeginInvoke(() =>
        {
            if (ThemeManager.Apply(Store.Settings.Theme))
                _window.Reopen("Appearance");
        });
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.Theme = ThemeLight.IsChecked == true ? AppTheme.Light
            : ThemeDark.IsChecked == true ? AppTheme.Dark
            : AppTheme.System;
        ThemeManager.Apply(Store.Settings.Theme);
        BuildAccentSwatches();   // Each colour has a shade for light and another for dark.
        Store.SaveSettings();
    }

    private void OnLanguageChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.Language = LanguageEnglish.IsChecked == true ? AppLanguage.English
            : LanguagePortuguese.IsChecked == true ? AppLanguage.Portuguese
            : AppLanguage.System;
        Store.SaveSettings();
        L.Use(Store.Settings.Language);
        // After this click is done with: the window it belongs to is replaced.
        Dispatcher.BeginInvoke(() => _window.Reopen("Appearance"));
    }

    private void OnBackdropChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.FrameBackdrop = BackdropOff.IsChecked == true ? WindowBackdrop.Off
            : BackdropMica.IsChecked == true ? WindowBackdrop.Mica
            : WindowBackdrop.Acrylic;
        foreach (Window window in Application.Current.Windows)
            ThemeManager.ApplyChrome(window);
        RefreshBackdropText();
        Store.SaveSettings();
    }

    private void RefreshBackdropText() =>
        BackdropRow.Description = ThemeManager.IsLevel
            ? L.T("Only in the assembly manual style: the others are always solid.")
            : !ThemeManager.BackdropSupported
            ? Environment.OSVersion.Version.Build >= 22621
                ? L.T("It is off. To use it, turn on Transparency effects in Windows' colour settings.")
                : L.T("Needs Windows 11 (22H2 or later).")
            : Store.Settings.FrameBackdrop switch
            {
                WindowBackdrop.Mica => L.T("Your wallpaper's colours show through around the page."),
                WindowBackdrop.Acrylic => L.T("What's behind the window shows through around the page, blurred."),
                _ => L.T("It is off. Turned on, what is behind the window shows through around the page."),
            };

    private void OnAnimateChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        Store.Settings.AnimateMascot = Animate.IsChecked == true;
        _window.RefreshMascots();
        Store.SaveSettings();
    }

    private void OnPreview(object sender, RoutedEventArgs e) => BootstrapperWindow.Preview(_window).ShowDialog();
}
