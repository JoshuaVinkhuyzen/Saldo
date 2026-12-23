using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Saldo.Presentation.Localization;
using Saldo.Presentation.Services;

namespace Saldo.UI.Controls;

/// <summary>
/// A page's guide: the page dimmed except a hole around the part being explained, a ring round
/// that part, and a card saying what it is, with Back, Next and Skip. The parts are found by
/// their <see cref="Guide.Key"/>; a step whose part is not on the page is left out, and the card
/// never covers the part it explains (<see cref="GuideLayout"/>).
/// When it ends, every scroller on the page goes back to where the user had it.
/// </summary>
public sealed class GuideOverlay : UserControl
{
    private const double HolePadding = 6;

    private readonly Canvas _surface = new() { Background = Brushes.Transparent };
    private readonly Avalonia.Controls.Shapes.Path _dim = new();
    private readonly Border _ring = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), IsHitTestVisible = false, IsVisible = false };
    private readonly Border _card;
    private readonly TextBlock _counter = new() { Classes = { "Caption" }, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _title = new() { Classes = { "CardTitle" }, FontSize = 17, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _body = new() { Classes = { "Muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16) };
    private readonly Button _skip = new() { Classes = { "Quiet" } };
    private readonly Button _back = new();
    private readonly Button _next = new() { Classes = { "Primary" } };
    private readonly List<(ScrollViewer Viewer, Vector Offset)> _scrolledFrom = [];

    private IReadOnlyList<GuideStep> _steps = [];
    private Control? _page;
    private int _index;
    private TaskCompletionSource<bool>? _finished;
    private (GuidePlace Place, Size Screen)? _placed;

    public GuideOverlay()
    {
        IsVisible = false;
        Focusable = true;
        AutomationProperties.SetName(this, "Guide");
        AutomationProperties.SetHelpText(_counter, "GuideCounter");
        AutomationProperties.SetHelpText(_title, "GuideTitle");
        AutomationProperties.SetHelpText(_body, "GuideBody");
        AutomationProperties.SetName(_skip, "Skip guide");
        AutomationProperties.SetName(_back, "Guide back");
        AutomationProperties.SetName(_next, "Guide next");

        _dim.Bind(Shape.FillProperty, this.GetResourceObservable("Scrim", v => v as IBrush));
        _ring.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Accent", v => v as IBrush));

        _skip.Click += (_, _) => Finish(seen: true);
        _back.Click += (_, _) => Back();
        _next.Click += (_, _) => Next();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { _back, _next } };
        var foot = new DockPanel { Children = { _skip, buttons } };
        DockPanel.SetDock(_skip, Dock.Left);

        _card = new Border
        {
            Classes = { "Card" },
            Padding = new Thickness(20, 16),
            Child = new StackPanel { Children = { _counter, _title, _body, foot } },
        };
        _card.Bind(Border.BoxShadowProperty, this.GetResourceObservable("PopupShadow"));

        _surface.Children.Add(_dim);
        _surface.Children.Add(_ring);
        _surface.Children.Add(_card);
        Content = _surface;

        // Tab stays among the guide's own buttons: the page under it could be changed with the keyboard.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        // The page takes its new shape after this one is told of it, so the part is looked for then.
        SizeChanged += (_, _) =>
        {
            FitCard();
            Dispatcher.UIThread.Post(Reveal, DispatcherPriority.Loaded);
        };
    }

    /// <summary>A screen people touch: the steps speak of a finger, not a mouse.</summary>
    public bool IsTouch { get; set; }

    public bool IsShowing => IsVisible;

    /// <summary>
    /// Shows a page's steps one at a time. Done once the user has finished or skipped them (true),
    /// or once the page was left under them (false: <see cref="Close"/>).
    /// </summary>
    public Task<bool> ShowAsync(Control page, IReadOnlyList<GuideStep> steps)
    {
        Finish(seen: false);
        var finished = _finished = new TaskCompletionSource<bool>();

        // What isn't on the page (what is owed, when there are no debts) has nothing to be explained by.
        var present = steps.Where(s => Find(page, s.Target) is { } part && HasSize(part)).ToList();
        _page = page;
        _steps = present.Count > 0 ? present : steps;
        _index = 0;
        _placed = null;
        _scrolledFrom.AddRange(page.GetVisualDescendants().OfType<ScrollViewer>().Select(v => (v, v.Offset)));
        IsVisible = true;
        LayoutUpdated += OnLayoutUpdated;
        TopLevel.GetTopLevel(this)?.UpdateLayout();
        FitCard();
        ShowStep();
        Focus();
        return finished.Task;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => Place();

    /// <summary>The element on a page marked with a guide key, if it is there.</summary>
    public static Control? Find(Control page, string key)
    {
        // A part can be marked twice, once for a wide window and once for a phone: the one on screen.
        var marked = page.GetVisualDescendants().OfType<Control>().Where(c => Guide.GetKey(c) == key).ToList();
        return marked.FirstOrDefault(c => c.IsEffectivelyVisible) ?? marked.FirstOrDefault();
    }

    private void ShowStep()
    {
        var step = _steps[_index];
        _counter.Text = Loc.F("{0} of {1}", _index + 1, _steps.Count);
        _title.Text = Loc.T(step.Title);
        _body.Text = Loc.T(step.BodyFor(IsTouch));
        _back.IsVisible = _index > 0;
        _next.Content = Loc.T(_index == _steps.Count - 1 ? "Done" : "Next");
        _skip.Content = Loc.T("Skip");
        _back.Content = Loc.T("Back");
        Reveal();
    }

    /// <summary>
    /// Scrolls the step's part into sight. One the card has no room beside goes to the top of its
    /// scroller: often there is room under it then, and if not, its beginning is what stays lit.
    /// </summary>
    private void Reveal()
    {
        if (!IsShowing || _page is null || _steps.Count == 0)
        {
            return;
        }

        var root = TopLevel.GetTopLevel(this);
        if (Find(_page, _steps[_index].Target) is { } target && HasSize(target))
        {
            target.BringIntoView();
            root?.UpdateLayout();
            if (!Work(target).Fits && target.FindAncestorOfType<ScrollViewer>() is { } scroller
                && target.TranslatePoint(default, scroller) is { } at)
            {
                scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, scroller.Offset.Y + at.Y - HolePadding));
                root?.UpdateLayout();

                // With the card at the top of the screen, the part's beginning comes down to just under it.
                if (Work(target) is { Fits: false, Hole: { } hole } && BoxOf(target) is { } part && hole.Y > part.Y)
                {
                    scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, scroller.Offset.Y - (hole.Y - part.Y + HolePadding)));
                    root?.UpdateLayout();
                }
            }
        }

        Place();
    }

    /// <summary>Where the card and the light go for a part as it is on screen now.</summary>
    private GuidePlace Work(Control? target)
    {
        var card = _card.Bounds.Size;
        return GuideLayout.Place(target is null ? null : InSight(target), card.Width, card.Height, Bounds.Width, Bounds.Height);
    }

    /// <summary>What of a part can be seen: not what its scrollers, or the page's own edge, hide.</summary>
    private GuideBox? InSight(Control target)
    {
        if (!HasSize(target) || BoxOf(target) is not { } box)
        {
            return null;
        }

        box = new GuideBox(box.X - HolePadding, box.Y - HolePadding, box.Width + 2 * HolePadding, box.Height + 2 * HolePadding);
        foreach (var around in target.GetVisualAncestors().OfType<Control>().TakeWhile(a => a != _page).OfType<ScrollViewer>())
        {
            if (BoxOf(around) is { } view)
            {
                // The ring may stand a little outside a scroller, as it does around anything else.
                box = box.Intersect(new GuideBox(view.X - HolePadding, view.Y - HolePadding, view.Width + 2 * HolePadding, view.Height + 2 * HolePadding));
            }
        }

        if (_page is not null && BoxOf(_page) is { } page)
        {
            box = box.Intersect(page);
        }

        return box.Width > 2 * HolePadding && box.Height > 2 * HolePadding ? box : null;
    }

    private GuideBox? BoxOf(Control control) =>
        control.TranslatePoint(default, this) is { } at ? new GuideBox(at.X, at.Y, control.Bounds.Width, control.Bounds.Height) : null;

    private static bool HasSize(Control control) =>
        control.IsEffectivelyVisible && control.Bounds.Width > 4 && control.Bounds.Height > 4;

    // Runs after every layout while the guide shows, so the light follows whatever moves the part: a
    // window resized, a phone turned, a scroll, figures that come in late. It writes only what changed.
    private void Place()
    {
        if (!IsShowing || _page is null || _steps.Count == 0 || Bounds.Width <= 0 || _card.Bounds.Height <= 0)
        {
            return;
        }

        var place = Work(Find(_page, _steps[_index].Target));
        if (_placed == (place, Bounds.Size))
        {
            return;
        }

        _placed = (place, Bounds.Size);
        var whole = new RectangleGeometry(new Rect(Bounds.Size));
        if (place.Hole is { } hole)
        {
            _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, whole, new RectangleGeometry(new Rect(hole.X, hole.Y, hole.Width, hole.Height), 12, 12));
            _ring.Width = hole.Width;
            _ring.Height = hole.Height;
            Canvas.SetLeft(_ring, hole.X);
            Canvas.SetTop(_ring, hole.Y);
        }
        else
        {
            _dim.Data = whole;
        }

        _ring.IsVisible = place.Hole is not null;
        Canvas.SetLeft(_card, place.CardX);
        Canvas.SetTop(_card, place.CardY);
    }

    private void FitCard() => _card.Width = GuideLayout.CardWidth(Bounds.Width);

    private void Next()
    {
        if (_index < _steps.Count - 1)
        {
            _index++;
            ShowStep();
        }
        else
        {
            Finish(seen: true);
        }
    }

    private void Back()
    {
        if (_index > 0)
        {
            _index--;
            ShowStep();
        }
    }

    /// <summary>Ends the guide where it is: as Skip does, or not <paramref name="seen"/>, so it comes again on the next visit.</summary>
    public void Close(bool seen = true) => Finish(seen);

    private void Finish(bool seen)
    {
        LayoutUpdated -= OnLayoutUpdated;
        IsVisible = false;

        // The guide scrolled the page to show each part; it ends where the user began.
        foreach (var (viewer, offset) in _scrolledFrom)
        {
            viewer.Offset = offset;
        }

        _scrolledFrom.Clear();
        _page = null;
        _finished?.TrySetResult(seen);
        _finished = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Enter or Key.Right:
                Next();
                e.Handled = true;
                break;
            // The guide itself has the focus when it opens; from there Tab would go on to the page.
            case Key.Tab when ReferenceEquals(e.Source, this):
                _next.Focus(NavigationMethod.Tab);
                e.Handled = true;
                break;
            case Key.Left:
                Back();
                e.Handled = true;
                break;
            case Key.Escape:
                Finish(seen: true);
                e.Handled = true;
                break;
        }
    }
}
