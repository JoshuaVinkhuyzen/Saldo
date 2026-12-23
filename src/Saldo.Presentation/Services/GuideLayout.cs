namespace Saldo.Presentation.Services;

/// <summary>A rectangle on the screen, in device-independent pixels, without a UI framework's type.</summary>
public readonly record struct GuideBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    /// <summary>The part both share; empty (no width or no height) when they don't touch.</summary>
    public GuideBox Intersect(GuideBox other)
    {
        var x = Math.Max(X, other.X);
        var y = Math.Max(Y, other.Y);
        return new GuideBox(x, y, Math.Max(0, Math.Min(Right, other.Right) - x), Math.Max(0, Math.Min(Bottom, other.Bottom) - y));
    }
}

/// <summary>Where a guide's card goes, and what of the part it explains is lit.</summary>
/// <param name="Hole">What is lit and ringed; null when the step has nothing to point at.</param>
/// <param name="Fits">False when the card had no room beside the whole part, and only what it leaves clear is lit.</param>
public readonly record struct GuidePlace(GuideBox? Hole, double CardX, double CardY, bool Fits);

/// <summary>
/// Places a guide's card so that it never covers what it explains: below the part, above it, or to
/// its right or left. When the part leaves no room for the card (a whole table, on a phone), the
/// card goes to an edge of the screen and only the part it leaves clear is lit.
/// </summary>
public static class GuideLayout
{
    /// <summary>Between the card and what it explains, and between the card and the screen's edges.</summary>
    public const double Gap = 14;

    /// <summary>The card's width: 360, or what a narrow phone has.</summary>
    public static double CardWidth(double screenWidth) => Math.Max(0, Math.Min(360, screenWidth - 2 * Gap));

    /// <param name="target">What of the part is in sight; null when nothing is.</param>
    public static GuidePlace Place(GuideBox? target, double cardWidth, double cardHeight, double screenWidth, double screenHeight)
    {
        var right = screenWidth - cardWidth - Gap;
        var foot = screenHeight - cardHeight - Gap;
        double ClampX(double x) => Math.Clamp(x, Math.Min(Gap, right), Math.Max(Gap, right));
        double ClampY(double y) => Math.Clamp(y, Math.Min(Gap, foot), Math.Max(Gap, foot));

        if (target is not { } t)
        {
            return new GuidePlace(null, (screenWidth - cardWidth) / 2, (screenHeight - cardHeight) / 2, true);
        }

        if (t.Bottom + Gap <= foot)
        {
            return new GuidePlace(t, ClampX(t.X), t.Bottom + Gap, true);
        }

        if (t.Y - Gap - cardHeight >= Gap)
        {
            return new GuidePlace(t, ClampX(t.X), t.Y - Gap - cardHeight, true);
        }

        if (t.Right + Gap <= right)
        {
            return new GuidePlace(t, t.Right + Gap, ClampY(t.Y), true);
        }

        if (t.X - Gap - cardWidth >= Gap)
        {
            return new GuidePlace(t, t.X - Gap - cardWidth, ClampY(t.Y), true);
        }

        // No room beside it. The edge that leaves the most of it clear, but the foot as long as that
        // leaves a fair share: a part is best known by its top.
        (GuideBox Clear, double X, double Y)[] edges =
        [
            (t.Intersect(new GuideBox(0, 0, screenWidth, foot - Gap)), ClampX(t.X), foot),
            (t.Intersect(new GuideBox(0, 0, right - Gap, screenHeight)), right, ClampY(t.Y)),
            (t.Intersect(new GuideBox(0, Gap + cardHeight + Gap, screenWidth, screenHeight)), ClampX(t.X), Gap),
            (t.Intersect(new GuideBox(Gap + cardWidth + Gap, 0, screenWidth, screenHeight)), Gap, ClampY(t.Y)),
        ];
        var best = edges.MaxBy(e => e.Clear.Area);
        if (edges[0].Clear.Area >= best.Clear.Area * 0.6)
        {
            best = edges[0];
        }

        // A small part in the very middle of a window lower than two cards has no edge that clears it:
        // it is lit whole, with the card over some of it.
        return new GuidePlace(best.Clear.Area > 0 ? best.Clear : t, best.X, best.Y, false);
    }
}
