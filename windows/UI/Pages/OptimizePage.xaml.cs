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
    private OptimizeGoal _goal;
    private bool _syncing;

    private static readonly (string Label, OptimizeGoal Goal, string Hint)[] Goals =
    {
        (L.K("Recommended"), OptimizeGoal.Recommended, L.K("What suits this PC, without making Roblox ugly for nothing.")),
        (L.K("Max FPS"), OptimizeGoal.MaxFps, L.K("Every frame counts and looks don't: the lightest graphics Roblox has, no sky, no moving shadows.")),
        (L.K("Potato PC"), OptimizeGoal.Potato, L.K("Max FPS, and frees memory too. For PCs with 4 GB or a very old processor.")),
        (L.K("Battery"), OptimizeGoal.Battery, L.K("Light graphics and 30 FPS, to play longer away from the charger.")),
    };

    public OptimizePage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);

        var pc = PcProfile.Current;
        PcName.Text = PcInspector.ProcessorName is { Length: > 0 } cpu ? cpu : L.T("This PC");
        PcDetails.Text = L.F($"{pc.Threads} threads · {Math.Round(pc.RamBytes / (double)(1L << 30))} GB of memory · {pc.Gpu?.Describe() ?? L.T("graphics card not recognised")}");
        QuietText.Text = L.T("Low priority, less memory and fewer checks while a game runs.")
            + (pc.IsWeak ? L.T(" On this PC, Roblox updates also wait until you stop playing to download.") : "");
        FastGpu.IsEnabled = pc.HasTwoGpus || Store.Settings.Optimizer.PreferFastGpu;
        GpuText.Text = pc.HasTwoGpus
            ? L.T("The same per-app choice as Windows' Graphics settings, made for every Roblox version. Counts from the next launch.")
            : L.T("For PCs with two graphics cards. This one has a single card, so there's nothing to choose.");
        foreach (var (label, goal, hint) in Goals)
        {
            var segment = new RadioButton { Content = L.T(label), GroupName = "goal" + GetHashCode(), IsChecked = goal == _goal };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += async (_, _) =>
            {
                _goal = goal;
                GoalHint.Text = L.T(hint);
                ResultText.Visibility = Visibility.Collapsed;
                if (PlanPanel.Visibility == Visibility.Visible)
                    await ShowPlanAsync();
            };
            GoalSegments.Children.Add(segment);
        }
        GoalHint.Text = L.T(Goals[0].Hint);
        Sync();
        RefreshPower();
        RefreshResolution();
        RefreshPrograms();
        ShowReadings();
        ShowLastGame();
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

    private async void OnOptimize(object sender, RoutedEventArgs e) => await ShowPlanAsync();

    /// <summary>What only Windows knows for the plan. Null frame cap: Roblox is open, or has never been.</summary>
    private static PlanExtras Extras(OptimizeGoal goal) => new(
        Optimizer.CanChangeRobloxSettings ? RobloxSettingsFile.ReadFrameCap() : null,
        PcInspector.RefreshHz,
        cap => Optimizer.SetFrameCap(cap),
        goal != OptimizeGoal.Potato ? Array.Empty<BackgroundApp>() : PcInspector.CandidatesForBackground()
            .Where(c => c.Bytes >= 300L << 20 && !Store.Settings.Optimizer.BackgroundApps.Any(a => a.ProcessName.Equals(Path.GetFileNameWithoutExtension(c.Path), StringComparison.OrdinalIgnoreCase)))
            .Take(3).Select(c => new BackgroundApp { Name = c.Name, Path = c.Path }).ToList());

    private async Task ShowPlanAsync()
    {
        var goal = _goal;
        OptimizeButton.IsEnabled = false;
        ResultText.Visibility = Visibility.Collapsed;
        List<PlanItem> items;
        try
        {
            items = OptimizePlan.For(PcProfile.Current, goal, await Task.Run(() => Extras(goal)));
        }
        catch (Exception ex)
        {
            Logger.Warn("OptimizePage::Plan", ex.Message);
            items = OptimizePlan.For(PcProfile.Current, goal);
        }
        if (goal != _goal)
            return;   // Another goal was picked while Windows answered.
        if (items.Count == 0)
        {
            ClosePlan();
            ShowResult(goal == OptimizeGoal.Recommended ? L.T("Everything Blox Code can set for this PC is already set.") : L.T("Everything this goal needs is already set."));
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
            text.Children.Add(Muted(item.OutsideRoblox ? L.F($"Changes a Windows setting. {item.Detail}") : item.Detail));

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
            ? L.F($"Done: {string.Join(", ", chosen.Select(c => c.Title))}. Graphics changes count from the next time you open Roblox.")
            : L.T("Nothing was changed: Blox Code couldn't save how things were before."));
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
        RefreshResolution();
        string left = Optimizer.HasSomethingToUndo ? L.T(" Something couldn't be put back yet; Blox Code tries again when it next starts.") : "";
        ShowResult((kept == 0
            ? L.T("Everything is back as it was.")
            : L.F($"Everything is back as it was, except {kept} Fast Flag{(kept == 1 ? "" : "s")} you changed yourself since.")) + left);
    }

    private void ShowResult(string text)
    {
        ResultText.Text = text;
        ResultText.Visibility = Visibility.Visible;
    }

    // ---- Measuring -------------------------------------------------------------------------------

    private static readonly TimeSpan MeasureFor = TimeSpan.FromSeconds(10);

    private async void OnMeasure(object sender, RoutedEventArgs e)
    {
        MeasureButton.IsEnabled = false;
        try
        {
            var owners = Optimizer.Pc.WindowOwners();
            var player = Optimizer.Pc.Processes(Optimizer.PlayerProcess).FirstOrDefault(p => owners?.Contains(p.Pid) == true);
            if (player is null)
            {
                MeasureText.Text = L.T("Open a game first, then come back and click Measure FPS.");
                return;
            }
            for (int left = 5; left > 0; left--)
            {
                MeasureText.Text = L.F($"Go to the game now: counting starts in {left}…");
                await Task.Delay(1000);
            }
            MeasureText.Text = L.F($"Counting frames for {MeasureFor.TotalSeconds:0} seconds. Stay in the game…");
            IntPtr window;
            using (var process = System.Diagnostics.Process.GetProcessById(player.Pid))
                window = process.MainWindowHandle;
            var times = await FrameMeter.MeasureAsync(window, MeasureFor);
            if (times is null)
            {
                MeasureText.Text = L.T("This Windows doesn't let other programs count frames. It needs Windows 10 version 1903 or newer.");
                return;
            }
            if (FrameStats.From(times) is not { } result)
            {
                MeasureText.Text = L.T("Almost no frames appeared. Was the game minimized, or closed? Try again with it on the screen.");
                return;
            }
            Store.State.FrameReadings.Insert(0, new FrameReading { At = DateTime.Now, Fps = result.Fps, LowFps = result.LowFps, Setup = FastFlagPresets.CurrentGraphicsPreset?.ToString() ?? "Custom" });
            if (Store.State.FrameReadings.Count > FrameStats.Keep)
                Store.State.FrameReadings.RemoveRange(FrameStats.Keep, Store.State.FrameReadings.Count - FrameStats.Keep);
            Store.SaveState();
            Logger.Info("OptimizePage::Measure", $"{result.Fps:0.0} FPS, slowest 1% at {result.LowFps:0.0}");
            MeasureText.Text = Optimizer.Pc.CurrentDisplayMode() is { } screen && result.Fps >= screen.Hz * 0.97
                ? L.F($"{result.Fps:0} FPS. That is all your screen can show ({screen.Hz} Hz), so the game may be doing even better.")
                : L.F($"{result.Fps:0} FPS. The slowest moments were at {result.LowFps:0}.");
            ShowReadings();
        }
        catch (Exception ex)
        {
            Logger.Warn("OptimizePage::Measure", ex.Message);
            MeasureText.Text = L.F($"Couldn't measure: {ex.Message}");
        }
        finally
        {
            MeasureButton.IsEnabled = true;
        }
    }

    private void ShowReadings()
    {
        Readings.Children.Clear();
        foreach (var reading in Store.State.FrameReadings)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var number = new TextBlock { Text = L.F($"{reading.Fps:0} FPS"), Width = 76 };
            number.SetResourceReference(StyleProperty, "Text.Mono");
            row.Children.Add(number);
            row.Children.Add(Muted(L.F($"slowest at {reading.LowFps:0} · {L.T(reading.Setup)} graphics · {reading.At:g}")));
            Readings.Children.Add(row);
        }
    }

    private void ShowLastGame()
    {
        if (Store.State.LastSession is not { } last)
            return;
        var parts = new List<string> { $"{last.StartedAt.ToLocalTime():g}", L.F($"{last.Minutes:0} min") };
        if (last.Gpu is { } gpu)
            parts.Add(L.F($"graphics card {gpu * 100:0}%"));
        if (last.Cpu is { } cpu)
            parts.Add(L.F($"processor {cpu * 100:0}%"));
        if (last.LeastFreeMemory is { } memory)
            parts.Add(L.F($"never less than {PcCheck.Gb(memory)} of memory free"));
        LastGameText.Text = string.Join(" · ", parts);
        LastGameFindings.Children.Clear();
        foreach (var finding in last.Judge())
            LastGameFindings.Children.Add(Row(finding, first: LastGameFindings.Children.Count == 0));
        LastGame.Visibility = Visibility.Visible;
    }

    // ---- Resolution ------------------------------------------------------------------------------

    private void RefreshResolution()
    {
        string? chosen = Store.Settings.Optimizer.PlayResolution;
        ResolutionButton.Content = chosen?.Replace("x", " × ") ?? L.T("Off");
        ResolutionButton.IsEnabled = chosen is not null || Optimizer.PlayResolutions().Count > 0;
        ResolutionText.Text = ResolutionButton.IsEnabled
            ? L.T("Fewer pixels to draw helps a weak graphics card, for a softer picture. The whole main screen changes while a game is open and goes back when it closes.")
            : L.T("Your screen has no smaller size of the same shape, or a game is open now.");
    }

    private void OnResolution(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ResolutionButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var off = new MenuItem { Header = L.T("Off") };
        off.Click += (_, _) => SetResolution(null);
        menu.Items.Add(off);
        foreach (var mode in Optimizer.PlayResolutions())
        {
            double saved = Optimizer.Pc.CurrentDisplayMode() is { } now ? 1 - (double)(mode.Width * mode.Height) / (now.Width * now.Height) : 0;
            var item = new MenuItem { Header = L.F($"{mode.Width} × {mode.Height}  ·  {saved * 100:0}% fewer pixels") };
            item.Click += (_, _) => TryResolution(mode);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Shown for a moment first, like Windows does: a screen that can't manage it goes back by itself.</summary>
    private void TryResolution(DisplayMode mode)
    {
        if (!Optimizer.ApplyResolution(mode.Size))
        {
            MessageDialog.Show(_window, L.T("That size didn't work"), L.T("Windows refused to switch to it. Nothing was changed."));
            return;
        }
        bool keep;
        try
        {
            keep = MessageDialog.AskBriefly(_window, L.T("Can you read this?"), L.F($"This is {mode.Width} × {mode.Height}. The screen goes back to normal now, and changes like this only while a game is open."), L.T("Use it in games"), L.T("Go back"), 15);
        }
        finally { Optimizer.RestoreResolution(); }
        if (keep)
            SetResolution(mode.Size);
    }

    private void SetResolution(string? size)
    {
        Store.Settings.Optimizer.PlayResolution = size;
        Store.SaveSettings();
        if (size is null)
            Optimizer.RestoreResolution();
        Sync();
        RefreshResolution();
    }

    // ---- What holds this PC back -----------------------------------------------------------------

    private async void OnCheck(object sender, RoutedEventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        CheckButton.IsEnabled = false;
        Findings.Children.Clear();
        FindingsNote.Visibility = Visibility.Visible;
        FindingsNote.Text = L.T("Checking…");
        try
        {
            var findings = PcCheck.Evaluate(await PcInspector.InspectAsync());
            FindingsNote.Text = L.T("Nothing stands out. Blox Code looked at memory, processor, power, disk, screen, graphics driver, Windows' game settings and open Roblox windows.");
            FindingsNote.Visibility = findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var finding in findings)
                Findings.Children.Add(Row(finding, first: Findings.Children.Count == 0));
        }
        catch (Exception ex)
        {
            Logger.Warn("OptimizePage::Check", ex.Message);
            FindingsNote.Text = L.F($"Couldn't check this PC: {ex.Message}");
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
        bool mode = Optimizer.Pc.PowerMode() is not null;
        Power.IsEnabled = available || mode || Store.Settings.Optimizer.BestPowerPlan;
        PowerText.Text = !available
            ? mode
                ? L.T("This PC has no such plan, so Windows' own power mode is set to Best performance while Roblox is open and the PC is plugged in; then yours comes back. More heat and fan noise.")
                : L.T("Windows has no such plan on this PC.")
            : plans.Any(p => p.Id == active && p.IsHighPerformance) && Store.State.PowerPlan is null
                ? L.T("Your PC already uses a high performance plan, so there is nothing to change now.")
                : L.T("Only while Roblox is open and the PC is plugged in; then your plan comes back. More heat and fan noise.");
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
        var browse = new MenuItem { Header = L.T("Browse…") };
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Programs (*.exe)|*.exe"), Title = L.T("A program to quiet while you play") };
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
            MessageDialog.Show(_window, L.T("That one stays as it is"), L.F($"{name} is part of Windows, its security or Roblox, so Blox Code won't touch it."));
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
            var remove = new Button { Content = L.T("Remove"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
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
            foreach (var (label, close) in new[] { (L.T("Quiet"), false), (L.T("Close"), true) })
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
