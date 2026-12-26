using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>A row in the pinned messages flyout.</summary>
public sealed class PinnedItem(MessageItem message, string sender)
{
    public MessageItem Message { get; } = message;
    public string Sender { get; } = message.IsFromMe ? "You" : sender;
    public string Time { get; } = Formatting.ListTime(message.Timestamp);
    public string Body { get; } = Notifier.Body(message.Message);
}
