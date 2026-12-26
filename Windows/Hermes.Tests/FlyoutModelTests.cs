using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Xunit;

namespace Hermes.Tests;

public class FlyoutModelTests
{
    private static Participant Person(string id, string name) => new() { Id = id, Name = name };

    [Theory]
    [InlineData(1, "1 person")]
    [InlineData(2, "2 people")]
    [InlineData(10, "10 people")]
    public void MembersAreCounted(int count, string expected)
    {
        Assert.Equal(expected, MembersFlyoutModel.CountOf(count));
    }

    [Fact]
    public void MembersFlyoutListsEveryoneAndMarksYou()
    {
        var model = new MembersFlyoutModel();

        model.Show("Friends", [Person("1", "Anna"), Person("2", "Me")], p => p.Id == "2");

        Assert.Equal("Friends", model.Title);
        Assert.Equal("2 people", model.CountText);
        Assert.Equal(["Anna", "Me (you)"], model.Items.Select(m => m.Label));
        Assert.Equal([false, true], model.Items.Select(m => m.IsYou));
        Assert.Equal("Message Anna", model.Items[0].Tooltip);
        Assert.Null(model.Items[1].Tooltip);
    }

    [Fact]
    public void ShowingAgainReplacesTheMembers()
    {
        var model = new MembersFlyoutModel();
        model.Show("A", [Person("1", "Anna")], _ => false);

        model.Show("B", [Person("2", "Bo"), Person("3", "Cy")], _ => false);

        Assert.Equal(2, model.Items.Count);
        Assert.Equal("B", model.Title);
    }

    [Fact]
    public void PinsFlyoutShowsALineWhenThereAreNoPins()
    {
        var model = new PinsFlyoutModel();

        model.Show([]);

        Assert.Equal(Visibility.Visible, model.EmptyVisibility);
        Assert.Equal(Visibility.Collapsed, model.ListVisibility);
    }
}