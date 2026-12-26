using Hermes.Core;
using Xunit;

namespace Hermes.Tests;

public class ReactionChoicesTests
{
    [Fact]
    public void WithoutRecentsTheRowHasTheExtras()
    {
        Assert.Equal(["😂", "😍", "🙏", "🔥", "🎉"], ReactionChoices.RecentsFrom([]));
    }

    [Fact]
    public void RecentsComeFirstAndAreToppedUpToFive()
    {
        Assert.Equal(["🥹", "😂", "😍", "🙏", "🔥"], ReactionChoices.RecentsFrom(["🥹"]));
        Assert.Equal(["🔥", "🥹", "😂", "😍", "🙏"], ReactionChoices.RecentsFrom(["🔥", "🥹"]));
    }

    [Fact]
    public void MessengersOwnStayOutOfTheSecondRow()
    {
        Assert.DoesNotContain(ReactionChoices.Standard[0], ReactionChoices.RecentsFrom([ReactionChoices.Standard[0], "👍"]));
    }

    [Fact]
    public void TheLastUsedGoesFirstOnce()
    {
        Assert.Equal(["🥹", "🔥", "😂"], ReactionChoices.Noted(["🔥", "🥹", "😂"], "🥹"));
        Assert.Equal(5, ReactionChoices.Noted(["1", "2", "3", "4", "5"], "6").Count);
    }

    [Fact]
    public void TheHeartIsMessengersOwn()
    {
        // ❤️ with the variation selector, as the reactions have always been sent.
        Assert.Equal("\u2764\uFE0F", ReactionChoices.Standard[0]);
    }
}
