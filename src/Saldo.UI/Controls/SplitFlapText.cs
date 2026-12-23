using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Saldo.UI.Controls;

/// <summary>
/// Text that changes like a station's split-flap departure board: each digit steps forward
/// 0→1→2… until it shows the new value, settling from left to right. While <see cref="IsSpinning"/>
/// is true (data is loading) the digits keep turning, so a slow load reads as the board updating
/// rather than the app hanging.
/// <para>
/// Bind <see cref="Value"/>, not <c>Text</c>: <c>Text</c> is what is on the board right now. Only
/// digits flap; symbols and separators show their final form at once, and the text is aligned on
/// its right end so units stay over units when the length changes. Use tabular figures (the
/// Figure classes) so the width does not jitter.
/// </para>
/// <para>
/// Cost: one timer per board, ticking about twenty times a second only while something moves.
/// With the system's animations off (<see cref="Motion"/>) it shows the value at once.
/// </para>
/// </summary>
public class SplitFlapText : TextBlock
{
    private static readonly TimeSpan FlapInterval = TimeSpan.FromMilliseconds(45);

    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<SplitFlapText, string?>(nameof(Value), string.Empty);

    public static readonly StyledProperty<bool> IsSpinningProperty =
        AvaloniaProperty.Register<SplitFlapText, bool>(nameof(IsSpinning));

    private DispatcherTimer? _timer;
    private char[] _shown = [];
    private int[] _flipsLeft = [];

    // Styled as a TextBlock: the Figure and Caption classes apply.
    protected override Type StyleKeyOverride => typeof(TextBlock);

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool IsSpinning
    {
        get => GetValue(IsSpinningProperty);
        set => SetValue(IsSpinningProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == IsSpinningProperty)
        {
            OnTargetChanged();
        }
    }

    // A page left mid-flip must not leave a timer ticking behind it.
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        Snap(Value ?? string.Empty);
    }

    private void OnTargetChanged()
    {
        var target = Value ?? string.Empty;

        // Before it is on screen, or with animations off, just show the value.
        if (!IsLoaded || !Motion.Enabled || (!IsSpinning && _shown.Length == 0))
        {
            Snap(target);
            return;
        }

        Realign(target);
        StartTimer();
    }

    private void Snap(string target)
    {
        _timer?.Stop();
        _shown = target.ToCharArray();
        _flipsLeft = new int[_shown.Length];
        Text = target;
    }

    /// <summary>
    /// Lays the board out for the target's shape, keeping the digits currently showing (matched
    /// from the right) so they flap on from where they are, and sets how many flips each digit
    /// must make at least — more for each digit further right, so the board settles left to right.
    /// </summary>
    private void Realign(string target)
    {
        var shift = target.Length - _shown.Length;
        var shown = new char[target.Length];
        var flips = new int[target.Length];
        var digitIndex = 0;
        for (var i = 0; i < target.Length; i++)
        {
            if (!char.IsDigit(target[i]))
            {
                shown[i] = target[i];
                continue;
            }

            var old = i - shift;
            shown[i] = old >= 0 && old < _shown.Length && char.IsDigit(_shown[old]) ? _shown[old] : '0';
            flips[i] = 3 + digitIndex++;
        }

        _shown = shown;
        _flipsLeft = flips;
        Text = new string(_shown);
    }

    private void StartTimer()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = FlapInterval };
            _timer.Tick += (_, _) => Flap();
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void Flap()
    {
        var target = Value ?? string.Empty;
        if (_shown.Length != target.Length)
        {
            Realign(target);
        }

        var moving = false;
        for (var i = 0; i < _shown.Length; i++)
        {
            if (!char.IsDigit(target[i]))
            {
                _shown[i] = target[i];
                continue;
            }

            // Spinning: every digit keeps turning. Settling: turn until it shows the target digit
            // and has made its minimum number of flips.
            if (IsSpinning || _shown[i] != target[i] || _flipsLeft[i] > 0)
            {
                _shown[i] = _shown[i] == '9' ? '0' : (char)(_shown[i] + 1);
                if (_flipsLeft[i] > 0)
                {
                    _flipsLeft[i]--;
                }

                moving = true;
            }
        }

        Text = new string(_shown);
        if (!moving)
        {
            _timer!.Stop();
        }
    }
}
