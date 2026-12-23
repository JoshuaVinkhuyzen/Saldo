using Saldo.Presentation.Services;

namespace Saldo.Presentation.Tests;

/// <summary>A guide's card stays on the screen and off what it explains, whatever the window's shape.</summary>
public class GuideLayoutTests
{
    private const double CardHeight = 200;

    public static TheoryData<double, double> Screens => new()
    {
        { 320, 568 }, { 360, 640 }, { 390, 800 }, { 640, 360 }, { 844, 390 }, { 700, 560 }, { 900, 640 }, { 1280, 480 }, { 1280, 800 }, { 1920, 1080 },
    };

    [Theory]
    [MemberData(nameof(Screens))]
    public void TheCard_IsOnTheScreen_AndOffWhatIsLit(double width, double height)
    {
        var card = GuideLayout.CardWidth(width);
        for (var x = 0.0; x < 1; x += 0.2)
        {
            for (var y = 0.0; y < 1; y += 0.1)
            {
                for (var w = 0.1; x + w <= 1.001; w += 0.2)
                {
                    for (var h = 0.05; y + h <= 1.001; h += 0.1)
                    {
                        var target = new GuideBox(x * width, y * height, w * width, h * height);
                        var place = GuideLayout.Place(target, card, CardHeight, width, height);
                        var box = new GuideBox(place.CardX, place.CardY, card, CardHeight);
                        var lit = place.Hole!.Value;

                        Assert.True(box.X >= 0 && box.Y >= 0 && box.Right <= width && box.Bottom <= height, $"{target}: card at {box}");

                        // Only a small part in the very middle of a low window leaves the card nowhere to go.
                        const double Gap = GuideLayout.Gap;
                        var nowhere = target.Y >= height - CardHeight - 2 * Gap && target.Bottom <= CardHeight + 2 * Gap
                            && target.X >= width - card - 2 * Gap && target.Right <= card + 2 * Gap;
                        Assert.True(nowhere || box.Intersect(lit).Area == 0, $"{target}: card {box} covers {lit}");
                        Assert.Equal(lit.Area, lit.Intersect(target).Area, 3);
                        if (place.Fits)
                        {
                            Assert.Equal(target, lit);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void ANarrowPhone_GetsANarrowerCard()
    {
        Assert.Equal(332, GuideLayout.CardWidth(360));
        Assert.Equal(360, GuideLayout.CardWidth(1280));
    }

    [Fact]
    public void NothingToPointAt_PutsTheCardInTheMiddle()
    {
        var place = GuideLayout.Place(null, 360, CardHeight, 1280, 800);

        Assert.Null(place.Hole);
        Assert.Equal((460, 300), (place.CardX, place.CardY));
    }

    [Fact]
    public void OnATouchScreen_NoStepSpeaksOfAMouseOrAKeyboard()
    {
        foreach (var step in Guides.Pages.Values.SelectMany(p => p))
        {
            var said = step.BodyFor(touch: true);
            foreach (var word in new[] { "hover", "click", "backspace" })
            {
                Assert.DoesNotContain(word, said, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
