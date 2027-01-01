using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// What pages are made of, the same in every style: a <see cref="PageBand"/>, then a <see cref="Section"/>
/// for each group, with its <see cref="SettingRow"/>s in a <see cref="RowsPanel"/>. How each one looks is
/// in Controls.axaml (shared) and Manual.axaml / Fase.axaml. The Windows app has the same pieces.
/// </summary>
[PseudoClasses(":untitled", ":undescribed", ":acting")]
public abstract class Block : ContentControl
{
    public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<Block, string>(nameof(Title), "");
    public static readonly StyledProperty<string> DescriptionProperty = AvaloniaProperty.Register<Block, string>(nameof(Description), "");
    public static readonly StyledProperty<object?> ActionsProperty = AvaloniaProperty.Register<Block, object?>(nameof(Actions));

    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <summary>The sentence under the title.</summary>
    public string Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>A button or a panel of them.</summary>
    public object? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }

    protected Block()
    {
        Focusable = false;
        PseudoClasses.Set(":untitled", true);
        PseudoClasses.Set(":undescribed", true);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
            PseudoClasses.Set(":untitled", string.IsNullOrEmpty(Title));
        else if (change.Property == DescriptionProperty)
            PseudoClasses.Set(":undescribed", string.IsNullOrEmpty(Description));
        else if (change.Property == ActionsProperty)
        {
            PseudoClasses.Set(":acting", Actions is not null);
            Slot(change);
        }
    }

    /// <summary>What is put in a slot belongs to the block, as its Content does, and inherits from it.</summary>
    protected void Slot(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.OldValue is ILogical old)
            LogicalChildren.Remove(old);
        if (change.NewValue is ILogical added)
            LogicalChildren.Add(added);
    }
}

/// <summary>A page's title, its one-line introduction (Description) and what acts on the whole page.</summary>
[PseudoClasses(":scrolls")]
public sealed class PageBand : Block
{
    /// <summary>It goes up and down with the page's sections. False on a page whose list scrolls instead.</summary>
    public bool Scrolls { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Scrolls = this.GetVisualParent() is PagePanel;
        PseudoClasses.Set(":scrolls", Scrolls);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        (TopLevel.GetTopLevel(this) as MainWindow)?.Shell.ShowBand(this);
    }
}

/// <summary>A titled group of a page. The style draws it by its place: in the level each one is a layer of ground deeper.</summary>
public sealed class Section : Block
{
    public static readonly StyledProperty<int> IndexProperty = AvaloniaProperty.Register<Section, int>(nameof(Index));

    /// <summary>Its place among the sections showing on the page, from 0.</summary>
    public int Index { get => GetValue(IndexProperty); private set => SetValue(IndexProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Renumber();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
            Renumber();
    }

    private void Renumber()
    {
        int index = 0;
        if (Parent is Panel panel)
            foreach (var section in panel.Children.OfType<Section>().Where(s => s.IsVisible))
                section.Index = index++;
    }
}

/// <summary>
/// What a page's pieces go in, one under the other. The last section takes what is left of the window, so its
/// ground goes down to the bottom. In "Manual de montar" a section can share the line of the one before it.
/// </summary>
public sealed class PagePanel : Panel
{
    static PagePanel()
    {
        AffectsParentMeasure<PagePanel>(BesideProperty);
    }

    // A page's margin at each side is 32; two sections side by side share one between them.
    private const double Least = 760, Overlap = 16;

    /// <summary>On a <see cref="Section"/>: at the right of the one before it, when the style and the window have the room.</summary>
    public static readonly AttachedProperty<bool> BesideProperty = AvaloniaProperty.RegisterAttached<PagePanel, Control, bool>("Beside", false);

    public static bool GetBeside(Control element) => element.GetValue(BesideProperty);
    public static void SetBeside(Control element, bool value) => element.SetValue(BesideProperty, value);

    /// <summary>The pieces showing, by line: one, or two that go side by side.</summary>
    private List<List<Control>> Lines(double width)
    {
        bool room = ThemeManager.Style == AppStyle.Manual && width >= Least;
        var lines = new List<List<Control>>();
        foreach (Control child in Children)
        {
            if (!child.IsVisible)
                continue;
            if (room && GetBeside(child) && lines.Count > 0 && lines[^1] is [Section] line)
                line.Add(child);
            else
                lines.Add(new() { child });
        }
        return lines;
    }

    protected override Size MeasureOverride(Size available)
    {
        double height = 0, width = 0;
        foreach (var line in Lines(available.Width))
        {
            double each = line.Count == 1 ? available.Width : available.Width / 2 + Overlap;
            foreach (var piece in line)
                piece.Measure(new Size(each, double.PositiveInfinity));
            height += line.Max(p => p.DesiredSize.Height);
            width = Math.Max(width, line.Max(p => p.DesiredSize.Width));
        }
        return new Size(double.IsInfinity(available.Width) ? width : available.Width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double y = 0;
        var lines = Lines(size.Width);
        foreach (var line in lines)
        {
            double tall = line.Max(p => p.DesiredSize.Height);
            if (line == lines[^1] && line[0] is Section)
                tall = Math.Max(tall, size.Height - y);
            if (line.Count == 1)
                line[0].Arrange(new Rect(0, y, size.Width, tall));
            else
            {
                double each = size.Width / 2 + Overlap;
                line[0].Arrange(new Rect(0, y, each, tall));
                line[1].Arrange(new Rect(size.Width - each, y, each, tall));
            }
            y += tall;
        }
        return size;
    }
}

/// <summary>A filled strip that says something and may offer to act on it.</summary>
public sealed class Callout : Block { }

/// <summary>
/// One setting: title, description, and what changes it (Actions). A switch stays at the top right; any
/// other control goes to the right when there is room for it, and under the description when there isn't.
/// Content goes under all that, across the row: a list, a field.
/// </summary>
public sealed class SettingRow : Block
{
    public static readonly StyledProperty<object?> PictureProperty = AvaloniaProperty.Register<SettingRow, object?>(nameof(Picture));

    public object? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }

    // Named for whoever listens to the screen: the control has no text of its own.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PictureProperty)
            Slot(change);
        else if ((change.Property == ActionsProperty || change.Property == TitleProperty) && Actions is CheckBox box && Title.Length > 0)
            AutomationProperties.SetName(box, Title);
    }
}

/// <summary>Arranges a <see cref="SettingRow"/>'s pieces: picture, texts, action and content, in this order.</summary>
public sealed class RowLayout : Panel
{
    private const double LeastText = 180, PictureGap = 14, ActionGap = 16, Below = 10;

    private Rect _picture, _text, _action, _more;
    private bool _beside;

    private SettingRow? Row => TemplatedParent as SettingRow;

    protected override Size MeasureOverride(Size available) => Place(available.Width, measure: true);

    protected override Size ArrangeOverride(Size size)
    {
        Place(size.Width, measure: false);
        Children[0].Arrange(_picture);
        Children[1].Arrange(_text);
        Children[2].Arrange(_action);
        Children[3].Arrange(_more);
        return size;
    }

    private Size Place(double width, bool measure)
    {
        Control picture = Children[0], text = Children[1], action = Children[2], more = Children[3];
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        if (measure)
            picture.Measure(free);
        double left = picture.DesiredSize.Width > 0 ? picture.DesiredSize.Width + PictureGap : 0;
        bool isSwitch = Row?.Actions is CheckBox, hasAction = Row?.Actions is not null;
        if (measure)
        {
            action.Measure(free);
            _beside = isSwitch || width - left - action.DesiredSize.Width - ActionGap >= LeastText;
            if (!_beside)
                action.Measure(new Size(Math.Max(0, width - left), double.PositiveInfinity));
        }
        bool beside = _beside;
        var act = action.DesiredSize;
        double textWidth = Math.Max(0, width - left - (beside && act.Width > 0 ? act.Width + ActionGap : 0));
        if (measure)
            text.Measure(new Size(textWidth, double.PositiveInfinity));

        double textHeight = text.DesiredSize.Height, top = Math.Max(textHeight, picture.DesiredSize.Height);
        if (beside)
            top = Math.Max(top, act.Height);
        _picture = new Rect(0, 0, picture.DesiredSize.Width, picture.DesiredSize.Height);
        // A switch stays at the top; a title with nothing under it stands level with it.
        double textTop = !beside ? 0 : Math.Max(0, ((isSwitch ? act.Height : top) - textHeight) / 2);
        _text = new Rect(left, textTop, textWidth, textHeight);
        if (beside)
            _action = new Rect(Math.Max(0, width - act.Width), isSwitch ? 0 : (top - act.Height) / 2, act.Width, act.Height);
        else
        {
            bool shows = hasAction && act.Height > 0;
            _action = new Rect(left, textHeight + (shows ? Below : 0), Math.Min(act.Width, Math.Max(0, width - left)), act.Height);
            top = Math.Max(top, _action.Bottom);
        }

        if (measure)
            more.Measure(new Size(width, double.PositiveInfinity));
        double under = more.DesiredSize.Height > 0 ? Below : 0;
        _more = new Rect(0, top + under, double.IsInfinity(width) ? more.DesiredSize.Width : width, more.DesiredSize.Height);
        return new Size(double.IsInfinity(width) ? left + text.DesiredSize.Width + act.Width : width, _more.Bottom);
    }
}

/// <summary>
/// Rows in one, two or three columns, read left to right and then down, so that no line is left with a hole:
/// a row alone on its line takes all of it. The rows of a line share the tallest one's height. The manual
/// rules a line under each line of rows but the last.
/// </summary>
public sealed class RowsPanel : Panel
{
    static RowsPanel()
    {
        AffectsParentMeasure<RowsPanel>(WideProperty, BreakProperty);
        LineBrushProperty.Changed.AddClassHandler<RowsPanel>((panel, _) => panel._rules.Draw(panel._lines, panel.GetValue(LineBrushProperty)));
    }

    private const double Narrowest = 296;

    public static readonly AttachedProperty<bool> WideProperty = AvaloniaProperty.RegisterAttached<RowsPanel, Control, bool>("Wide", false);

    /// <summary>The row takes the whole width: a list, a text field, four or more choices.</summary>
    public static bool GetWide(Control o) => o.GetValue(WideProperty);
    public static void SetWide(Control o, bool value) => o.SetValue(WideProperty, value);

    public static readonly AttachedProperty<bool> BreakProperty = AvaloniaProperty.RegisterAttached<RowsPanel, Control, bool>("Break", false);

    /// <summary>The row starts a new line, and the columns are chosen again from it on.</summary>
    public static bool GetBreak(Control o) => o.GetValue(BreakProperty);
    public static void SetBreak(Control o, bool value) => o.SetValue(BreakProperty, value);

    private static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<RowsPanel, IBrush?>("LineBrush");

    private readonly List<(Control Row, Rect Cell)> _cells = new();
    private readonly List<Rect> _lines = new();

    private readonly Rules _rules = new();

    public RowsPanel()
    {
        this[!LineBrushProperty] = this.GetResourceObservable("Brush.Border").ToBinding();
        VisualChildren.Add(_rules);   // A panel itself can't draw but its background.
    }

    protected override Size MeasureOverride(Size available)
    {
        bool manual = ThemeManager.Style == AppStyle.Manual;
        double gap = manual ? 32 : 36, above = manual ? 12 : 10, below = manual ? 13 : 10;
        double width = double.IsInfinity(available.Width) ? Narrowest * 2 + gap : available.Width;
        int most = Math.Clamp((int)Math.Floor((width + gap) / (Narrowest + gap)), 1, 3);

        _cells.Clear();
        _lines.Clear();
        double y = 0;
        var run = new List<Control>();   // Rows that share their columns.
        void Finish()
        {
            int columns = run.Count % 3 == 0 && run.All(r => r is not SettingRow { Actions: not (null or CheckBox or TextBlock) }) ? most : Math.Min(most, 2);
            for (int first = 0; first < run.Count; first += columns)
            {
                var line = run.GetRange(first, Math.Min(columns, run.Count - first));
                int across = line.Count == 1 ? 1 : columns;
                double column = Math.Floor((width - gap * (across - 1)) / across);
                foreach (var row in line)
                    row.Measure(new Size(column, double.PositiveInfinity));
                double height = line.Max(r => r.DesiredSize.Height);
                for (int i = 0; i < line.Count; i++)
                {
                    _cells.Add((line[i], new Rect(i * (column + gap), y + above, column, height)));
                    if (manual)
                        _lines.Add(new Rect(i * (column + gap), y + above + height + below - 1, column, 1));
                }
                y += above + height + below;
            }
            run.Clear();
        }

        foreach (Control row in Children)
        {
            if (!row.IsVisible)
                continue;
            bool wide = GetWide(row);
            if (wide || GetBreak(row))
                Finish();
            run.Add(row);
            if (wide)
                Finish();
        }
        Finish();
        // Nothing follows the last line of rows, so no rule under it.
        double lastTop = _cells.Count == 0 ? 0 : _cells[^1].Cell.Y;
        _lines.RemoveAll(l => l.Y > lastTop);
        _rules.Measure(new Size());
        return new Size(width, manual && _cells.Count > 0 ? y - below : y);   // The next section leaves its own room.
    }

    protected override Size ArrangeOverride(Size size)
    {
        foreach (var (row, cell) in _cells)
            row.Arrange(cell);
        _rules.Draw(_lines, GetValue(LineBrushProperty));
        _rules.Arrange(new Rect(size));
        return size;
    }

    private sealed class Rules : Control
    {
        private IReadOnlyList<Rect> _lines = Array.Empty<Rect>();
        private IBrush? _brush;

        public Rules() => IsHitTestVisible = false;

        public void Draw(IReadOnlyList<Rect> lines, IBrush? brush)
        {
            (_lines, _brush) = (lines, brush);
            InvalidateVisual();
        }

        public override void Render(DrawingContext dc)
        {
            double pixel = 1 / ThemedElement.Scale(this);
            foreach (var line in _lines)
                dc.DrawRectangle(_brush, null, new Rect(line.X, Math.Round(line.Y / pixel) * pixel, line.Width, Math.Max(pixel, Math.Round(line.Height / pixel) * pixel)));
        }
    }
}

/// <summary>The manual's page heading: title, introduction and actions. The introduction stands on the title's baseline when it fits beside it, and goes under it when it doesn't.</summary>
public sealed class BandLayout : Panel
{
    private const double Gap = 18;
    private Rect _title, _intro, _actions;

    protected override Size MeasureOverride(Size available)
    {
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Control title = Children[0], intro = Children[1], actions = Children[2];
        actions.Measure(free);
        title.Measure(free);
        intro.Measure(free);
        double width = double.IsInfinity(available.Width) ? title.DesiredSize.Width + Gap + intro.DesiredSize.Width + actions.DesiredSize.Width : available.Width;
        double room = Math.Max(0, width - (actions.DesiredSize.Width > 0 ? actions.DesiredSize.Width + Gap : 0));
        _title = new Rect(new Point(), title.DesiredSize);
        if (title.DesiredSize.Width + Gap + intro.DesiredSize.Width <= room)
            _intro = new Rect(new Point(_title.Right + Gap, Math.Max(0, Baseline(title) - Baseline(intro))), intro.DesiredSize);
        else
        {
            intro.Measure(new Size(room, double.PositiveInfinity));
            _intro = new Rect(new Point(0, _title.Bottom + 4), intro.DesiredSize);
        }
        double height = Math.Max(Math.Max(_title.Bottom, _intro.Bottom), actions.DesiredSize.Height);
        _actions = new Rect(Math.Max(0, width - actions.DesiredSize.Width), 0, actions.DesiredSize.Width, actions.DesiredSize.Height);
        return new Size(width, height);
    }

    private static double Baseline(Control text) => text is TextBlock block ? block.TextLayout.TextLines[0].Baseline : text.DesiredSize.Height;

    protected override Size ArrangeOverride(Size size)
    {
        Children[0].Arrange(_title);
        Children[1].Arrange(_intro);
        Children[2].Arrange(_actions);
        return size;
    }
}
