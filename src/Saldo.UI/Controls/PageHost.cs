using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Styling;

namespace Saldo.UI.Controls;

/// <summary>
/// Where the page on screen is shown: a new page fades in over 150 ms (off with the system's
/// animations, <see cref="Motion"/>).
/// </summary>
/// <remarks>
/// Not Avalonia's <c>TransitioningContentControl</c> (A-H1, 0.4.0). That one cross-fades between
/// two presenters and leaves the one faded out at opacity 0. When the shell is attached to a new
/// Android activity (Back and reopen, a density or theme change), it moves the page into that
/// faded-out presenter without a transition, and the page stays invisible: only the bottom bar is
/// drawn. Here there is one presenter, and the fade is an animation that holds nothing once it
/// ends or is cancelled, so a re-attached page is always fully drawn.
/// </remarks>
public sealed class PageHost : ContentControl
{
    private static readonly Animation FadeIn = new()
    {
        Duration = TimeSpan.FromMilliseconds(150),
        FillMode = FillMode.None,
        Children =
        {
            new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(OpacityProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(OpacityProperty, 1d) } },
        },
    };

    private CancellationTokenSource? _fade;

    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ContentProperty && change.OldValue is not null && Motion.Enabled && VisualRoot is not null && Presenter is { } presenter)
        {
            StopFade();
            _fade = new CancellationTokenSource();
            _ = FadeIn.RunAsync(presenter, _fade.Token);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopFade();
        base.OnDetachedFromVisualTree(e);
    }

    private void StopFade()
    {
        _fade?.Cancel();
        _fade?.Dispose();
        _fade = null;
    }
}
