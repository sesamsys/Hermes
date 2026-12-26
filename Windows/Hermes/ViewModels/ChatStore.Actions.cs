using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Pinned messages

    /// <summary>The open chat has pinned messages: the pin button by its name shows.</summary>
    public bool OpenChatHasPins => _open?.Conversation.PinnedMessageIds is { Count: > 0 };

    public async Task SetPinned(MessageItem message, bool pinned)
    {
        if (!message.CanAct || _open is not { } item)
        {
            return;
        }
        try
        {
            // The message and the chat come back with the pin as events.
            await _core.Call(CoreMethod.MessagesSetPinned, new { threadID = item.Id, messageID = message.Id, pinned });
            _core.Log($"Windows: {(pinned ? "pinned" : "unpinned")} {message.Id}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: {(pinned ? "pinning" : "unpinning")} {message.Id} failed: {e.Message}");
            Error = $"Couldn't {(pinned ? "pin" : "unpin")} the message: " + e.Message;
        }
    }

    /// <summary>The open chat's pinned messages, newest pin first, from the database (so old pins show too).</summary>
    public async Task<List<MessageItem>> PinnedMessages()
    {
        if (_open is not { } item)
        {
            return [];
        }
        try
        {
            var page = await _core.Call<MessagesPage>(CoreMethod.MessagesPinned, new { threadID = item.Id });
            return (page?.Messages ?? []).Select(m => new MessageItem(m, SenderName(m), Media, NameOf)).ToList();
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: listing pinned messages in {item.Id} failed: {e.Message}");
            return [];
        }
    }

    /// <summary>
    /// The message in the open chat's list, loading older pages until it's there (at most 30),
    /// or null if it couldn't be found (revealing a pinned message).
    /// </summary>
    public async Task<MessageItem?> Reveal(string messageId)
    {
        var item = _open;
        var stalled = 0;
        for (var pages = 0; item is not null && _open == item && pages <= 30 && stalled < 3; pages++)
        {
            if (Messages.FirstOrDefault(m => m.Id == messageId) is { } found)
            {
                return found;
            }
            if (!HasMoreMessages)
            {
                break;
            }
            var before = Messages.Count;
            await LoadOlder();
            if (Messages.Count == before)
            {
                // Encrypted history arrives as events a moment later (or a load was running).
                await Task.Delay(400);
                stalled = Messages.Count == before ? stalled + 1 : 0;
            }
        }
        return Messages.FirstOrDefault(m => m.Id == messageId);
    }

    // MARK: - Chat actions (the chat list's menu)

    private string? _keptUnread; // the open chat, marked unread: not read again until reopened

    /// <summary>Mark as Read / Mark as Unread (toggleRead on macOS). The core keeps "marked unread".</summary>
    public void ToggleRead(ConversationItem chat)
    {
        if (chat.IsUnread)
        {
            if (_keptUnread == chat.Id)
            {
                _keptUnread = null;
            }
            _core.Post(CoreMethod.ThreadsMarkRead, new { threadID = chat.Id });
        }
        else
        {
            if (_open == chat)
            {
                _keptUnread = chat.Id;
            }
            _core.Post(CoreMethod.ThreadsSetUnread, new { threadID = chat.Id, enabled = true });
        }
        _core.Log($"Windows: marked {chat.Id} {(chat.IsUnread ? "read" : "unread")}");
    }

    public void ToggleMute(ConversationItem chat)
    {
        _core.Post(CoreMethod.ThreadsMute, new { threadID = chat.Id, enabled = !chat.Conversation.IsMuted });
        _core.Log($"Windows: {(chat.Conversation.IsMuted ? "unmuted" : "muted")} {chat.Id}");
    }

    /// <summary>The chat on facebook.com (encrypted chats have their own path).</summary>
    public async Task<string> WebLink(ConversationItem chat)
    {
        try
        {
            var result = await _core.Call<PathResult>(CoreMethod.ThreadsBrowserPath, new { threadID = chat.Id });
            return "https://www.facebook.com" + (result?.Path is { Length: > 0 } path && path.StartsWith('/') ? path : "/messages/");
        }
        catch (CoreException)
        {
            return "https://www.facebook.com/messages/";
        }
    }

    /// <summary>Delete Chat, Leave Group, Block, Rename Group: errors are shown; the chat list follows the core's events.</summary>
    public Task<bool> DeleteChat(ConversationItem chat) => ChatAction(CoreMethod.ThreadsDelete, new { threadID = chat.Id }, $"deleting {chat.Id}");

    public Task<bool> LeaveGroup(ConversationItem chat) => ChatAction(CoreMethod.ThreadsLeave, new { threadID = chat.Id }, $"leaving {chat.Id}");

    /// <summary>A 1:1 chat's ID is the person's.</summary>
    public Task<bool> Block(ConversationItem chat) => ChatAction(CoreMethod.UsersBlock, new { userID = chat.Id }, $"blocking {chat.Id}");

    public Task<bool> RenameGroup(ConversationItem chat, string name) =>
        ChatAction(CoreMethod.ThreadsRename, new { threadID = chat.Id, text = name }, $"renaming {chat.Id}");

    private async Task<bool> ChatAction(string method, object parameters, string what)
    {
        try
        {
            await _core.Call(method, parameters);
            _core.Log($"Windows: {what} done");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: {what} failed: {e.Message}");
            Error = "That didn't work: " + e.Message;
            return false;
        }
    }
}
