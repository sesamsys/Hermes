using Hermes.Core;
using Hermes.Tests.Support;
using Hermes.ViewModels;
using Xunit;
using static Hermes.Tests.Support.Chats;

namespace Hermes.Tests;

public class OpenChatTests
{
    private readonly FakeCore _core = new();
    private readonly ChatStore _store;

    public OpenChatTests() => _store = new ChatStore(_core);

    private static ChatMessage Message(string id, long timestamp, string text = "hi", string sender = "2", string thread = "t1") =>
        new() { Id = id, ThreadId = thread, SenderId = sender, Text = text, Timestamp = timestamp, Status = "sent" };

    private async Task<ConversationItem> OpenChat(Conversation conversation, params ChatMessage[] stored)
    {
        _core.Raise(CoreEvent.Thread, conversation);
        _core.Answer(CoreMethod.MessagesList, new MessagesPage { Messages = [.. stored] });
        var item = _store.Find(conversation.Id)!;
        await _store.Open(item);
        return item;
    }

    [Fact]
    public async Task OpeningAChatLoadsItsStoredMessagesOldestFirst()
    {
        var item = await OpenChat(Chat("t1", 100), Message("m2", 200), Message("m1", 100), Message("m3", 300));

        Assert.Same(item, _store.OpenChat);
        Assert.Equal(["m1", "m2", "m3"], _store.Messages.Select(m => m.Id));
        Assert.Equal(1, _core.Count(CoreMethod.MessagesList));
    }

    [Fact]
    public async Task OpeningTheSameChatAgainDoesNotReload()
    {
        var item = await OpenChat(Chat("t1", 100), Message("m1", 100));

        await _store.Open(item);

        Assert.Equal(1, _core.Count(CoreMethod.MessagesList));
    }

    [Fact]
    public async Task OpeningAChatReadsIt()
    {
        await OpenChat(Chat("t1", 100, unread: 2), Message("m1", 100));

        Assert.True(_core.Count(CoreMethod.ThreadsMarkRead) >= 1);
    }

    [Fact]
    public async Task OpeningAnotherChatReplacesTheMessages()
    {
        await OpenChat(Chat("t1", 100), Message("m1", 100));

        await OpenChat(Chat("t2", 200), Message("x1", 100, thread: "t2"));

        Assert.Equal(["x1"], _store.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task AFailedLoadShowsAnError()
    {
        _core.Raise(CoreEvent.Thread, Chat("t1", 100));
        _core.Fail(CoreMethod.MessagesList, "no connection");

        await _store.Open(_store.Find("t1"));

        Assert.Contains("no connection", _store.Error);
    }

    [Fact]
    public async Task ALiveMessageJoinsTheOpenChatInOrder()
    {
        await OpenChat(Chat("t1", 100), Message("m1", 100), Message("m3", 300));

        _core.Raise(CoreEvent.Message, Message("m2", 200));

        Assert.Equal(["m1", "m2", "m3"], _store.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task AMessageForAnotherChatIsNotShown()
    {
        await OpenChat(Chat("t1", 100), Message("m1", 100));
        _core.Raise(CoreEvent.Thread, Chat("t2", 50));

        _core.Raise(CoreEvent.Message, Message("x1", 200, thread: "t2"));

        Assert.Equal(["m1"], _store.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task ARemovedMessageLeavesTheChat()
    {
        await OpenChat(Chat("t1", 100), Message("m1", 100), Message("m2", 200));

        _core.Raise(CoreEvent.MessageRemoved, new MessageRemovedEvent { ThreadId = "t1", MessageId = "m1" });

        Assert.Equal(["m2"], _store.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task SendingAsksTheCoreWithTheChatAndText()
    {
        await OpenChat(Chat("t1", 100));

        await _store.Send("hello");

        var (method, parameters) = Assert.Single(_core.Requests, r => r.Method == CoreMethod.MessagesSend);
        Assert.Equal(CoreMethod.MessagesSend, method);
        Assert.Contains("\"threadID\":\"t1\"", parameters);
        Assert.Contains("\"text\":\"hello\"", parameters);
    }

    [Fact]
    public async Task BlankTextIsNotSent()
    {
        await OpenChat(Chat("t1", 100));

        await _store.Send("   ");

        Assert.Equal(0, _core.Count(CoreMethod.MessagesSend));
    }

    [Fact]
    public async Task AFailedSendShowsAnError()
    {
        await OpenChat(Chat("t1", 100));
        _core.Fail(CoreMethod.MessagesSend, "rate limited");

        await _store.Send("hello");

        Assert.Contains("rate limited", _store.Error);
    }

    [Fact]
    public async Task ATypingEventShowsInTheOpenChat()
    {
        await OpenChat(Chat("t1", 100));

        _core.Raise(CoreEvent.Typing, new TypingEvent { ThreadId = "t1", SenderId = "2", IsTyping = true });
        Assert.Equal("Typing…", _store.TypingText);

        _core.Raise(CoreEvent.Typing, new TypingEvent { ThreadId = "t1", SenderId = "2", IsTyping = false });
        Assert.Equal("", _store.TypingText);
    }

    [Fact]
    public async Task TypingInAnotherChatIsIgnored()
    {
        await OpenChat(Chat("t1", 100));

        _core.Raise(CoreEvent.Typing, new TypingEvent { ThreadId = "other", SenderId = "2", IsTyping = true });

        Assert.Equal("", _store.TypingText);
    }

    [Fact]
    public async Task GroupTypingNamesTheFirstNames()
    {
        var group = Chat("t1", 100, group: true);
        group.Participants = [new Participant { Id = "2", Name = "Anna Berg" }, new Participant { Id = "3", Name = "Bo Lund" }];
        await OpenChat(group);

        _core.Raise(CoreEvent.Typing, new TypingEvent { ThreadId = "t1", SenderId = "2", IsTyping = true });
        Assert.Equal("Anna is typing…", _store.TypingText);

        _core.Raise(CoreEvent.Typing, new TypingEvent { ThreadId = "t1", SenderId = "3", IsTyping = true });
        Assert.Equal("Anna, Bo are typing…", _store.TypingText);
    }

    [Fact]
    public async Task ASentMessageKeepsItsLastStatusTextToFadeOutWith()
    {
        await OpenChat(Chat("t1", 100));
        var echo = Message("pending:1", 500, sender: "me");
        echo.Status = "pending";
        _core.Raise(CoreEvent.Message, echo);
        var item = Assert.Single(_store.Messages);
        Assert.Equal("Sending…", item.Status);
        Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, item.StatusRowVisibility);

        _core.Raise(CoreEvent.PendingResolved, new PendingResolvedEvent { ThreadId = "t1", PendingId = "pending:1", MessageId = "m1" });

        // No longer sending, but the caption fading out still reads "Sending…".
        Assert.Equal("", item.Status);
        Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, item.StatusVisibility);
        Assert.Equal("Sending…", item.StatusText);
    }

    /// <summary>An encrypted chat with its backup unlocked, opened with its newest page (m3, m4).</summary>
    private async Task OpenEncryptedChat()
    {
        var chat = Chat("t1", 400);
        chat.IsEncrypted = true;
        _core.Answer(CoreMethod.HistoryStatus, new HistoryStatus { Ready = true });
        _core.Answer(CoreMethod.ThreadsList, new[] { chat });
        _core.Raise(CoreEvent.State, State(ConnectionState.Connected));
        _core.Answer(CoreMethod.MessagesList, new MessagesPage { Messages = [Message("m3", 300), Message("m4", 400)], HasMore = true });
        await _store.Open(_store.Find("t1"));
    }

    [Fact]
    public async Task AnEncryptedChatShowsWhatItRestoredBeforeAskingTheBackupAgain()
    {
        // Reopened after loading earlier messages: those are stored, and the backup's place is
        // already before them. Asking the backup first skipped them.
        await OpenEncryptedChat();
        _core.Answer(CoreMethod.MessagesList, new MessagesPage { Messages = [Message("m1", 100), Message("m2", 200)], HasMore = false });

        Assert.True(await _store.LoadOlder());

        Assert.Equal(["m1", "m2", "m3", "m4"], _store.Messages.Select(m => m.Id));
        Assert.Equal(0, _core.Count(CoreMethod.HistoryOlder));
    }

    [Fact]
    public async Task AnOldBackupMessageSentAgainOnOpeningDoesNotMoveWherePagingContinues()
    {
        // Opening reads the backup's newest page again; a message of it with reactions comes
        // back as a historyMessage, older than the page shown (m3, m4).
        await OpenEncryptedChat();
        _core.Raise(CoreEvent.HistoryMessage, Message("m0", 50));

        Assert.Equal(["m3", "m4"], _store.Messages.Select(m => m.Id));

        _core.Requests.Clear();
        _core.Answer(CoreMethod.MessagesList, new MessagesPage { Messages = [Message("m1", 100), Message("m2", 200)], HasMore = true });
        await _store.LoadOlder();

        var (_, parameters) = Assert.Single(_core.Requests, r => r.Method == CoreMethod.MessagesList);
        Assert.Contains("\"before\":300", parameters);
        Assert.Equal(["m1", "m2", "m3", "m4"], _store.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task AnEncryptedChatAsksTheBackupOnceNothingOlderIsStored()
    {
        await OpenEncryptedChat();
        _core.Answer(CoreMethod.MessagesList, new MessagesPage { Messages = [], HasMore = false });

        await _store.LoadOlder();

        Assert.Equal(1, _core.Count(CoreMethod.HistoryOlder));
    }

    [Fact]
    public async Task ClosingTheChatClearsItsMessages()
    {
        await OpenChat(Chat("t1", 100), Message("m1", 100));

        await _store.Open(null);

        Assert.Null(_store.OpenChat);
        Assert.Empty(_store.Messages);
    }
}