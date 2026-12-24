using Hermes.Core;
using Microsoft.UI.Xaml;

namespace Hermes.ViewModels;

/// <summary>A message in the open chat.</summary>
public sealed class MessageItem : Observable
{
    private string _text = "";
    private string _status = "";
    private string _reactions = "";
    private string _reply = "";

    public MessageItem(ChatMessage message, string senderName)
    {
        SenderName = senderName;
        Update(message);
    }

    public ChatMessage Message { get; private set; } = new();
    public string Id => Message.Id;
    public long Timestamp => Message.Timestamp;
    public bool IsFromMe => Message.IsFromMe;
    public bool IsSystem => Message.IsSystem;

    /// <summary>The sender's name, shown above incoming messages in group chats; empty otherwise.</summary>
    public string SenderName { get; }
    public Visibility SenderVisibility => SenderName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Time => Formatting.MessageTime(Message.Timestamp);

    public string Text { get => _text; private set => Set(ref _text, value); }
    public string Status { get => _status; private set { if (Set(ref _status, value)) Changed(nameof(StatusVisibility)); } }
    public Visibility StatusVisibility => Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Reactions { get => _reactions; private set { if (Set(ref _reactions, value)) Changed(nameof(ReactionsVisibility)); } }
    public Visibility ReactionsVisibility => Reactions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Reply { get => _reply; private set { if (Set(ref _reply, value)) Changed(nameof(ReplyVisibility)); } }
    public Visibility ReplyVisibility => Reply.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public void Update(ChatMessage message)
    {
        // Go writes empty lists as null.
        message.Attachments ??= [];
        message.Reactions ??= [];
        message.Text ??= "";
        // Updates (a reaction, an edit) don't carry the local echo's ID; keep it (ChatStore.upsert).
        message.PendingId ??= Message.PendingId;
        Message = message;
        Text = DisplayText(message);
        Status = message.Status switch
        {
            "pending" => "Sending…",
            "failed" => "Not delivered",
            _ => message.IsEdited && !message.IsUnsent ? "Edited" : "",
        };
        Reactions = string.Join(" ", message.Reactions
            .GroupBy(r => r.Emoji)
            .Select(g => g.Count() > 1 ? $"{g.Key} {g.Count()}" : g.Key));
        Reply = message.ReplyTo is { Text.Length: > 0 } reply ? reply.Text.ReplaceLineEndings(" ") : "";
    }

    public void MarkFailed()
    {
        Message.Status = "failed";
        Update(Message);
    }

    private static string DisplayText(ChatMessage message)
    {
        if (message.IsUnsent)
        {
            return message.IsFromMe ? "You unsent a message" : "This message was unsent";
        }
        var parts = new List<string>();
        if (message.Text.Length > 0)
        {
            parts.Add(message.Text);
        }
        // Attachments aren't shown yet; name them, as the chat list does.
        foreach (var attachment in message.Attachments)
        {
            // A link card whose link is already in the text.
            if (attachment.Kind == "link" && attachment.Url is { Length: > 0 } url && message.Text.Contains(url))
            {
                continue;
            }
            parts.Add("[" + Formatting.AttachmentLabel(attachment) + "]");
        }
        return string.Join("\n", parts);
    }
}
