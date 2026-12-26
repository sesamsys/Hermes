using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Reacting and replying

    /// <summary>The standard reactions, as in Messenger (ReactionChoices.standard on macOS).</summary>
    public static IReadOnlyList<string> StandardReactions => ReactionChoices.Standard;

    /// <summary>Reacts with the emoji; choosing your current reaction again removes it.</summary>
    public async Task React(MessageItem message, string emoji)
    {
        if (!message.CanAct || _open is not { } item || emoji.Length == 0)
        {
            return;
        }
        var current = message.ReactionOf(Account?.Id);
        var chosen = current == emoji ? "" : emoji;
        try
        {
            // The message comes back with the reaction as a "message" event.
            await _core.Call(CoreMethod.MessagesReact, new { threadID = item.Id, messageID = message.Id, emoji = chosen });
            _core.Log($"Windows: reaction {(chosen.Length == 0 ? "removed from" : "set on")} {message.Id}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: reacting to {message.Id} failed: {e.Message}");
            Error = "Couldn't react: " + e.Message;
        }
    }

    private MessageItem? _replyingTo;
    private MessageItem? _editing;

    /// <summary>The message the next one you send replies to, if any.</summary>
    public MessageItem? ReplyingTo
    {
        get => _replyingTo;
        private set { if (Set(ref _replyingTo, value)) BannerChanged(); }
    }

    /// <summary>Your message being edited in the message field, if any (sending saves it).</summary>
    public MessageItem? Editing
    {
        get => _editing;
        private set { if (Set(ref _editing, value)) BannerChanged(); }
    }

    // The banner above the message field: replying or editing (never both).
    public bool HasBanner => _replyingTo is not null || _editing is not null;
    public string BannerGlyph => _editing is not null ? Glyphs.Edit : Glyphs.Reply;
    public string BannerTitle => _editing is not null ? "Editing message"
        : _replyingTo is { } m ? "Replying to " + (m.IsFromMe ? "yourself" : NameOf(m.Message.SenderId)) : "";
    public string BannerText => (_editing ?? _replyingTo) is { } message
        ? message.Message.Text is { Length: > 0 } t ? t.ReplaceLineEndings(" ")
        : message.Message.Attachments.FirstOrDefault() is { } a ? Formatting.AttachmentLabel(a) : ""
        : "";

    private void BannerChanged()
    {
        Changed(nameof(HasBanner));
        Changed(nameof(BannerGlyph));
        Changed(nameof(BannerTitle));
        Changed(nameof(BannerText));
    }

    public void StartReply(MessageItem message)
    {
        if (message.CanAct)
        {
            Editing = null;
            ReplyingTo = message;
        }
    }

    public void CancelReply() => ReplyingTo = null;

    /// <summary>Ctrl+E: the last message you sent that can be edited.</summary>
    public MessageItem? LastEditable() => Messages.LastOrDefault(m => m.CanEdit);

    public void StartEdit(MessageItem message)
    {
        if (message.CanEdit)
        {
            ReplyingTo = null;
            Editing = message;
        }
    }

    public void CancelEdit() => Editing = null;

    /// <summary>Saves the edit (Messenger allows 15 minutes after sending, five times). Returns an error to show, or null.</summary>
    public async Task<string?> SaveEdit(MessageItem message, string text)
    {
        Editing = null;
        if (_open is not { } item || text.Length == 0 || text == message.Message.Text)
        {
            return null;
        }
        try
        {
            // The edited message comes back as a "message" event.
            await _core.Call(CoreMethod.MessagesEdit, new { threadID = item.Id, messageID = message.Id, text });
            _core.Log($"Windows: edited {message.Id}");
            return null;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: editing {message.Id} failed: {e.Message}");
            return e.Message;
        }
    }

    /// <summary>Removes your message for everyone (asked first by the view).</summary>
    public async Task Unsend(MessageItem message)
    {
        if (!message.CanUnsend || _open is not { } item)
        {
            return;
        }
        if (_editing == message)
        {
            Editing = null;
        }
        try
        {
            await _core.Call(CoreMethod.MessagesUnsend, new { threadID = item.Id, messageID = message.Id });
            _core.Log($"Windows: unsent {message.Id}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: unsending {message.Id} failed: {e.Message}");
            Error = "Couldn't unsend the message: " + e.Message;
        }
    }

    /// <param name="mentions">Tags in the text (UTF-16 offsets into it), if any.</param>
    public async Task Send(string text, IReadOnlyList<Mention>? mentions = null)
    {
        var item = _open;
        if (item is null || string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        var replyTo = _replyingTo?.Id;
        ReplyingTo = null;
        if (replyTo is not null)
        {
            _core.Log($"Windows: replying to {replyTo} in {item.Id}");
        }
        var tags = mentions is { Count: > 0 } ? mentions : null;
        if (tags is not null)
        {
            _core.Log($"Windows: sending {tags.Count} mentions in {item.Id}");
        }
        try
        {
            // The core shows it as pending at once (a "message" event), then resolves it.
            await _core.Call(CoreMethod.MessagesSend, new { threadID = item.Id, text, replyTo, mentions = tags });
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: sending in {item.Id} failed: {e.Message}");
            Error = "Couldn't send the message: " + e.Message;
        }
    }

    /// <summary>
    /// Sends files to the open chat (ChatStore.send on macOS): photos and videos together in
    /// one message, every other file in its own, each from a copy in the outgoing folder.
    /// </summary>
    public async Task SendFiles(IReadOnlyList<string> paths)
    {
        var item = _open;
        if (item is null || paths.Count == 0)
        {
            return;
        }
        var album = new List<string>();
        var others = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                var prepared = await OutgoingMedia.Prepare(path);
                (OutgoingMedia.IsAlbumMedia(prepared) ? album : others).Add(prepared);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _core.Log($"Windows: preparing a file to send failed: {e.Message}");
                Error = $"Couldn't send {Path.GetFileName(path)}: {e.Message}";
            }
        }
        var groups = new List<List<string>>();
        if (album.Count > 0)
        {
            groups.Add(album);
        }
        groups.AddRange(others.Select(o => new List<string> { o }));
        foreach (var group in groups)
        {
            try
            {
                // Shown as pending at once (a "message" event with the files), then resolved.
                await _core.Call(CoreMethod.MessagesSendMedia, new { threadID = item.Id, paths = group });
                _core.Log($"Windows: sent {group.Count} file(s) in {item.Id}");
            }
            catch (CoreException e)
            {
                _core.Log($"Windows: sending {group.Count} file(s) in {item.Id} failed: {e.Message}");
                Error = "Couldn't send the files: " + e.Message;
            }
        }
    }

    /// <summary>
    /// Sends a recorded voice message (VoiceRecorder's .m4a) to the chat it was recorded in:
    /// the core sends it as a voice message, shown with Messenger's player.
    /// </summary>
    public async Task SendVoice(string threadId, string path, TimeSpan length)
    {
        try
        {
            await _core.Call(CoreMethod.MessagesSendMedia,
                new { threadID = threadId, paths = new[] { path }, voice = new { durationMs = (int)length.TotalMilliseconds } });
            _core.Log($"Windows: sent a voice message ({length.TotalSeconds:0} s) in {threadId}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: sending a voice message in {threadId} failed: {e.Message}");
            Error = "Couldn't send the voice message: " + e.Message;
        }
    }

    /// <summary>Opens an attachment (a click on it); problems are shown in the chat.</summary>
    public async Task OpenAttachment(AttachmentItem attachment)
    {
        if (await Media.Open(attachment.Message, attachment.Attachment) is { } problem)
        {
            Error = problem;
        }
    }

    public async Task ShowAttachmentInFolder(AttachmentItem attachment)
    {
        if (await Media.ShowInFolder(attachment.Message, attachment.Attachment) is { } problem)
        {
            Error = problem;
        }
    }

    public async Task SaveAttachment(AttachmentItem attachment, nint window)
    {
        if (await Media.SaveAs(attachment.Message, attachment.Attachment, window) is { } problem)
        {
            Error = problem;
        }
    }

    public void SetTyping(bool isTyping)
    {
        if (_open is { } item && !OpenChatIsRequest)
        {
            _core.Post(CoreMethod.ThreadsTyping, new { threadID = item.Id, isTyping });
        }
    }

    private void Close()
    {
        if (_open is { } open)
        {
            _core.Log($"Windows: closed chat {open.Id}");
        }
        OpenChat = null;
        ReplyingTo = null;
        Editing = null;
        ClearSearch();
        Messages.Clear();
        _storedMore = false;
        _pagedFrom = 0;
        HasMoreMessages = false;
        _typing.Clear();
        _typingGeneration.Clear();
        _confirmedEchoes.Clear();
        TypingText = "";
        EmptyText = "";
    }

    private void MarkOpenChatRead()
    {
        // A request isn't read by opening it: the sender doesn't learn you looked.
        if (_open is { } item && IsActive && item.Conversation.UnreadCount > 0 && _keptUnread != item.Id && !OpenChatIsRequest)
        {
            _core.Post(CoreMethod.ThreadsMarkRead, new { threadID = item.Id });
        }
    }

    private void Upsert(ChatMessage message, bool historical)
    {
        // Sends only (a local echo, or the message that confirms one), not your synced history.
        var tracked = !string.IsNullOrEmpty(message.PendingId) || message.Status == "pending";
        if (message.ThreadId != _open?.Id)
        {
            if (tracked)
            {
                _core.Log($"Windows: own message {message.Id} (pending {message.PendingId}, {message.Status}) in {message.ThreadId}, not the open chat {_open?.Id}");
            }
            return;
        }
        // A match shown by Find in Chat changes too (a reaction or an edit made there).
        SearchResults.FirstOrDefault(r => r.Id == message.Id)?.Update(message);
        if (Messages.FirstOrDefault(m => m.Id == message.Id) is { } existing)
        {
            existing.Update(message);
            UpdateReaders(); // Its status may have changed (sent, failed).
            if (tracked)
            {
                _core.Log($"Windows: own message {message.Id} updated (pending {message.PendingId}, {message.Status})");
            }
            return;
        }
        // Restored from the backup, older than the pages shown, and not the backup's page being
        // loaded (the newest page read again on opening, sent again for its reactions): it shows
        // with its page. At the top now, it would be where the next page starts, past the rest.
        if (historical && _pagedFrom > 0 && message.Timestamp < _pagedFrom && !_loadingBackupPage)
        {
            return;
        }
        if (tracked)
        {
            var echo = message.PendingId is { Length: > 0 } p && p != message.Id && Messages.Any(m => m.Id == p);
            _core.Log($"Windows: own message {message.Id} added (pending {message.PendingId}, {message.Status}), replaces echo: {echo}");
        }
        Insert(message);
        if (!message.IsFromMe && !historical)
        {
            ClearTyping(message.SenderId);
            if (IsActive && _keptUnread != message.ThreadId && !OpenChatIsRequest)
            {
                _core.Post(CoreMethod.ThreadsMarkRead, new { threadID = message.ThreadId });
            }
        }
    }

    /// <summary>Adds a message in time order, replacing its local echo.</summary>
    private void Insert(ChatMessage message)
    {
        if (Messages.Any(m => m.Id == message.Id))
        {
            return;
        }
        // The echo of a send Messenger confirmed (pendingResolved) before this message came.
        var confirmedEcho = _confirmedEchoes.Remove(message.Id, out var known) && Messages.Contains(known) ? known : null;
        if ((message.PendingId is { Length: > 0 } pendingId && pendingId != message.Id &&
             Messages.FirstOrDefault(m => m.Id == pendingId) is { } byPendingId ? byPendingId : confirmedEcho) is { } echo)
        {
            // The echo's row becomes the message (its pictures stay; nothing flickers).
            echo.Confirm(message);
            var from = Messages.IndexOf(echo);
            var to = from;
            while (to > 0 && Messages[to - 1].Timestamp > message.Timestamp)
            {
                to--;
            }
            while (to < Messages.Count - 1 && Messages[to + 1].Timestamp < message.Timestamp)
            {
                to++;
            }
            if (to != from)
            {
                Messages.Move(from, to);
            }
            EmptyText = "";
            UpdateReaders();
            return;
        }
        var index = Messages.Count;
        while (index > 0 && Messages[index - 1].Timestamp > message.Timestamp)
        {
            index--;
        }
        var item = new MessageItem(message, SenderName(message), Media, NameOf);
        Messages.Insert(index, item);
        if (item.PollChangeId is { } pollId)
        {
            ShowLatestPollChange(pollId);
        }
        EmptyText = "";
        UpdateReaders();
    }

    /// <summary>Of a poll's changes ("… voted for …"), only the latest shows, like on Messenger's web app.</summary>
    private void ShowLatestPollChange(string pollId)
    {
        var changes = Messages.Where(m => m.PollChangeId == pollId).ToList();
        var latest = changes.MaxBy(m => m.Timestamp);
        foreach (var change in changes)
        {
            change.RowVisibility = change == latest ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        }
    }

    private void Resolve(PendingResolvedEvent resolved)
    {
        var echo = resolved.ThreadId == _open?.Id ? Messages.FirstOrDefault(m => m.Id == resolved.PendingId) : null;
        _core.Log($"Windows: pending {resolved.PendingId} resolved as {resolved.MessageId} (error: {resolved.Error ?? "none"}), " +
                  $"echo shown: {echo is not null}, message shown: {Messages.Any(m => m.Id == resolved.MessageId)}");
        if (echo is null)
        {
            return;
        }
        if (resolved.Error is { Length: > 0 })
        {
            echo.MarkFailed();
        }
        else if (resolved.MessageId is { Length: > 0 } id && Messages.Any(m => m.Id == id))
        {
            // The real message already arrived; drop the local echo.
            Messages.Remove(echo);
        }
        else if (resolved.MessageId is { Length: > 0 } accepted)
        {
            // Messenger has it: no longer "Sending…". The message itself may come later, maybe
            // without the echo's ID; it takes over this row then (Insert).
            echo.MarkSent();
            _confirmedEchoes[accepted] = echo;
        }
        UpdateReaders();
    }
}
