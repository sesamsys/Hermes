using Hermes.Core;
using Hermes.ViewModels;
using Xunit;

namespace Hermes.Tests;

public class FormattingTests
{
    private static long Millis(DateTime local) => new DateTimeOffset(local).ToUnixTimeMilliseconds();

    [Fact]
    public void ListTimeIsEmptyWithoutAnActivity()
    {
        Assert.Equal("", Formatting.ListTime(0));
    }

    [Fact]
    public void ListTimeToday()
    {
        var now = DateTime.Now;

        Assert.Equal(now.ToString("t"), Formatting.ListTime(Millis(now)));
    }

    [Fact]
    public void ListTimeYesterday()
    {
        var yesterday = DateTime.Today.AddDays(-1).AddHours(12);

        Assert.Equal("Yesterday", Formatting.ListTime(Millis(yesterday)));
    }

    [Fact]
    public void ListTimeWithinTheWeekIsTheWeekday()
    {
        var threeDaysAgo = DateTime.Today.AddDays(-3).AddHours(12);

        Assert.Equal(threeDaysAgo.ToString("dddd"), Formatting.ListTime(Millis(threeDaysAgo)));
    }

    [Fact]
    public void ListTimeOlderIsTheDate()
    {
        var old = DateTime.Today.AddDays(-30).AddHours(12);

        Assert.Equal(old.ToString("d"), Formatting.ListTime(Millis(old)));
    }

    [Fact]
    public void MessageTimeLeavesOutTheDateForToday()
    {
        var now = DateTime.Now;
        var old = DateTime.Today.AddDays(-30).AddHours(12);

        Assert.Equal(now.ToString("t"), Formatting.MessageTime(Millis(now)));
        Assert.Equal(old.ToString("g"), Formatting.MessageTime(Millis(old)));
    }

    [Fact]
    public void SeenTimeNamesTodayAndYesterday()
    {
        var today = DateTime.Today.AddHours(1);
        var yesterday = DateTime.Today.AddDays(-1).AddHours(1);

        Assert.Equal("Today at " + today.ToString("t"), Formatting.SeenTime(Millis(today)));
        Assert.Equal("Yesterday at " + yesterday.ToString("t"), Formatting.SeenTime(Millis(yesterday)));
    }

    [Theory]
    [InlineData("image", null, null, "Photo")]
    [InlineData("gif", null, null, "GIF")]
    [InlineData("audio", null, null, "Voice Message")]
    [InlineData("file", null, null, "File")]
    [InlineData("file", "report.pdf", null, "report.pdf")]
    [InlineData("link", null, null, "Link")]
    [InlineData("link", null, "Cat video", "Cat video")]
    [InlineData("poll", null, null, "Poll")]
    [InlineData("something new", null, null, "Attachment")]
    public void AttachmentsAreLabeledByKind(string kind, string? filename, string? title, string expected)
    {
        var attachment = new Attachment { Kind = kind, Filename = filename, Title = title };

        Assert.Equal(expected, Formatting.AttachmentLabel(attachment));
    }
}
