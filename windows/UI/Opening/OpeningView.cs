using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

public enum OpeningStage { Working, Done, Failed }

/// <summary>What the opening window has to show.</summary>
/// <param name="Title">What is happening, or what happened.</param>
/// <param name="Detail">How much was downloaded; when it failed, what to do about it.</param>
/// <param name="Tip">Said only in the title's tooltip: the package being downloaded.</param>
/// <param name="Fraction">0 to 1; null while nobody knows how long it takes.</param>
public sealed record OpeningState(string Title, string Detail = "", string? Tip = null, double? Fraction = null,
    MascotMood Mood = MascotMood.Walk, OpeningStage Stage = OpeningStage.Working);

/// <summary>
/// The inside of <see cref="BootstrapperWindow"/>, one per style, and <see cref="OpeningPlain"/> for
/// who chose a window without Bit. The window decides what there is to say; a view only shows it.
/// </summary>
public abstract class OpeningView : UserControl
{
    protected OpeningView() => Focusable = false;

    public static OpeningView For(LaunchTheme theme) => theme != LaunchTheme.Bit ? new OpeningPlain(theme) : ThemeManager.Style == AppStyle.Fase ? new OpeningFase() : new OpeningManual();

    /// <summary>The window's height while nothing went wrong.</summary>
    public virtual double Tall => 300;

    /// <summary>The view's own "Cancel". The window shows other buttons, under the view, when something fails.</summary>
    public abstract Button Cancel { get; }

    /// <summary>The version, for a view with room to say it.</summary>
    public virtual void SetVersion(string text, string? details) { }

    public abstract void Show(OpeningState state);

    /// <summary>One step of the animation, about eight a second, while Bit's animation is on.</summary>
    public virtual void Step() { }
}
