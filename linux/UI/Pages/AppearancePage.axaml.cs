using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BloxCode.Core;
using BloxCode.Linux.Platform;

namespace BloxCode.Linux.UI.Pages;

public partial class AppearancePage : UserControl
{
    private readonly MainWindow _window;
    private bool _syncing = true;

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
            ThemeRow.Description = L.T("Dark is midnight, light is the first sunrise of the year. System follows your desktop's light or dark setting.");
        ThemeSystem.IsChecked = Store.Settings.Theme == AppTheme.System;
        ThemeLight.IsChecked = Store.Settings.Theme == AppTheme.Light;
        ThemeDark.IsChecked = Store.Settings.Theme == AppTheme.Dark;
        AnimateMascot.IsChecked = Store.Settings.AnimateMascot;
        Animations.IsChecked = Store.Settings.Animations;
        (Store.Settings.Language switch
        {
            AppLanguage.English => LanguageEnglish,
            AppLanguage.Portuguese => LanguagePortuguese,
            _ => LanguageSystem,
        }).IsChecked = true;
        BuildAccentSwatches();
        ActualThemeVariantChanged += (_, _) => BuildAccentSwatches();   // Each colour has a shade for light and another for dark.
        _syncing = false;
    }

    private void OnStyleChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { IsChecked: true } picked)
            return;
        Store.Settings.Style = picked == StyleVirada ? AppStyle.Virada : picked == StyleFase ? AppStyle.Fase : AppStyle.Manual;
        Store.SaveSettings();
        // After this click is over: the page it was on goes away.
        Dispatcher.UIThread.Post(() =>
        {
            if (ThemeManager.Apply(Store.Settings.Theme))
                _window.Reopen("Appearance");
        });
    }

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
                Res.BindBrush(ring, StyleBox.BorderBrushProperty, "Brush.Text");
            var button = new Button { Content = ring, Theme = Res.Theme("Button.Bare") };
            ToolTip.SetTip(button, name);
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                Store.Settings.Accent = accent;
                ThemeManager.ApplyAccent(accent);
                Store.SaveSettings();
                BuildAccentSwatches();
                // The keyboard stays where it was.
                AccentSwatches.Children[Array.IndexOf(Enum.GetValues<AccentColor>(), accent)].Focus();
            };
            AccentSwatches.Children.Add(button);
        }
    }

    private void OnAnimationsChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;
        Store.Settings.Animations = Animations.IsChecked == true;
        Store.SaveSettings();
    }

    private void OnThemeChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { IsChecked: true } picked)
            return;
        Store.Settings.Theme = picked == ThemeLight ? AppTheme.Light : picked == ThemeDark ? AppTheme.Dark : AppTheme.System;
        ThemeManager.Apply(Store.Settings.Theme);
        Store.SaveSettings();
    }

    private void OnLanguageChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { IsChecked: true } picked)
            return;
        Store.Settings.Language = picked == LanguageEnglish ? AppLanguage.English : picked == LanguagePortuguese ? AppLanguage.Portuguese : AppLanguage.System;
        Store.SaveSettings();
        SystemLanguage.Use(Store.Settings.Language);
        // After this click is over: the page it was on goes away.
        Dispatcher.UIThread.Post(() => _window.Reopen("Appearance"));
    }

    private void OnAnimateChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;
        Store.Settings.AnimateMascot = AnimateMascot.IsChecked == true;
        _window.RefreshMascots();
        Store.SaveSettings();
    }

    private async void OnPreview(object? sender, RoutedEventArgs e) => await LaunchWindow.Preview().ShowDialog(_window);
}
