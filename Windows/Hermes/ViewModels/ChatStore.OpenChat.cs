using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - The open chat

    public async Task Open(ConversationItem? item)
    {
        if (item == _open)
        {
            return;
        }
        Close();
        if (item is null)
        {
            return;
        }
        OpenChat = item;
        _keptUnread = null; // Opening a chat reads it.
        Error = ""; // An earlier chat's problem isn't this one's.
        if (item.Conversation.IsEncrypted)
        {
            // Before the first page, as on macOS: the newest messages from the backup.
            FetchHistory(item, older: false).Forget();
        }
        try
        {
            var page = await _core.Call<MessagesPage>(CoreMethod.MessagesList, new { threadID = item.Id, limit = PageSize });
            if (_open != item || page is null)
            {
                return;
            }
            foreach (var message in page.Messages)
            {
                Insert(message);
            }
            _storedMore = page.HasMore;
            UpdateHasMore();
            _core.Log($"Windows: opened chat {item.Id} (encrypted: {item.Conversation.IsEncrypted}, group: {item.Conversation.IsGroup}): " +
                      $"{page.Messages.Count} messages, {Messages.Count} shown, more: {page.HasMore}");
            UpdateEmptyText();
            MarkOpenChatRead();
            // A group's active polls aren't in history pages: once per chat per session, after
            // its messages, so a poll can join its message. They arrive as later events.
            if (item.Conversation.IsGroup && !item.Conversation.IsEncrypted && _fetchedExtras.Add(item.Id))
            {
                _core.Post(CoreMethod.ThreadsFetchExtras, new { threadID = item.Id });
            }
            // A theme that arrived only as a sampled color: the chat's row has the theme's ID,
            // and with it the catalog's real gradient stops (as on macOS).
            if (!item.Conversation.IsEncrypted && (item.Conversation.BubbleColors?.Count ?? 0) < 2)
            {
                _core.Post(CoreMethod.ThreadsRefreshTheme, new { threadID = item.Id });
            }
            RefreshThemeWhileOpen(item).Forget();
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: opening chat {item.Id} failed: {e.Message}");
            Error = "Couldn't load the chat: " + e.Message;
        }
    }

    /// <summary>Which opening's theme refresh is current (an older one stops).</summary>
    private int _themeRefreshes;

    /// <summary>Every 10 minutes while the chat is open: another device may change its theme.</summary>
    private async Task RefreshThemeWhileOpen(ConversationItem item)
    {
        var generation = ++_themeRefreshes;
        while (true)
        {
            await Task.Delay(TimeSpan.FromMinutes(10));
            if (_open != item || generation != _themeRefreshes)
            {
                return;
            }
            _core.Post(CoreMethod.ThreadsRefreshTheme, new { threadID = item.Id });
        }
    }

    /// <summary>A theme background's link didn't work: the core fetches the chat's theme again (fresh links).</summary>
    public void RefreshThemeAssets(string threadId)
    {
        _core.Log($"Windows: a theme background in {threadId} couldn't be downloaded, refreshing the theme");
        _core.Post(CoreMethod.ThreadsRefreshThemeAssets, new { threadID = threadId });
    }

    /// <summary>What the open chat shows while it has no messages; "" when it has some.</summary>
    public string EmptyText { get => _emptyText; private set => Set(ref _emptyText, value); }

    /// <summary>The open chat is encrypted and its history needs the PIN: offer to restore it there.</summary>
    public bool OfferRestoreInChat => EmptyText.Length > 0 && _open?.Conversation.IsEncrypted == true && HistoryNeedsPin;

    private void UpdateEmptyText()
    {
        EmptyText = _open is null || Messages.Count > 0 ? "" :
            !_open.Conversation.IsEncrypted ? "No messages yet." :
            HistoryNeedsPin ? "This chat is end-to-end encrypted. Restore your encrypted chats with your Messenger PIN to see its earlier messages. New messages appear here either way." :
            _loadingHistory.Contains(_open.Id) ? "Loading encrypted history…" :
            "No messages yet.";
        Changed(nameof(OfferRestoreInChat));
    }

    private void UpdateHasMore()
    {
        HasMoreMessages = _open is { } item && (_storedMore || HasEarlierHistory(item));
    }

    /// <summary>
    /// Shows older messages: for an encrypted chat, the backup's next page first (as on macOS:
    /// before the chat's unencrypted past on Messenger), then stored ones. Returns whether any
    /// came; one from Messenger's server may still arrive later, as an event.
    /// </summary>
    /// <summary>An older page is loading (the Load Earlier Messages button shows a spinner).</summary>
    public bool IsLoadingOlder
    {
        get => _isLoadingOlder;
        private set
        {
            if (Set(ref _isLoadingOlder, value))
            {
                Changed(nameof(CanLoadOlder));
                Changed(nameof(LoadOlderText));
            }
        }
    }
    private bool _isLoadingOlder;
    public bool CanLoadOlder => !IsLoadingOlder;
    public string LoadOlderText => IsLoadingOlder ? "Loading…" : "Load Earlier Messages";

    public async Task<bool> LoadOlder()
    {
        var item = _open;
        if (item is null || _loadingOlder || !HasMoreMessages || Messages.Count == 0)
        {
            return false;
        }
        _loadingOlder = true;
        IsLoadingOlder = true;
        var shown = Messages.Count;
        try
        {
            // The backup's messages arrive as historyMessage events before its answer.
            if (HasEarlierHistory(item))
            {
                await FetchHistory(item, older: true);
                if (_open != item || Messages.Count > shown)
                {
                    return _open == item;
                }
            }
            if (_storedMore && Messages.Count > 0)
            {
                // Stored ones only (noServer: nothing fetched in the background, which would
                // arrive later as events, a random amount at a time).
                var page = await StoredBefore(item);
                if (page is null)
                {
                    return false;
                }
                // None stored before these: one page from Messenger, waited for (while the
                // backup has more, its unencrypted past waits), then shown.
                if (page.Messages.Count == 0 && page.HasMore && !HasEarlierHistory(item))
                {
                    var fetched = await _core.Call<FetchOlderResult>(CoreMethod.MessagesFetchOlder, new { threadID = item.Id });
                    if (_open != item)
                    {
                        return false;
                    }
                    page = await StoredBefore(item);
                    if (page is null)
                    {
                        return false;
                    }
                    if (fetched is { Fetched: 0, HasMore: false } && page.Messages.Count == 0)
                    {
                        page.HasMore = false;
                    }
                }
                foreach (var message in page.Messages)
                {
                    Insert(message);
                }
                _storedMore = page.HasMore;
                UpdateHasMore();
            }
            return Messages.Count > shown;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: loading earlier messages in {item.Id} failed: {e.Message}");
            Error = "Couldn't load earlier messages: " + e.Message;
            return false;
        }
        finally
        {
            _loadingOlder = false;
            IsLoadingOlder = false;
            if (_open == item)
            {
                _core.Log($"Windows: older messages in {item.Id}: {Messages.Count - shown} more shown, more: {HasMoreMessages}");
            }
        }
    }

    /// <summary>The stored page before the oldest message shown (null if the chat changed meanwhile).</summary>
    private async Task<MessagesPage?> StoredBefore(ConversationItem item)
    {
        if (Messages.Count == 0)
        {
            return null;
        }
        var page = await _core.Call<MessagesPage>(CoreMethod.MessagesList,
            new { threadID = item.Id, before = Messages[0].Timestamp, limit = PageSize, noServer = true });
        return _open == item ? page : null;
    }

    /// <summary>
    /// Conversation › Refresh (macOS): the chat's stored messages are thrown away and loaded
    /// again from Messenger, an encrypted chat's from its backup first.
    /// </summary>
    public async Task Refresh()
    {
        if (_open is not { } item)
        {
            return;
        }
        try
        {
            await _core.Call(CoreMethod.ThreadsResync, new { threadID = item.Id });
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: refreshing {item.Id} failed: {e.Message}");
            Error = "Couldn't refresh the chat: " + e.Message;
            return;
        }
        if (_open != item)
        {
            return;
        }
        _core.Log($"Windows: refreshing {item.Id}");
        Messages.Clear();
        _confirmedEchoes.Clear();
        _storedMore = false;
        _historyMore.Remove(item.Id);
        _fetchedExtras.Remove(item.Id);
        UpdateHasMore();
        UpdateEmptyText();
        // Then the newest page (Open does the rest: the backup's newest page, polls, the theme).
        _open = null;
        await Open(item);
    }
}
