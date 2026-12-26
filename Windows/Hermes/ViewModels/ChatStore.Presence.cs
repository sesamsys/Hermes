using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Read pictures (readPositions on macOS)

    private void SetReadWatermark(ReadReceiptEvent receipt)
    {
        var item = _conversations.GetValueOrDefault(receipt.ThreadId) ?? _requests.GetValueOrDefault(receipt.ThreadId);
        if (item?.Conversation.Participants.FirstOrDefault(p => p.Id == receipt.ReaderId) is not { } reader)
        {
            return;
        }
        reader.ReadWatermark = receipt.Timestamp;
        if (item == _open)
        {
            UpdateReaders();
        }
    }

    /// <summary>
    /// Puts each other person's picture under the last loaded message they've seen (by their
    /// read watermark). Not one they sent themselves: that says nothing (and someone who wrote
    /// last has read everything before). Your last message says "Sent" until someone has seen it.
    /// </summary>
    private void UpdateReaders()
    {
        if (_open is not { } chat)
        {
            return;
        }
        var candidates = Messages.Where(m => !m.IsSystem && m.Message.Status is not ("pending" or "failed") &&
                                             !m.Id.StartsWith("pending:", StringComparison.Ordinal)).ToList();
        var positions = new Dictionary<MessageItem, List<Participant>>();
        foreach (var person in chat.Conversation.Participants)
        {
            if (person.Id == Account?.Id)
            {
                continue;
            }
            // Sending a message means having read everything up to it, even when the read
            // watermark (stale, or not synced yet) is older.
            var ownLast = candidates.LastOrDefault(m => m.Message.SenderId == person.Id)?.Timestamp ?? 0;
            var watermark = Math.Max(person.ReadWatermark, ownLast);
            if (watermark <= 0)
            {
                continue;
            }
            // The last message at or before the watermark (the messages are in time order).
            int low = 0, high = candidates.Count;
            while (low < high)
            {
                var mid = (low + high) / 2;
                if (candidates[mid].Timestamp <= watermark)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }
            if (low == 0 || candidates[low - 1].Message.SenderId == person.Id)
            {
                continue;
            }
            if (!positions.TryGetValue(candidates[low - 1], out var readers))
            {
                positions[candidates[low - 1]] = readers = [];
            }
            readers.Add(person);
        }
        var last = Messages.LastOrDefault(m => !m.IsSystem);
        var lastIsSent = last is { IsFromMe: true } && last == Messages.LastOrDefault() &&
                         last.Message.Status is not ("pending" or "failed") && !last.Id.StartsWith("pending:", StringComparison.Ordinal);
        foreach (var message in Messages)
        {
            var readers = positions.GetValueOrDefault(message) ?? [];
            message.SetReaders(readers, showSent: lastIsSent && message == last && readers.Count == 0);
        }
    }

    /// <summary>Someone's name in the open chat; "You" for you.</summary>
    public string NameOf(string userId)
    {
        if (userId == Account?.Id)
        {
            return "You";
        }
        var name = _open?.Conversation.Participants.FirstOrDefault(p => p.Id == userId)?.Name;
        return name is { Length: > 0 } ? name : "Someone";
    }

    private string SenderName(ChatMessage message)
    {
        if (message.IsFromMe || message.IsSystem || _open is not { Conversation.IsGroup: true } item)
        {
            return "";
        }
        return item.Conversation.Participants.FirstOrDefault(p => p.Id == message.SenderId)?.Name ?? "";
    }

    private void SetTyping(TypingEvent typing)
    {
        if (typing.ThreadId != _open?.Id || typing.SenderId == Account?.Id)
        {
            return;
        }
        if (!typing.IsTyping)
        {
            ClearTyping(typing.SenderId);
            return;
        }
        var name = _open.Conversation.Participants.FirstOrDefault(p => p.Id == typing.SenderId)?.Name ?? "";
        _typing[typing.SenderId] = name.Split(' ')[0];
        var generation = _typingGeneration[typing.SenderId] = _typingGeneration.GetValueOrDefault(typing.SenderId) + 1;
        UpdateTypingText();
        // Messenger doesn't always say when someone stops: forget it after a while without news.
        var item = _open;
        _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ =>
        {
            if (_open == item && _typingGeneration.GetValueOrDefault(typing.SenderId) == generation)
            {
                ClearTyping(typing.SenderId);
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ClearTyping(string senderId)
    {
        _typingGeneration.Remove(senderId);
        if (_typing.Remove(senderId))
        {
            UpdateTypingText();
        }
    }

    private void UpdateTypingText()
    {
        var names = _typing.Values.Where(n => n.Length > 0).ToList();
        TypingText = _typing.Count == 0 ? "" :
            names.Count == 0 || _open?.Conversation.IsGroup != true ? "Typing…" :
            string.Join(", ", names) + (names.Count == 1 ? " is typing…" : " are typing…");
    }
}
