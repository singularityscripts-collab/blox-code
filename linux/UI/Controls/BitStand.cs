using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// Bit with something under his feet, for the places that only want him to be there: the model on its
/// plate in the manual, Bit on a tuft of grass in the level. With <see cref="Scene"/> the level gives
/// him a whole strip of sky, which goes on from a <see cref="DialogBar"/> right above it.
/// </summary>
public sealed class BitStand : Decorator
{
    public double Unit { get; set; } = 6;
    public bool Scene { get; set; }
    /// <summary>For pages where the level already has Bit in its sky: there, nothing is drawn here.</summary>
    public bool OnlyModel { get; set; }

    private BitMascot? _bit;
    private BitModel? _model;

    public BitStand() => IsHitTestVisible = false;

    protected override void OnAttachedToLogicalTree(Avalonia.LogicalTree.LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        Build();   // Its properties are set by now, in code as in XAML.
    }

    private void Build()
    {
        if (Child is not null || !IsVisible)
            return;
        if (ThemeManager.Style == AppStyle.Manual)
        {
            // The plate goes back to the right; that much more on the left centres his body.
            Child = _model = new BitModel { Unit = Unit, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = new TranslateTransform() };
            return;
        }
        if (OnlyModel)
        {
            IsVisible = false;
            return;
        }
        _bit = new BitMascot { Unit = Unit, IsAnimated = Store.Settings.AnimateMascot, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        Res.BindBrush(_bit, BitMascot.BodyProperty, "Brush.Mascot");
        Res.BindBrush(_bit, BitMascot.EyeProperty, "Brush.MascotEye");
        var ground = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        ground.Children.Add(_bit);
        Control grass;
        if (Scene)
        {
            grass = new Rectangle { Height = 8 };
            Res.BindBrush(grass, Shape.FillProperty, "Scene.Grass1");
            ground.Height = 128;
            Res.BindBrush(ground, Panel.BackgroundProperty, "Scene.Sky1");
            ground.Margin = new Thickness(0, -8, 0, 0);
        }
        else
        {
            grass = new Tuft { Width = Math.Ceiling(Unit * 24 / 4) * 4 };
            ground.HorizontalAlignment = HorizontalAlignment.Center;
        }
        Grid.SetRow(grass, 1);
        ground.Children.Add(grass);
        Child = ground;
    }

    /// <summary>He jumps for joy, and settles again.</summary>
    public async void Hop()
    {
        if (_model is { RenderTransform: TranslateTransform move } model)
        {
            model.Mood = MascotMood.Happy;
            if (Store.Settings.AnimateMascot)
                _ = Jump(move);
        }
        _bit?.Celebrate();
        await Task.Delay(1050);
        if (_model is not null)
            _model.Mood = MascotMood.Idle;
        if (_bit is not null)
            _bit.Mood = MascotMood.Idle;
    }

    private static async Task Jump(TranslateTransform move)
    {
        var time = TimeSpan.FromMilliseconds(140);
        move.Transitions = new Transitions { new DoubleTransition { Property = TranslateTransform.YProperty, Duration = time, Easing = new QuadraticEaseOut() } };
        foreach (double y in new[] { -14.0, 0, -14, 0 })
        {
            move.Y = y;
            await Task.Delay(time);
        }
        move.Transitions = null;
    }

    /// <summary>A strip of grass, uneven underneath, in whole pixels of the level.</summary>
    private sealed class Tuft : ThemedElement
    {
        private static readonly int[] Teeth = { 1, 0, 2, 1, 1, 0, 1, 2, 0, 1 };

        public Tuft() => RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

        protected override Size MeasureOverride(Size available) => new(0, 16);

        public override void Render(DrawingContext dc)
        {
            double width = Bounds.Width;
            dc.DrawRectangle(Paint("Scene.Grass1"), null, new Rect(0, 0, width, 8));
            for (int i = 0; i * 8 < width; i++)
                if (Teeth[i % Teeth.Length] is > 0 and var deep)
                    dc.DrawRectangle(Paint("Scene.Grass2"), null, new Rect(i * 8, 8, Math.Min(8, width - i * 8), deep * 4));
        }
    }
}
