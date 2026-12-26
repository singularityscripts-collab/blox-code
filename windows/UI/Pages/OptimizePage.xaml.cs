using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>
/// The Optimize page: one click with a preview, what holds this PC back, and the options one by one.
/// The page only saves choices and undoes them; what lasts while a game runs is done by the process
/// watching Roblox (see PlaySession), which picks a changed option up within seconds.
/// </summary>
public partial class OptimizePage : UserControl
{
    private readonly MainWindow _window;
    private readonly List<(PlanItem Item, CheckBox Box)> _plan = new();
    private bool _syncing;

    public OptimizePage(MainWindow window)
    {
        _window = window;
        InitializeComponent();

        var pc = PcProfile.Current;
        PcName.Text = PcInspector.ProcessorName is { Length: > 0 } cpu ? cpu : "This PC";
        PcDetails.Text = $"{pc.Threads} threads · {Math.Round(pc.RamBytes / (double)(1L << 30))} GB of memory · {pc.Gpu?.Describe() ?? "graphics card not recognised"}";
        QuietText.Text = "Low priority, less memory and fewer checks while a game runs."
            + (pc.IsWeak ? " On this PC, Roblox updates also wait until you stop playing to download." : "");
        FastGpu.IsEnabled = pc.HasTwoGpus || Store.Settings.Optimizer.PreferFastGpu;
        GpuText.Text = pc.HasTwoGpus
            ? "The same per-app choice as Windows' Graphics settings, made for every Roblox version. Counts from the next launch."
            : "For PCs with two graphics cards. This one has a single card, so there's nothing to choose.";
        Sync();
        RefreshPower();
        RefreshPrograms();
        _ = CheckAsync();
    }

    private void Sync()
    {
        var options = Store.Settings.Optimizer;
        _syncing = true;
        Prioritize.IsChecked = options.PrioritizeRoblox;
        Quiet.IsChecked = options.QuietWhilePlaying;
        CloseHidden.IsChecked = options.CloseHiddenRoblox;
        Power.IsChecked = options.BestPowerPlan;
        FastGpu.IsChecked = options.PreferFastGpu;
        Calm.IsChecked = options.CalmBackgroundApps;
        _syncing = false;
        UndoButton.IsEnabled = Optimizer.HasSomethingToUndo;
    }

    // ---- Optimize for this PC --------------------------------------------------------------------

    private void OnOptimize(object sender, RoutedEventArgs e)
    {
        var items = OptimizePlan.For(PcProfile.Current);
        ResultText.Visibility = Visibility.Collapsed;
        if (items.Count == 0)
        {
            ShowResult("Everything Blox Code can set for this PC is already set.");
            return;
        }

        _plan.Clear();
        PlanItems.Children.Clear();
        foreach (var item in items)
        {
            var box = new CheckBox { IsChecked = item.Selected, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            box.SetResourceReference(StyleProperty, "Check");
            box.Checked += (_, _) => ApplyButton.IsEnabled = true;
            box.Unchecked += (_, _) => ApplyButton.IsEnabled = _plan.Any(p => p.Box.IsChecked == true);
            System.Windows.Automation.AutomationProperties.SetName(box, item.Title);
            DockPanel.SetDock(box, Dock.Left);

            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(Muted(item.OutsideRoblox ? $"Changes a Windows setting. {item.Detail}" : item.Detail));

            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(box);
            row.Children.Add(text);
            PlanItems.Children.Add(row);
            _plan.Add((item, box));
        }
        ApplyButton.IsEnabled = _plan.Any(p => p.Box.IsChecked == true);
        PlanPanel.Visibility = Visibility.Visible;
        OptimizeButton.IsEnabled = false;
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var chosen = _plan.Where(p => p.Box.IsChecked == true).Select(p => p.Item).ToList();
        bool done = OptimizePlan.Apply(chosen);
        ClosePlan();
        Sync();
        ShowResult(done
            ? $"Done: {string.Join(", ", chosen.Select(c => c.Title))}. Graphics changes count from the next time you open Roblox."
            : "Nothing was changed: Blox Code couldn't save how things were before.");
    }

    private void OnCancelPlan(object sender, RoutedEventArgs e) => ClosePlan();

    private void ClosePlan()
    {
        PlanPanel.Visibility = Visibility.Collapsed;
        OptimizeButton.IsEnabled = true;
    }

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        int kept = Optimizer.UndoEverything();
        ClosePlan();
        Sync();
        RefreshPower();
        string left = Optimizer.HasSomethingToUndo ? " Something couldn't be put back yet; Blox Code tries again when it next starts." : "";
        ShowResult((kept == 0
            ? "Everything is back as it was."
            : $"Everything is back as it was, except {kept} Fast Flag{(kept == 1 ? "" : "s")} you changed yourself since.") + left);
    }

    private void ShowResult(string text)
    {
        ResultText.Text = text;
        ResultText.Visibility = Visibility.Visible;
    }

    // ---- What holds this PC back -----------------------------------------------------------------

    private async void OnCheck(object sender, RoutedEventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        CheckButton.IsEnabled = false;
        Findings.Children.Clear();
        FindingsNote.Visibility = Visibility.Visible;
        FindingsNote.Text = "Checking…";
        try
        {
            var findings = PcCheck.Evaluate(await PcInspector.InspectAsync());
            FindingsNote.Text = "Nothing stands out. Blox Code looked at memory, processor, power, disk, screen, graphics driver, Windows' game settings and open Roblox windows.";
            FindingsNote.Visibility = findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var finding in findings)
                Findings.Children.Add(Row(finding, first: Findings.Children.Count == 0));
        }
        catch (Exception ex)
        {
            Logger.Warn("OptimizePage::Check", ex.Message);
            FindingsNote.Text = $"Couldn't check this PC: {ex.Message}";
        }
        finally
        {
            CheckButton.IsEnabled = true;
        }
    }

    private UIElement Row(Finding finding, bool first)
    {
        var panel = new StackPanel();
        if (!first)
        {
            var line = new Border();
            line.SetResourceReference(StyleProperty, "Divider");
            panel.Children.Add(line);
        }

        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        // Amber for what costs the most, grey for the rest; the order says the same without colour.
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 6, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, finding.Level == FindingLevel.Important ? "Brush.Warning" : "Brush.BorderStrong");
        row.Children.Add(dot);

        if (finding.Link is { } link)
        {
            var open = new Button { Content = finding.LinkLabel, VerticalAlignment = VerticalAlignment.Center };
            open.SetResourceReference(StyleProperty, "Button.Ghost");
            open.Click += (_, _) => Shell.Open(link, _window);
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
        }

        var text = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(new TextBlock { Text = finding.Title, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Muted(finding.Suggestion));
        row.Children.Add(text);
        panel.Children.Add(row);
        return panel;
    }

    private static TextBlock Muted(string text)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(StyleProperty, "Text.Muted");
        return block;
    }

    // ---- The options -----------------------------------------------------------------------------

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        var options = Store.Settings.Optimizer;
        options.PrioritizeRoblox = Prioritize.IsChecked == true;
        options.QuietWhilePlaying = Quiet.IsChecked == true;
        options.CloseHiddenRoblox = CloseHidden.IsChecked == true;
        options.BestPowerPlan = Power.IsChecked == true;
        options.PreferFastGpu = FastGpu.IsChecked == true;
        options.CalmBackgroundApps = Calm.IsChecked == true;
        Store.SaveSettings();

        // Off means undone, now, also if a game is running or Blox Code crashed during the last one.
        if (!options.BestPowerPlan)
            Optimizer.RestorePowerPlan();
        if (!options.PreferFastGpu)
            Optimizer.RestoreGpuPreferences();
        if (!options.PrioritizeRoblox)
            Optimizer.RestoreTuned(t => t.IsRoblox);
        if (!options.CalmBackgroundApps)
            Optimizer.RestoreTuned(t => !t.IsRoblox);
        Sync();
        RefreshPower();
    }

    private void RefreshPower()
    {
        var plans = Optimizer.Pc.PowerPlans();
        var active = Optimizer.Pc.ActivePowerPlan();
        bool available = plans.Any(p => p.IsHighPerformance);
        Power.IsEnabled = available || Store.Settings.Optimizer.BestPowerPlan;
        PowerText.Text = !available
            ? "Windows has no such plan on this PC. Its own power mode does the same job: Settings → System → Power → Best performance."
            : plans.Any(p => p.Id == active && p.IsHighPerformance) && Store.State.PowerPlan is null
                ? "Your PC already uses a high performance plan, so there is nothing to change now."
                : "Only while Roblox is open and the PC is plugged in; then your plan comes back. More heat and fan noise.";
    }

    private void OnAddProgram(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var listed = Store.Settings.Optimizer.BackgroundApps.Select(a => a.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path, bytes) in PcInspector.CandidatesForBackground().Where(c => !listed.Contains(Path.GetFileNameWithoutExtension(c.Path))).Take(12))
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{name}  ·  {PcCheck.Gb(bytes)}" } };
            item.Click += (_, _) => AddProgram(name, path);
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0)
            menu.Items.Add(new Separator());
        var browse = new MenuItem { Header = "Browse…" };
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "A program to quiet while you play" };
            if (dialog.ShowDialog(_window) == true)
                AddProgram(PcInspector.FriendlyName(dialog.FileName), dialog.FileName);
        };
        menu.Items.Add(browse);
        menu.IsOpen = true;
    }

    private void AddProgram(string name, string path)
    {
        if (!BackgroundPrograms.IsAllowed(path))
        {
            MessageDialog.Show(_window, "That one stays as it is", $"{name} is part of Windows, its security or Roblox, so Blox Code won't touch it.");
            return;
        }
        var options = Store.Settings.Optimizer;
        var app = new BackgroundApp { Name = name, Path = path };
        if (options.BackgroundApps.Any(a => a.ProcessName.Equals(app.ProcessName, StringComparison.OrdinalIgnoreCase)))
            return;
        options.BackgroundApps.Add(app);
        options.CalmBackgroundApps = true;   // Picking a program is the request.
        Store.SaveSettings();
        Sync();
        RefreshPrograms();
    }

    /// <summary>One row per program: its name, step back or close, and a remove button.</summary>
    private void RefreshPrograms()
    {
        ProgramList.Children.Clear();
        foreach (var app in Store.Settings.Optimizer.BackgroundApps.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var remove = new Button { Content = "Remove", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
            remove.SetResourceReference(StyleProperty, "Button.Ghost");
            remove.Click += (_, _) =>
            {
                Store.Settings.Optimizer.BackgroundApps.Remove(app);
                Store.SaveSettings();
                Optimizer.RestoreTuned(t => !t.IsRoblox && t.Name.Equals(app.ProcessName, StringComparison.OrdinalIgnoreCase));
                RefreshPrograms();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);

            var segments = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, close) in new[] { ("Quiet", false), ("Close", true) })
            {
                var segment = new RadioButton { Content = label, GroupName = "program" + app.GetHashCode(), IsChecked = app.Close == close };
                segment.SetResourceReference(StyleProperty, "Segment");
                segment.Checked += (_, _) =>
                {
                    app.Close = close;
                    Store.SaveSettings();
                };
                segments.Children.Add(segment);
            }
            var control = new Border { Child = segments, VerticalAlignment = VerticalAlignment.Center };
            control.SetResourceReference(StyleProperty, "Segmented");
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);

            row.Children.Add(new TextBlock { Text = app.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = app.Path, Margin = new Thickness(0, 0, 12, 0) });
            ProgramList.Children.Add(row);
        }
    }
}
