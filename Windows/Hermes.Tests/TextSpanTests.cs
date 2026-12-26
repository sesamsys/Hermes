using Hermes.Core;
using Hermes.ViewModels;
using Xunit;

namespace Hermes.Tests;

public class TextSpanTests
{
    private static Mention Tag(int offset, int length) => new() { Offset = offset, Length = length, UserId = "1" };

    [Fact]
    public void PlainTextIsOneSpan()
    {
        var spans = TextSpan.Split("hello there", null);

        Assert.Equal([new TextSpan("hello there", false)], spans);
    }

    [Fact]
    public void EmptyTextIsOneEmptySpan()
    {
        Assert.Equal([new TextSpan("", false)], TextSpan.Split("", null));
    }

    [Fact]
    public void TagsAreCutOut()
    {
        var spans = TextSpan.Split("hi @Anna and bye", [Tag(3, 5)]);

        Assert.Equal(
            [new TextSpan("hi ", false), new TextSpan("@Anna", true), new TextSpan(" and bye", false)],
            spans);
    }

    [Fact]
    public void TagsAtTheStartAndEndLeaveNoEmptySpans()
    {
        var spans = TextSpan.Split("@Anna @Bo", [Tag(0, 5), Tag(6, 3)]);

        Assert.Equal(
            [new TextSpan("@Anna", true), new TextSpan(" ", false), new TextSpan("@Bo", true)],
            spans);
    }

    [Fact]
    public void TagsOutOfRangeAreIgnored()
    {
        var spans = TextSpan.Split("short", [Tag(3, 10), Tag(-1, 2), Tag(1, 0)]);

        Assert.Equal([new TextSpan("short", false)], spans);
    }

    [Fact]
    public void OverlappingTagsKeepTheFirst()
    {
        var spans = TextSpan.Split("@Anna Berg", [Tag(0, 5), Tag(3, 6)]);

        Assert.Equal([new TextSpan("@Anna", true), new TextSpan(" Berg", false)], spans);
    }

    [Fact]
    public void TagsAreFoundInAnyOrder()
    {
        var spans = TextSpan.Split("@A @B", [Tag(3, 2), Tag(0, 2)]);

        Assert.Equal(
            [new TextSpan("@A", true), new TextSpan(" ", false), new TextSpan("@B", true)],
            spans);
    }

    [Fact]
    public void LinksBecomeTheirOwnSpans()
    {
        var spans = TextSpan.Split("see https://example.com/page now", null);

        Assert.Equal(3, spans.Count);
        Assert.Equal("see ", spans[0].Text);
        Assert.Equal(new Uri("https://example.com/page"), spans[1].Link);
        Assert.Equal(" now", spans[2].Text);
        Assert.All(spans, s => Assert.False(s.IsTag));
    }

    [Fact]
    public void TheSpansAlwaysAddUpToTheText()
    {
        const string text = "a @Anna b https://example.com c @Bo";

        var spans = TextSpan.Split(text, [Tag(2, 5), Tag(30, 3)]);

        Assert.Equal(text, string.Concat(spans.Select(s => s.Text)));
    }
}
