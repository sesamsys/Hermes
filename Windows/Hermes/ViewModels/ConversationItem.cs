using Hermes.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hermes.ViewModels;

/// <summary>A row in the chat list.</summary>
public sealed class ConversationItem : Observable
{
    private string _name = "";
    private string _snippet = "";
    private string _time = "";
    private bool _isUnread;
    private ImageSource? _avatar;
    private string? _avatarUrl;

    public ConversationItem(Conversation conversation, string? selfId) => Update(conversation, selfId);

    // Go writes empty lists as null.
    private static void Normalize(Conversation conversation)
    {
        conversation.Participants ??= [];
        conversation.Snippet ??= "";
        conversation.Name ??= "";
    }

    public Conversation Conversation { get; private set; } = new();
    public string Id => Conversation.Id;
    public long LastActivity => Conversation.LastActivity;

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Snippet { get => _snippet; private set => Set(ref _snippet, value); }
    public string Time { get => _time; private set => Set(ref _time, value); }
    public bool IsUnread
    {
        get => _isUnread;
        private set { if (Set(ref _isUnread, value)) Changed(nameof(NameWeight)); }
    }
    public Windows.UI.Text.FontWeight NameWeight => IsUnread ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    public ImageSource? Avatar { get => _avatar; private set => Set(ref _avatar, value); }

    /// <summary>A bell with a slash in the row.</summary>
    public Microsoft.UI.Xaml.Visibility MutedVisibility
    {
        get => _muted;
        private set => Set(ref _muted, value);
    }
    private Microsoft.UI.Xaml.Visibility _muted = Microsoft.UI.Xaml.Visibility.Collapsed;

    public void Update(Conversation conversation, string? selfId)
    {
        Normalize(conversation);
        Conversation = conversation;
        Name = string.IsNullOrEmpty(conversation.Name) ? "Messenger" : conversation.Name;
        Time = Formatting.ListTime(conversation.LastActivity);
        IsUnread = conversation.UnreadCount > 0;
        MutedVisibility = conversation.IsMuted ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        Snippet = SnippetText(conversation, selfId);
        if (conversation.AvatarUrl != _avatarUrl)
        {
            _avatarUrl = conversation.AvatarUrl;
            Avatar = Uri.TryCreate(_avatarUrl, UriKind.Absolute, out var uri) ? new BitmapImage(uri) : null;
        }
    }

    private static string SnippetText(Conversation conversation, string? selfId)
    {
        var fromMe = selfId is not null && conversation.SnippetSenderId == selfId;
        if (conversation.SnippetUnsent)
        {
            return fromMe ? "You unsent a message" : "A message was unsent";
        }
        var text = conversation.Snippet.ReplaceLineEndings(" ");
        if (fromMe && text.Length > 0)
        {
            return "You: " + text;
        }
        if (conversation.IsGroup && text.Length > 0 && conversation.SnippetSenderId is { } sender &&
            conversation.Participants.FirstOrDefault(p => p.Id == sender) is { Name.Length: > 0 } participant)
        {
            return participant.Name.Split(' ')[0] + ": " + text;
        }
        return text;
    }
}
