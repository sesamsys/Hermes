using Hermes.Core;
using Hermes.Tests.Support;
using Hermes.ViewModels;
using Xunit;
using static Hermes.Tests.Support.Chats;

namespace Hermes.Tests;

public class ChatListTests
{
    private readonly FakeCore _core = new();
    private readonly ChatStore _store;

    public ChatListTests() => _store = new ChatStore(_core);

    private static string[] Ids(IEnumerable<ConversationItem> items) => items.Select(i => i.Id).ToArray();

    [Fact]
    public void ChatsAreListedNewestFirst()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Raise(CoreEvent.Thread, Chat("b", 300));
        _core.Raise(CoreEvent.Thread, Chat("c", 200));

        Assert.Equal(["b", "c", "a"], Ids(_store.Conversations));
        Assert.Equal(["b", "c", "a"], Ids(_store.Shown));
    }

    [Fact]
    public void ANewerMessageMovesTheChatToTheTop()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Raise(CoreEvent.Thread, Chat("b", 200));

        _core.Raise(CoreEvent.Thread, Chat("a", 300));

        Assert.Equal(["a", "b"], Ids(_store.Shown));
        Assert.Equal(2, _store.Conversations.Count);
    }

    [Fact]
    public void AnUpdateKeepsTheSameItem()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100, "Old"));
        var item = _store.Find("a");

        _core.Raise(CoreEvent.Thread, Chat("a", 100, "New"));

        Assert.Same(item, _store.Find("a"));
        Assert.Equal("New", item!.Name);
    }

    [Fact]
    public void MessageRequestsStayOutOfTheChatList()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Raise(CoreEvent.Thread, Chat("r", 200, request: RequestTabs.MayKnow));

        Assert.Equal(["a"], Ids(_store.Conversations));
        Assert.Equal(["a"], Ids(_store.Shown));
        Assert.NotNull(_store.FindAny("r"));
        Assert.Null(_store.Find("r"));
    }

    [Fact]
    public void AcceptedRequestKeepsItsItemAndJoinsTheList()
    {
        _core.Raise(CoreEvent.Thread, Chat("r", 200, request: RequestTabs.MayKnow));
        var item = _store.FindAny("r");

        _core.Raise(CoreEvent.Thread, Chat("r", 200));

        Assert.Same(item, _store.Find("r"));
        Assert.Equal(["r"], Ids(_store.Shown));
    }

    [Fact]
    public void FiltersChooseWhatIsShown()
    {
        _core.Raise(CoreEvent.Thread, Chat("direct", 400));
        _core.Raise(CoreEvent.Thread, Chat("group", 300, group: true));
        _core.Raise(CoreEvent.Thread, Chat("unread", 200, unread: 2));

        _store.Filter = ChatFilter.Groups;
        Assert.Equal(["group"], Ids(_store.Shown));

        _store.Filter = ChatFilter.Messages;
        Assert.Equal(["direct", "unread"], Ids(_store.Shown));

        _store.Filter = ChatFilter.Unread;
        Assert.Equal(["unread"], Ids(_store.Shown));

        _store.Filter = ChatFilter.All;
        Assert.Equal(["direct", "group", "unread"], Ids(_store.Shown));
    }

    [Fact]
    public void RequestFilterShowsTheSelectedTabAndAsksTheCore()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Raise(CoreEvent.Thread, Chat("know", 200, request: RequestTabs.MayKnow));
        _core.Raise(CoreEvent.Thread, Chat("spam", 300, request: RequestTabs.Spam));

        _store.Filter = ChatFilter.Requests;
        Assert.Equal(["know"], Ids(_store.Shown));

        _store.RequestTab = RequestTabs.Spam;
        Assert.Equal(["spam"], Ids(_store.Shown));
        Assert.True(_core.Count(CoreMethod.RequestsLoad) >= 1);
    }

    [Fact]
    public void ARemovedChatLeavesTheList()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Raise(CoreEvent.Thread, Chat("b", 200));

        _core.Raise(CoreEvent.ThreadRemoved, new ThreadRemovedEvent { ThreadId = "a" });

        Assert.Equal(["b"], Ids(_store.Shown));
        Assert.Null(_store.Find("a"));
    }

    [Fact]
    public void FindChatsMatchesNamesIgnoringCase()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100, "Anna Berg"));
        _core.Raise(CoreEvent.Thread, Chat("b", 200, "Carl"));

        Assert.Equal(["a"], Ids(_store.FindChats("anna")));
    }

    [Fact]
    public void ChatsLoadOnceWhenTheCoreReportsAState()
    {
        _core.Answer(CoreMethod.ThreadsList, new[] { Chat("a", 100), Chat("b", 200) });

        _core.Raise(CoreEvent.State, State(ConnectionState.Connecting));
        _core.Raise(CoreEvent.State, State(ConnectionState.Connected));

        Assert.Equal(1, _core.Count(CoreMethod.ThreadsList));
        Assert.Equal(["b", "a"], Ids(_store.Shown));
    }

    [Fact]
    public void AFailedLoadShowsAnErrorAndIsRetriedOnTheNextState()
    {
        _core.Fail(CoreMethod.ThreadsList, "offline");
        _core.Raise(CoreEvent.State, State(ConnectionState.Connecting));
        Assert.Contains("offline", _store.Error);

        _core.Answer(CoreMethod.ThreadsList, new[] { Chat("a", 100) });
        _core.Raise(CoreEvent.State, State(ConnectionState.Connected));

        Assert.Equal(2, _core.Count(CoreMethod.ThreadsList));
        Assert.Equal(["a"], Ids(_store.Shown));
    }

    [Fact]
    public void SigningOutClearsTheList()
    {
        _core.Raise(CoreEvent.Thread, Chat("a", 100));

        _core.Raise(CoreEvent.State, State(ConnectionState.LoggedOut));

        Assert.Empty(_store.Shown);
        Assert.Empty(_store.Conversations);
    }

    [Fact]
    public async Task LoggingOutAsksTheCoreAndForgetsTheAccount()
    {
        _core.Raise(CoreEvent.State, State(ConnectionState.Connected, new Account { Id = "1", Name = "Me" }));
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        Assert.NotNull(_store.Account);

        Assert.True(await _store.Logout());

        Assert.Equal(1, _core.Count(CoreMethod.Logout));
        Assert.Equal(ConnectionState.LoggedOut, _store.State);
        Assert.Null(_store.Account);
        Assert.Empty(_store.Shown);
        Assert.Empty(_store.Conversations);
    }

    [Fact]
    public async Task ALogoutTheCoreCouldNotDoKeepsTheChats()
    {
        _core.Raise(CoreEvent.State, State(ConnectionState.Connected));
        _core.Raise(CoreEvent.Thread, Chat("a", 100));
        _core.Fail(CoreMethod.Logout, "The core isn't running.");

        Assert.False(await _store.Logout());

        Assert.Equal(ConnectionState.Connected, _store.State);
        Assert.Equal(["a"], Ids(_store.Shown));
        Assert.Contains("isn't running", _store.Error);
    }

    [Theory]
    [InlineData(ConnectionState.Connecting, "Connecting…")]
    [InlineData(ConnectionState.Disconnected, "Waiting for network…")]
    [InlineData(ConnectionState.Connected, "")]
    public void StatusTextFollowsTheConnection(string state, string expected)
    {
        _core.Raise(CoreEvent.State, State(state));

        Assert.Equal(expected, _store.StatusText);
    }

    [Fact]
    public async Task AVoiceMessageIsSentAsOneFileWithItsLength()
    {
        await _store.SendVoice("t1", @"C:\out\1\Voice message.m4a", TimeSpan.FromMilliseconds(4200));

        var (method, parameters) = Assert.Single(_core.Requests);
        Assert.Equal(CoreMethod.MessagesSendMedia, method);
        using var json = System.Text.Json.JsonDocument.Parse(parameters);
        Assert.Equal("t1", json.RootElement.GetProperty("threadID").GetString());
        Assert.Equal(@"C:\out\1\Voice message.m4a", Assert.Single(json.RootElement.GetProperty("paths").EnumerateArray()).GetString());
        Assert.Equal(4200, json.RootElement.GetProperty("voice").GetProperty("durationMs").GetInt32());
    }

    [Fact]
    public async Task AVoiceMessageTheCoreRefusedShowsAnError()
    {
        _core.Fail(CoreMethod.MessagesSendMedia, "a voice message is one audio file");

        await _store.SendVoice("t1", "x.m4a", TimeSpan.FromSeconds(3));

        Assert.Contains("voice message", _store.Error);
    }

    [Fact]
    public async Task SendToReportsWhetherTheCoreTookIt()
    {
        Assert.True(await _store.SendTo("t1", "hi"));

        _core.Fail(CoreMethod.MessagesSend, "no");
        Assert.False(await _store.SendTo("t1", "hi"));
    }
}
