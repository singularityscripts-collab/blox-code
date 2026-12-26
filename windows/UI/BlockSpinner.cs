using System.Windows;
using System.Windows.Controls;

namespace BloxCode.UI;

/// <summary>Blox Code's working indicator: a block circling a square (▖ ▌ ▘ ▀ ▝ ▐ ▗ ▄).</summary>
public sealed class BlockSpinner : TextBlock
{
    private static readonly string[] Frames = { "▖", "▌", "▘", "▀", "▝", "▐", "▗", "▄" };
    private readonly Beat _beat;
    private int _frame;

    public BlockSpinner()
    {
        Text = "■";
        SetResourceReference(FontFamilyProperty, "Font.Mono");
        _beat = new Beat(this, 110, () => Text = Frames[++_frame % Frames.Length], () => Text = "■") { Wanted = true };
    }

    public static readonly DependencyProperty IsSpinningProperty = DependencyProperty.Register(
        nameof(IsSpinning), typeof(bool), typeof(BlockSpinner),
        new PropertyMetadata(true, (d, e) => ((BlockSpinner)d)._beat.Wanted = (bool)e.NewValue));

    public bool IsSpinning
    {
        get => (bool)GetValue(IsSpinningProperty);
        set => SetValue(IsSpinningProperty, value);
    }
}
