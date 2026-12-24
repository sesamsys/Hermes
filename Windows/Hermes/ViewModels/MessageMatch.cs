using System.Globalization;
using Hermes.Core;
using Microsoft.UI.Xaml.Media;

namespace Hermes.ViewModels;

/// <summary>A message found by the search box (messages.searchAll): its chat, who wrote it, and the words around the match.</summary>
public sealed class MessageMatch
{
    private const int Before = 24; // characters shown before the match

    public MessageMatch(ChatMessage message, ConversationItem chat, string query, string? selfId)
    {
        Message = message;
        Chat = chat;
        ChatName = chat.Name;
        Avatar = chat.Avatar;
        Time = Formatting.ListTime(message.Timestamp);
        var sender = message.IsFromMe || message.SenderId == selfId ? "You"
            : chat.Conversation.IsGroup ? FirstName(chat.Conversation.Participants.FirstOrDefault(p => p.Id == message.SenderId)?.Name)
            : "";
        Excerpt = (sender.Length > 0 ? sender + ": " : "") + Around(message.Text.ReplaceLineEndings(" "), query);
    }

    public ChatMessage Message { get; }
    public ConversationItem Chat { get; }
    public string ChatName { get; }
    public ImageSource? Avatar { get; }
    public string Excerpt { get; }
    public string Time { get; }

    private static string FirstName(string? name) => name is { Length: > 0 } ? name.Split(' ')[0] : "";

    /// <summary>The text from a little before the match, so the match shows in a one-line row.</summary>
    private static string Around(string text, string query)
    {
        var at = CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        if (at <= Before)
        {
            return text;
        }
        var start = at - Before;
        // Start at a word, not in the middle of one.
        var space = text.IndexOf(' ', start);
        if (space >= 0 && space < at)
        {
            start = space + 1;
        }
        return "…" + text[start..];
    }
}
