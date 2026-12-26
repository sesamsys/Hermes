using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Encrypted history

    /// <summary>The encrypted chats' history is locked until the Messenger PIN is entered.</summary>
    public bool HistoryNeedsPin
    {
        get => _historyNeedsPin;
        private set { if (Set(ref _historyNeedsPin, value)) Changed(nameof(OfferRestoreInChat)); }
    }

    private bool HistoryReady => _history?.Ready == true;

    private bool HasEarlierHistory(ConversationItem item) =>
        item.Conversation.IsEncrypted && HistoryReady && _historyMore.GetValueOrDefault(item.Id, true);

    private async Task RefreshHistoryStatus()
    {
        try
        {
            _history = await _core.Call<HistoryStatus>(CoreMethod.HistoryStatus);
            HistoryNeedsPin = _history is { Ready: false, NeedsPin: true };
            _core.Log($"Windows: encrypted history ready: {HistoryReady}, needs PIN: {HistoryNeedsPin}");
            UpdateEmptyText();
            UpdateHasMore();
            LoadEncryptedPreviews().Forget();
        }
        catch (CoreException e)
        {
            _core.Log("Windows: encrypted history status unavailable: " + e.Message);
        }
    }

    /// <summary>
    /// One page of the chat's encrypted history: the newest, or the one before what's restored.
    /// The messages arrive as "historyMessage" events. Failures are shown and never retried
    /// by themselves.
    /// </summary>
    private async Task FetchHistory(ConversationItem item, bool older)
    {
        if (!HistoryReady || (older && !_historyMore.GetValueOrDefault(item.Id, true)))
        {
            return;
        }
        if (State != ConnectionState.Connected)
        {
            // It needs the connection (as on macOS): fetched once it's up, if still open.
            _historyWhenConnected = item;
            _core.Log($"Windows: encrypted history for {item.Id} waits for the connection ({State})");
            return;
        }
        _loadingHistory.Add(item.Id);
        if (_open == item)
        {
            UpdateEmptyText();
        }
        await _historyGate.WaitAsync();
        try
        {
            var method = older ? CoreMethod.HistoryOlder : CoreMethod.HistoryFetch;
            var page = await _core.Call<HistoryPage>(method, new { threadID = item.Id, limit = 100 });
            if (page is null)
            {
                return;
            }
            _historyMore[item.Id] = page.HasMore;
            _core.Log($"Windows: {method} {item.Id}: received {page.Received}, stored {page.Fetched}, more: {page.HasMore}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: encrypted history for {item.Id} failed: {e.Message}");
            if (_open == item)
            {
                Error = "Couldn't load the encrypted history: " + e.Message;
            }
            // The backup may have locked itself (e.g. a new PIN set on another device).
            await RefreshHistoryStatus();
        }
        finally
        {
            _historyGate.Release();
            _loadingHistory.Remove(item.Id);
            if (_open == item)
            {
                UpdateHasMore();
                UpdateEmptyText();
            }
        }
    }

    /// <summary>
    /// The list has no preview text for encrypted chats until their history is read: the
    /// newest page of the 20 most recent ones without one is fetched in the background, which
    /// sets their preview (EncryptedHistoryImporter.chatsLoaded on macOS). Once per session,
    /// after the connection is up and the backup is unlocked; one page at a time, like the rest.
    /// </summary>
    private async Task LoadEncryptedPreviews()
    {
        if (_previewsRequested || !HistoryReady || State != ConnectionState.Connected || Conversations.Count == 0)
        {
            return;
        }
        _previewsRequested = true;
        var chats = Conversations
            .Where(c => c.Conversation.IsEncrypted && string.IsNullOrEmpty(c.Conversation.Snippet))
            .Take(20)
            .ToList();
        // The core fills an empty preview from the newest stored message, so only chats with
        // nothing stored yet (a fresh sign-in) are empty here.
        _core.Log($"Windows: encrypted chats without a preview: {chats.Count}");
        if (chats.Count == 0)
        {
            return;
        }
        foreach (var chat in chats)
        {
            // Stop if the connection went or the backup locked; skip ones filled meanwhile.
            if (State != ConnectionState.Connected || !HistoryReady)
            {
                _previewsRequested = false;
                return;
            }
            if (IsListed(chat) && string.IsNullOrEmpty(chat.Conversation.Snippet))
            {
                await FetchHistory(chat, older: false);
            }
        }
    }

    /// <summary>
    /// Unlocks the encrypted history with the six-digit Messenger PIN. Returns an error to show,
    /// or null. A wrong PIN uses one of Messenger's limited attempts, so this is only called
    /// for an explicit Restore, never retried.
    /// </summary>
    public async Task<string?> RestoreHistory(string pin)
    {
        if (_restoring)
        {
            return "Restoring is already in progress.";
        }
        if (pin.Length != 6 || !pin.All(char.IsAsciiDigit))
        {
            return "Enter exactly six digits. No PIN attempt was made.";
        }
        _restoring = true;
        try
        {
            _history = await _core.Call<HistoryStatus>(CoreMethod.HistoryRestore, new { pin });
            HistoryNeedsPin = _history is { Ready: false, NeedsPin: true };
            _core.Log($"Windows: encrypted history restore: ready {HistoryReady}");
            if (!HistoryReady)
            {
                return "The encrypted history is still locked.";
            }
            _historyMore.Clear();
            if (_open is { Conversation.IsEncrypted: true } item)
            {
                FetchHistory(item, older: false).Forget();
            }
            _previewsRequested = false;
            LoadEncryptedPreviews().Forget();
            return null;
        }
        catch (CoreException e)
        {
            _core.Log("Windows: encrypted history restore failed: " + e.Message);
            return e.Message;
        }
        finally
        {
            _restoring = false;
            UpdateEmptyText();
            UpdateHasMore();
        }
    }
}
