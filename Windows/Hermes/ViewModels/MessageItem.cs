using System.Collections.ObjectModel;
using Hermes.Core;
using Microsoft.UI.Xaml;

namespace Hermes.ViewModels;

/// <summary>A message in the open chat: its attachments, then its text in a bubble.</summary>
public sealed class MessageItem : Observable
{
    private readonly MediaService _media;
    private string _text = "";
    private string _status = "";
    private string _reactions = "";
    private string _reply = "";

    private readonly Func<string, string> _nameOf;
    private string _reactionsDetail = "";

    /// <param name="nameOf">A person's name in this chat by their ID ("You" for you).</param>
    public MessageItem(ChatMessage message, string senderName, MediaService media, Func<string, string> nameOf)
    {
        SenderName = senderName;
        _media = media;
        _nameOf = nameOf;
        Update(message);
    }

    /// <summary>Who reacted with what, for the reactions' tooltip ("❤️ Anna, You").</summary>
    public string ReactionsDetail { get => _reactionsDetail; private set => Set(ref _reactionsDetail, value); }

    /// <summary>Has a menu (reactions, Reply, Copy): not while it's sending, nor once unsent.</summary>
    public bool CanAct => !Message.IsUnsent && !Message.IsSystem && Message.Status is not ("pending" or "failed") &&
                          !Message.Id.StartsWith("pending:", StringComparison.Ordinal);

    /// <summary>The emoji you reacted with, if you did.</summary>
    public string? ReactionOf(string? selfId) =>
        selfId is null ? null : Message.Reactions.FirstOrDefault(r => r.SenderId == selfId)?.Emoji;

    public ChatMessage Message { get; private set; } = new();
    public string Id => Message.Id;
    public long Timestamp => Message.Timestamp;
    public bool IsFromMe => Message.IsFromMe;
    public bool IsSystem => Message.IsSystem;

    /// <summary>The sender's name, shown above incoming messages in group chats; empty otherwise.</summary>
    public string SenderName { get; }
    public Visibility SenderVisibility => SenderName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Time => Formatting.MessageTime(Message.Timestamp);

    /// <summary>Pictures, files, links and so on, above the text.</summary>
    public ObservableCollection<AttachmentItem> Attachments { get; } = [];
    public Visibility AttachmentsVisibility => Attachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string Text { get => _text; private set { if (Set(ref _text, value)) Changed(nameof(TextVisibility)); } }

    /// <summary>The text in runs, tags bold (MessageFormatting on macOS); see <c>Views.RichText</c>.</summary>
    public IReadOnlyList<TextSpan> TextSpans { get => _spans; private set => Set(ref _spans, value); }
    private IReadOnlyList<TextSpan> _spans = [];
    /// <summary>A photo on its own has no text bubble, nor a link that has its preview.</summary>
    public Visibility TextVisibility =>
        Text.Length > 0 && !(LinkPreview is not null && LinkPreviews.IsOnlyLink(Text)) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The preview of the message's link, under its text (LinkCardView on macOS).</summary>
    public LinkPreviewItem? LinkPreview
    {
        get => _linkPreview;
        private set
        {
            if (Set(ref _linkPreview, value))
            {
                Changed(nameof(LinkPreviewVisibility));
                Changed(nameof(TextVisibility));
            }
        }
    }
    private LinkPreviewItem? _linkPreview;
    public Visibility LinkPreviewVisibility => LinkPreview is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>The preview links to Maps: it shows the place, so the location pill doesn't.</summary>
    private bool _previewCoversLocation;
    public string Status
    {
        get => _status;
        private set
        {
            if (Set(ref _status, value))
            {
                if (value.Length > 0)
                {
                    StatusText = value;
                }
                Changed(nameof(StatusVisibility));
                Changed(nameof(StatusRowVisibility));
            }
        }
    }

    /// <summary>The place for the status or "Sent" (so it takes no room under the message without either).</summary>
    public Visibility StatusRowVisibility =>
        Status.Length > 0 || SentVisibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The status shown: the last one there was, so a status going away ("Sending…" once it's
    /// sent) fades out with its text rather than empty (Animations.FadeVisibility).
    /// </summary>
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    private string _statusText = "";

    /// <summary>"Edited"'s tooltip: the earlier versions, newest first (null when there are none).</summary>
    public string? EarlierVersions { get => _earlier; private set => Set(ref _earlier, value); }
    private string? _earlier;

    /// <summary>Yours, on Messenger, with text: can be edited (Messenger also limits it to 15 minutes and five times).</summary>
    public bool CanEdit => IsFromMe && CanAct && Message.Text.Length > 0;

    /// <summary>Yours and on Messenger: can be unsent.</summary>
    public bool CanUnsend => IsFromMe && CanAct;

    /// <summary>"📌 Pinned" above the message.</summary>
    public Visibility PinnedVisibility { get => _pinned; private set => Set(ref _pinned, value); }
    private Visibility _pinned = Visibility.Collapsed;
    public Visibility StatusVisibility => Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Reactions { get => _reactions; private set { if (Set(ref _reactions, value)) Changed(nameof(ReactionsVisibility)); } }
    public Visibility ReactionsVisibility => Reactions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Reply { get => _reply; private set { if (Set(ref _reply, value)) Changed(nameof(ReplyVisibility)); } }
    public Visibility ReplyVisibility => Reply.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    // MARK: Read pictures (ReadersCellView on macOS)

    /// <summary>How many readers' pictures show; more are "+N".</summary>
    private const int MaxReadersShown = 8;
    private IReadOnlyList<string> _readerIds = [];

    /// <summary>The pictures of those whose last seen message this is (ChatStore sets them).</summary>
    public IReadOnlyList<PersonItem> Readers { get => _readers; private set => Set(ref _readers, value); }
    private IReadOnlyList<PersonItem> _readers = [];
    public string ReadersMore { get => _readersMore; private set => Set(ref _readersMore, value); }
    private string _readersMore = "";
    /// <summary>"Seen by" and each name with when they read it, on hover.</summary>
    public string ReadersDetail { get => _readersDetail; private set => Set(ref _readersDetail, value); }
    private string _readersDetail = "";
    public Visibility ReadersVisibility { get => _readersVisibility; private set => Set(ref _readersVisibility, value); }
    private Visibility _readersVisibility = Visibility.Collapsed;
    /// <summary>"Sent" under your last message until someone has seen it.</summary>
    public Visibility SentVisibility
    {
        get => _sentVisibility;
        private set
        {
            if (Set(ref _sentVisibility, value))
            {
                Changed(nameof(StatusRowVisibility));
            }
        }
    }
    private Visibility _sentVisibility = Visibility.Collapsed;

    public void SetReaders(IReadOnlyList<Participant> readers, bool showSent)
    {
        SentVisibility = showSent ? Visibility.Visible : Visibility.Collapsed;
        var ids = readers.Select(r => r.Id).ToList();
        var detail = readers.Count == 0 ? "" : "Seen by\n" + string.Join("\n", readers.Where(r => r.Name.Length > 0)
            .Select(r => r.ReadWatermark > 0 ? $"{r.Name}, {Formatting.SeenTime(r.ReadWatermark)}" : r.Name));
        ReadersDetail = detail;
        if (ids.SequenceEqual(_readerIds))
        {
            return;
        }
        _readerIds = ids;
        Readers = readers.Take(MaxReadersShown).Select(r => new PersonItem(r)).ToList();
        ReadersMore = readers.Count > MaxReadersShown ? $"+{readers.Count - MaxReadersShown}" : "";
        ReadersVisibility = readers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The poll under "… created a poll" (only that message has its options).</summary>
    public PollItem? Poll { get => _poll; private set { if (Set(ref _poll, value)) Changed(nameof(PollVisibility)); } }
    private PollItem? _poll;
    public Visibility PollVisibility => Poll is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>A poll is on its creator's side.</summary>
    public HorizontalAlignment PollAlignment => IsFromMe ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    public Thickness PollMargin => IsFromMe ? new Thickness(96, 2, 16, 6) : new Thickness(16, 2, 96, 6);
    /// <summary>The poll's question is in a bubble of its creator's side's color.</summary>
    public Visibility MineVisibility => IsFromMe ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TheirsVisibility => IsFromMe ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The poll a change ("… voted for …") is about; null for other messages.</summary>
    public string? PollChangeId => Message.IsSystem && Message.Attachments.FirstOrDefault(a => a.Poll is not null)?.Poll is
        { Options: null or { Count: 0 } } poll ? poll.Id : null;

    /// <summary>Of a poll's changes, only the latest shows, like on Messenger's web app (ChatStore sets it).</summary>
    public Visibility RowVisibility { get => _rowVisibility; set => Set(ref _rowVisibility, value); }
    private Visibility _rowVisibility = Visibility.Visible;

    public void Update(ChatMessage message)
    {
        // Go writes empty lists as null.
        message.Attachments ??= [];
        message.Reactions ??= [];
        message.Text ??= "";
        // Updates (a reaction, an edit) don't carry the local echo's ID; keep it (ChatStore.upsert).
        message.PendingId ??= Message.PendingId;
        Message = message;
        Text = message.IsUnsent
            ? message.IsFromMe ? "You unsent a message" : "This message was unsent"
            : message.Text;
        TextSpans = TextSpan.Split(Text, message.IsUnsent ? null : message.Mentions);
        var source = message.IsUnsent || message.IsSystem ? null : LinkPreviews.SourceFor(message.Text, message.Attachments);
        if (source is null)
        {
            LinkPreview = null;
        }
        else if (LinkPreview?.Previews(source) != true)
        {
            LinkPreview = new LinkPreviewItem(source);
        }
        _previewCoversLocation = LinkPreviews.CoversLocation(source);
        Changed(nameof(TextVisibility));
        UpdateAttachments(message);
        Status = message.Status switch
        {
            "pending" => "Sending…",
            "failed" => "Not delivered",
            _ => message.IsEdited && !message.IsUnsent ? "Edited" : "",
        };
        PinnedVisibility = message.IsPinned && !message.IsUnsent ? Visibility.Visible : Visibility.Collapsed;
        EarlierVersions = message.IsEdited && !message.IsUnsent && message.PreviousTexts is { Count: > 0 } earlier
            ? "Earlier versions:\n" + string.Join("\n", Enumerable.Reverse(earlier).Select(t => "• " + t.ReplaceLineEndings(" ")))
            : null;
        var groups = message.Reactions.GroupBy(r => r.Emoji).ToList();
        Reactions = string.Join(" ", groups.Select(g => g.Count() > 1 ? $"{g.Key} {g.Count()}" : g.Key));
        ReactionsDetail = string.Join("\n", groups.Select(g => $"{g.Key} {string.Join(", ", g.Select(r => _nameOf(r.SenderId)))}"));
        Reply = message.ReplyTo is { Text.Length: > 0 } reply ? reply.Text.ReplaceLineEndings(" ") : "";
        if (message.IsSystem && message.Attachments.FirstOrDefault(a => a.Poll?.Options is { Count: > 0 })?.Poll is { } poll)
        {
            if (Poll?.Id == poll.Id)
            {
                Poll.Update(poll);
            }
            else
            {
                Poll = new PollItem(poll);
            }
        }
        else
        {
            Poll = null;
        }
        Changed(nameof(CanAct));
    }

    public void MarkFailed()
    {
        Message.Status = "failed";
        Update(Message);
    }

    /// <summary>Messenger accepted the send (the message itself hasn't come back yet).</summary>
    public void MarkSent()
    {
        Message.Status = "sent";
        Update(Message);
    }

    /// <summary>
    /// This local echo became the confirmed message: the same row, so nothing is shown again.
    /// Its attachments have new IDs, so they're matched by position and keep their pictures.
    /// </summary>
    public void Confirm(ChatMessage message)
    {
        message.Attachments ??= [];
        message.Text ??= "";
        var shown = message.IsUnsent ? [] : message.Attachments.Where(a => Shows(message, a)).ToList();
        for (var i = 0; i < Math.Min(shown.Count, Attachments.Count); i++)
        {
            Attachments[i].Update(message, shown[i]);
        }
        Update(message);
    }

    /// <summary>Keeps the ones already shown (and their pictures), adds new ones, drops removed ones.</summary>
    private void UpdateAttachments(ChatMessage message)
    {
        var shown = message.IsUnsent ? [] : message.Attachments.Where(a => Shows(message, a)).ToList();
        for (var i = Attachments.Count - 1; i >= 0; i--)
        {
            if (shown.All(a => a.Id != Attachments[i].Id))
            {
                Attachments.RemoveAt(i);
            }
        }
        for (var i = 0; i < shown.Count; i++)
        {
            var existing = Attachments.FirstOrDefault(a => a.Id == shown[i].Id);
            if (existing is null)
            {
                Attachments.Insert(Math.Min(i, Attachments.Count), new AttachmentItem(message, shown[i], _media));
            }
            else
            {
                existing.Update(message, shown[i]);
            }
        }
        Changed(nameof(AttachmentsVisibility));
    }

    /// <summary>
    /// Links show as the message's preview, not pills (and a place the preview shows, too); a
    /// bare link that's already in the text needs no card of its own.
    /// </summary>
    private bool Shows(ChatMessage message, Attachment attachment) =>
        !(attachment.Kind == AttachmentKind.Link && LinkPreview is not null) &&
        !(attachment.Kind == AttachmentKind.Location && _previewCoversLocation) &&
        !(attachment.Kind == AttachmentKind.Link && string.IsNullOrEmpty(attachment.Title) &&
          attachment.Url is { Length: > 0 } url && message.Text.Contains(url, StringComparison.Ordinal));
}
