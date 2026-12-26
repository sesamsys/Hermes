using System.Collections.ObjectModel;
using System.Text.Json;
using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>
/// The app's state, kept up to date from the core's events: the chat list and the open chat.
/// The Windows counterpart of App/Core/ChatStore.swift (a subset). UI thread only.
/// </summary>
public sealed partial class ChatStore : Observable
{
    private const int PageSize = 50;

    private readonly ICoreClient _core;
    private readonly Dictionary<string, ConversationItem> _conversations = [];
    private readonly Dictionary<string, string> _typing = []; // sender ID → name, in the open chat
    private readonly Dictionary<string, int> _typingGeneration = []; // sender ID → latest typing event
    private string _state = "";
    private Account? _account;
    private bool _threadsRequested;
    private ConversationItem? _open;
    private bool _hasMore;
    private bool _loadingOlder;
    private bool _isActive = true;
    private string _typingText = "";
    private string _error = "";
    private string _emptyText = "";
    private bool _storedMore; // the open chat has older messages stored (or regular history on Messenger)
    // Where the open chat's pages reach back to (ms; 0 before the first): the next page is the
    // one before this, not before whatever is oldest on screen.
    private long _pagedFrom;
    private bool _loadingBackupPage; // the backup's older page is loading: its messages are that page

    // Encrypted history (EncryptedHistoryImporter on macOS): one request at a time.
    private readonly SemaphoreSlim _historyGate = new(1, 1);
    private readonly Dictionary<string, bool> _historyMore = []; // thread ID → the backup has older messages
    private HistoryStatus? _history;
    private bool _historyNeedsPin;
    private readonly HashSet<string> _loadingHistory = []; // thread IDs being fetched now
    private bool _previewsRequested; // the encrypted chats' previews, once per session
    private bool _restoring;
    private readonly Dictionary<string, MessageItem> _confirmedEchoes = []; // message ID → its echo, confirmed before it came
    private ConversationItem? _historyWhenConnected; // opened before the connection was up

    public ChatStore(ICoreClient core)
    {
        _core = core;
        _core.EventReceived += HandleEvent;
        Media = new MediaService(core);
    }

    /// <summary>Attachments' files and pictures.</summary>
    public MediaService Media { get; }

    public ObservableCollection<ConversationItem> Conversations { get; } = [];
    public ObservableCollection<MessageItem> Messages { get; } = [];

    /// <summary>A ConnectionState value; "" until the core reports one.</summary>
    public string State
    {
        get => _state;
        private set { if (Set(ref _state, value)) Changed(nameof(StatusText)); }
    }

    public Account? Account { get => _account; private set => Set(ref _account, value); }

    public string StatusText => State switch
    {
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Disconnected => "Waiting for network…",
        _ => "",
    };

    /// <summary>Another chat was opened, or the open one changed (its theme, for one).</summary>
    public event Action? OpenChatUpdated;

    public ConversationItem? OpenChat
    {
        get => _open;
        private set
        {
            var previous = _open;
            if (Set(ref _open, value))
            {
                OpenChatUpdated?.Invoke();
                Changed(nameof(HasOpenChat));
                Changed(nameof(OpenChatHasPins));
                Changed(nameof(OpenChatIsGroup));
                Changed(nameof(OpenChatIsRequest));
                Changed(nameof(ShowCompose));
                Changed(nameof(RequestInfo));
                // Under Unread, the chat you read stays until you open another.
                if (_filter == ChatFilter.Unread && previous is not null)
                {
                    Place(Shown, previous, Includes(previous));
                }
            }
        }
    }

    public bool HasOpenChat => _open is not null;
    public bool HasMoreMessages { get => _hasMore; private set => Set(ref _hasMore, value); }
    public string TypingText { get => _typingText; private set => Set(ref _typingText, value); }

    /// <summary>The last request that failed, for the UI to show.</summary>
    public string Error { get => _error; set => Set(ref _error, value); }

    /// <summary>The outcome of a browser sign-in (hermesd's "signin" event).</summary>
    public event Action<SignInEvent>? SignInFinished;

    /// <summary>A live message (not history), after the store has it: for notifications.</summary>
    public event Action<ChatMessage>? MessageArrived;

    /// <summary>Someone reacted to one of your messages.</summary>
    public event Action<ReactionEvent>? ReactionArrived;

    /// <summary>A call rings, or stops ringing (not your own calls ringing elsewhere).</summary>
    public event Action<IncomingCallEvent>? CallSignal;

    // MARK: - Calls (CallManager on macOS: calling stays in the browser)

    /// <summary>
    /// Audio Call, Video Call and Call Back: the chat on facebook.com in the browser, where
    /// Messenger calls (the web's calling isn't available to Hermes, as on macOS).
    /// </summary>
    public async Task StartCall(string threadId, bool video)
    {
        string path;
        try
        {
            path = (await _core.Call<PathResult>(CoreMethod.ThreadsBrowserPath, new { threadID = threadId }))?.Path ?? "";
        }
        catch (CoreException)
        {
            path = "";
        }
        if (!path.StartsWith('/'))
        {
            path = $"/messages/t/{Uri.EscapeDataString(threadId)}/";
        }
        _core.Log($"Windows: {(video ? "video" : "audio")} call in {threadId}: opening the chat in the browser");
        if (await MediaService.OpenLink("https://www.facebook.com" + path) is { } problem)
        {
            Error = problem;
        }
    }

    /// <summary>The chat's name for a call's caller: theirs (their 1:1 chat's ID is theirs), else the chat's.</summary>
    public (string Name, string? AvatarUrl) Caller(IncomingCallEvent call)
    {
        var chat = Find(call.ThreadId);
        var person = chat?.Conversation.Participants.FirstOrDefault(p => p.Id == call.CallerId);
        var direct = Find(call.CallerId);
        var name = person?.Name is { Length: > 0 } n ? n : direct?.Name is { Length: > 0 } d ? d : chat?.Name ?? "Messenger";
        return (name, person?.AvatarUrl ?? direct?.Conversation.AvatarUrl ?? chat?.Conversation.AvatarUrl);
    }

    /// <summary>A chat was added, changed (read, a new message) or removed, or the list was cleared.</summary>
    public event Action? ConversationsChanged;

    /// <summary>Something outside the chat view (a notification) wants this chat on screen.</summary>
    public event Action<ConversationItem>? OpenRequested;

    /// <summary>One of your chats by its ID (not a message request: see <see cref="FindAny"/>).</summary>
    public ConversationItem? Find(string threadId) => _conversations.GetValueOrDefault(threadId);

    /// <summary>A chat or a message request by its ID.</summary>
    public ConversationItem? FindAny(string threadId) => Find(threadId) ?? _requests.GetValueOrDefault(threadId);

    /// <summary>Whether the chat is on screen: open, with the window in front.</summary>
    public bool IsShowing(string threadId) => IsActive && _open?.Id == threadId;

    public void RequestOpen(string threadId)
    {
        if (Find(threadId) is { } item)
        {
            OpenRequested?.Invoke(item);
        }
    }

    /// <summary>Sends text to any chat (a notification's Reply); the core waits for the connection.</summary>
    public async Task<bool> SendTo(string threadId, string text)
    {
        try
        {
            await _core.Call(CoreMethod.MessagesSend, new { threadID = threadId, text });
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: replying in {threadId} failed: {e.Message}");
            return false;
        }
    }

    public void MarkRead(string threadId) => _core.Post(CoreMethod.ThreadsMarkRead, new { threadID = threadId });

    /// <summary>The window is in front: incoming messages in the open chat count as read.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (!Set(ref _isActive, value))
            {
                return;
            }
            _core.Post(CoreMethod.AppSetActive, new { enabled = value });
            if (value)
            {
                MarkOpenChatRead();
            }
        }
    }

    // MARK: - Events

    private void HandleEvent(string name, JsonElement data)
    {
        switch (name)
        {
            case CoreEvent.State:
                if (HermesCore.Decode<StateEvent>(data) is not { } state)
                {
                    return;
                }
                State = state.State;
                if (state.State == ConnectionState.LoggedOut)
                {
                    Forget();
                }
                else
                {
                    if (state.Account is not null)
                    {
                        Account = state.Account;
                    }
                    if (!_threadsRequested)
                    {
                        _threadsRequested = true;
                        LoadThreads().Forget();
                    }
                    if (state.State == ConnectionState.Connected && _historyWhenConnected is { } waiting)
                    {
                        _historyWhenConnected = null;
                        if (waiting == _open)
                        {
                            FetchHistory(waiting, older: false).Forget();
                        }
                    }
                    if (state.State == ConnectionState.Connected)
                    {
                        LoadEncryptedPreviews().Forget();
                    }
                }
                break;
            case CoreEvent.Thread:
                if (HermesCore.Decode<Conversation>(data) is { } conversation)
                {
                    Upsert(conversation);
                }
                break;
            case CoreEvent.ThreadRemoved:
                if (HermesCore.Decode<ThreadRemovedEvent>(data) is { } removed)
                {
                    Remove(removed.ThreadId);
                }
                break;
            case CoreEvent.Message:
                if (HermesCore.Decode<ChatMessage>(data) is { } message)
                {
                    Upsert(message, historical: false);
                    MessageArrived?.Invoke(message);
                }
                break;
            case CoreEvent.Reaction:
                if (HermesCore.Decode<ReactionEvent>(data) is { } reaction)
                {
                    ReactionArrived?.Invoke(reaction);
                }
                break;
            case CoreEvent.HistoryMessage:
                // Restored from the encrypted backup: shown, but not news (no read receipt).
                if (HermesCore.Decode<ChatMessage>(data) is { } restored)
                {
                    Upsert(restored, historical: true);
                }
                break;
            case CoreEvent.MessageRemoved:
                if (HermesCore.Decode<MessageRemovedEvent>(data) is { } gone && gone.ThreadId == _open?.Id &&
                    Messages.FirstOrDefault(m => m.Id == gone.MessageId) is { } item)
                {
                    if (_replyingTo == item)
                    {
                        ReplyingTo = null;
                    }
                    if (_editing == item)
                    {
                        Editing = null;
                    }
                    Messages.Remove(item);
                    UpdateReaders();
                }
                break;
            case CoreEvent.PendingResolved:
                if (HermesCore.Decode<PendingResolvedEvent>(data) is { } resolved)
                {
                    Resolve(resolved);
                }
                break;
            case CoreEvent.Typing:
                if (HermesCore.Decode<TypingEvent>(data) is { } typing)
                {
                    SetTyping(typing);
                }
                break;
            case CoreEvent.IncomingCall:
                // Your own call ringing on your other devices isn't for you (as on macOS).
                if (HermesCore.Decode<IncomingCallEvent>(data) is { } call && Account is { } me &&
                    (!call.IsRinging || call.CallerId != me.Id))
                {
                    CallSignal?.Invoke(call);
                }
                break;
            case CoreEvent.ReadReceipt:
                if (HermesCore.Decode<ReadReceiptEvent>(data) is { } receipt)
                {
                    SetReadWatermark(receipt);
                }
                break;
            case CoreEvent.Signin:
                if (HermesCore.Decode<SignInEvent>(data) is { } signIn)
                {
                    SignInFinished?.Invoke(signIn);
                }
                break;
        }
    }
}
