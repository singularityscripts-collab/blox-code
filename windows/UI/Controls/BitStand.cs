using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BloxCode.Core;

namespace BloxCode.UI;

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

    public BitStand()
    {
        IsHitTestVisible = false;
        Initialized += (_, _) => Build();
    }

    /// <summary>For code: properties first, then this.</summary>
    public static BitStand Of(double unit)
    {
        var stand = new BitStand { Unit = unit };
        stand.Build();
        return stand;
    }

    private void Build()
    {
        if (Child is not null)
            return;
        if (ThemeManager.Style == AppStyle.Manual)
        {
            // The plate goes back to the right; that much more on the left centres his body.
            Child = _model = new BitModel { Unit = Unit, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = new TranslateTransform() };
            return;
        }
        if (OnlyModel)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        _bit = new BitMascot { Unit = Unit, IsAnimated = Store.Settings.AnimateMascot, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        _bit.SetResourceReference(BitMascot.BodyProperty, "Brush.Mascot");
        _bit.SetResourceReference(BitMascot.EyeProperty, "Brush.MascotEye");
        var ground = new Grid();
        ground.RowDefinitions.Add(new RowDefinition());
        ground.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ground.Children.Add(_bit);
        FrameworkElement grass;
        if (Scene)
        {
            grass = new Rectangle { Height = 8 };
            grass.SetResourceReference(Shape.FillProperty, "Scene.Grass1");
            ground.Height = 128;
            ground.SetResourceReference(Panel.BackgroundProperty, "Scene.Sky1");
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
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -14, TimeSpan.FromMilliseconds(140))
                    { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2), EasingFunction = new QuadraticEase(), FillBehavior = FillBehavior.Stop });
        }
        _bit?.Celebrate();
        await Task.Delay(1050);
        if (_model is not null)
            _model.Mood = MascotMood.Idle;
        if (_bit is not null)
            _bit.Mood = MascotMood.Idle;
    }

    /// <summary>A strip of grass, uneven underneath, in whole pixels of the level.</summary>
    private sealed class Tuft : ThemedElement
    {
        private static readonly int[] Teeth = { 1, 0, 2, 1, 1, 0, 1, 2, 0, 1 };

        public Tuft() => RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

        protected override Size MeasureOverride(Size available) => new(0, 16);

        protected override void OnRender(DrawingContext dc)
        {
            double width = RenderSize.Width;
            dc.DrawRectangle(Paint("Scene.Grass1"), null, new Rect(0, 0, width, 8));
            for (int i = 0; i * 8 < width; i++)
                if (Teeth[i % Teeth.Length] is > 0 and var deep)
                    dc.DrawRectangle(Paint("Scene.Grass2"), null, new Rect(i * 8, 8, Math.Min(8, width - i * 8), deep * 4));
        }
    }
}
