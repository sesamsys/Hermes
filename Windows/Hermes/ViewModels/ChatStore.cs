using System.Collections.ObjectModel;
using System.Text.Json;
using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>
/// The app's state, kept up to date from the core's events: the chat list and the open chat.
/// The Windows counterpart of App/Core/ChatStore.swift (a subset). UI thread only.
/// </summary>
public sealed class ChatStore : Observable
{
    private const int PageSize = 50;

    private readonly HermesCore _core;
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

    public ChatStore(HermesCore core)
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
            path = (await _core.Call<PathResult>("threads.browserPath", new { threadID = threadId }))?.Path ?? "";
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

    /// <summary>A chat in the list, by its ID.</summary>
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
            await _core.Call("messages.send", new { threadID = threadId, text });
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: replying in {threadId} failed: {e.Message}");
            return false;
        }
    }

    public void MarkRead(string threadId) => _core.Post("threads.markRead", new { threadID = threadId });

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
            _core.Post("app.setActive", new { enabled = value });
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
            case "state":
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
                        _ = LoadThreads();
                    }
                    if (state.State == ConnectionState.Connected && _historyWhenConnected is { } waiting)
                    {
                        _historyWhenConnected = null;
                        if (waiting == _open)
                        {
                            _ = FetchHistory(waiting, older: false);
                        }
                    }
                    if (state.State == ConnectionState.Connected)
                    {
                        _ = LoadEncryptedPreviews();
                    }
                }
                break;
            case "thread":
                if (HermesCore.Decode<Conversation>(data) is { } conversation)
                {
                    Upsert(conversation);
                }
                break;
            case "threadRemoved":
                if (HermesCore.Decode<ThreadRemovedEvent>(data) is { } removed)
                {
                    Remove(removed.ThreadId);
                }
                break;
            case "message":
                if (HermesCore.Decode<ChatMessage>(data) is { } message)
                {
                    Upsert(message, historical: false);
                    MessageArrived?.Invoke(message);
                }
                break;
            case "reaction":
                if (HermesCore.Decode<ReactionEvent>(data) is { } reaction)
                {
                    ReactionArrived?.Invoke(reaction);
                }
                break;
            case "historyMessage":
                // Restored from the encrypted backup: shown, but not news (no read receipt).
                if (HermesCore.Decode<ChatMessage>(data) is { } restored)
                {
                    Upsert(restored, historical: true);
                }
                break;
            case "messageRemoved":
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
            case "pendingResolved":
                if (HermesCore.Decode<PendingResolvedEvent>(data) is { } resolved)
                {
                    Resolve(resolved);
                }
                break;
            case "typing":
                if (HermesCore.Decode<TypingEvent>(data) is { } typing)
                {
                    SetTyping(typing);
                }
                break;
            case "incomingCall":
                // Your own call ringing on your other devices isn't for you (as on macOS).
                if (HermesCore.Decode<IncomingCallEvent>(data) is { } call && Account is { } me &&
                    (!call.IsRinging || call.CallerId != me.Id))
                {
                    CallSignal?.Invoke(call);
                }
                break;
            case "readReceipt":
                if (HermesCore.Decode<ReadReceiptEvent>(data) is { } receipt)
                {
                    SetReadWatermark(receipt);
                }
                break;
            case "signin":
                if (HermesCore.Decode<SignInEvent>(data) is { } signIn)
                {
                    SignInFinished?.Invoke(signIn);
                }
                break;
        }
    }

    // MARK: - Chat list

    private async Task LoadThreads()
    {
        try
        {
            var list = await _core.Call<List<Conversation>>("threads.list") ?? [];
            foreach (var conversation in list)
            {
                Upsert(conversation);
            }
            _core.Log($"Windows: loaded {list.Count} chats, {Conversations.Count} in the list");
            await RefreshHistoryStatus();
        }
        catch (CoreException e)
        {
            _core.Log("Windows: loading chats failed: " + e.Message);
            _threadsRequested = false;
            Error = "Couldn't load your chats: " + e.Message;
        }
    }

    public Task LoadMoreThreads() => _core.Call("threads.loadMore");

    /// <summary>For views to log what they show (IDs and counts only).</summary>
    public void LogView(string text) => _core.Log(text);

    /// <summary>
    /// A chat from the core. Your chats are in <see cref="Conversations"/> (search, badge,
    /// notifications); message requests are kept apart; <see cref="Shown"/> is what the
    /// list shows for the filter. A request that's accepted (or a chat moved to requests)
    /// keeps its item, so the open chat stays open.
    /// </summary>
    private void Upsert(Conversation conversation)
    {
        var isRequest = !string.IsNullOrEmpty(conversation.RequestList);
        if (_conversations.Remove(conversation.Id, out var item) | _requests.Remove(conversation.Id, out var request))
        {
            item ??= request!;
            item.Update(conversation, Account?.Id);
            if (item == _open)
            {
                UpdateReaders(); // Its members' read marks came with it.
                OpenChatUpdated?.Invoke(); // Its theme, for one.
                Changed(nameof(OpenChatHasPins)); // Pinned or unpinned here or elsewhere.
                Changed(nameof(OpenChatIsGroup));
                Changed(nameof(OpenChatIsRequest));
                Changed(nameof(ShowCompose));
                Changed(nameof(RequestInfo));
            }
        }
        else
        {
            item = new ConversationItem(conversation, Account?.Id);
        }
        if (isRequest)
        {
            _requests[conversation.Id] = item;
            Conversations.Remove(item);
        }
        else
        {
            _conversations[conversation.Id] = item;
            Place(Conversations, item, include: true);
        }
        Place(Shown, item, Includes(item));
        Changed(nameof(ShownEmptyText));
        ConversationsChanged?.Invoke();
    }

    /// <summary>
    /// Puts the chat at its place in the list (newest first), or takes it out. Only moves it
    /// when its place changes: the list loses its selection when the selected chat moves
    /// (ChatsView selects it again).
    /// </summary>
    private static void Place(ObservableCollection<ConversationItem> list, ConversationItem item, bool include)
    {
        var from = list.IndexOf(item);
        if (!include)
        {
            if (from >= 0)
            {
                list.RemoveAt(from);
            }
            return;
        }
        var to = SortedIndex(list, item.LastActivity, except: item);
        if (from < 0)
        {
            list.Insert(to, item);
        }
        else if (to != from)
        {
            list.Move(from, to);
        }
    }

    /// <summary>Where a chat goes in the list (newest first), counted without <paramref name="except"/>.</summary>
    private static int SortedIndex(ObservableCollection<ConversationItem> list, long lastActivity, ConversationItem? except)
    {
        var index = 0;
        foreach (var other in list)
        {
            if (other == except)
            {
                continue;
            }
            if (other.LastActivity < lastActivity)
            {
                break;
            }
            index++;
        }
        return index;
    }

    // MARK: - The list's filter and message requests

    private readonly Dictionary<string, ConversationItem> _requests = [];
    private ChatFilter _filter = ChatFilter.All;
    private string _requestTab = RequestTabs.MayKnow;
    private bool _loadingRequests;

    /// <summary>What the chat list shows: the filter's chats, newest first.</summary>
    public ObservableCollection<ConversationItem> Shown { get; } = [];

    public ChatFilter Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value))
            {
                return;
            }
            Changed(nameof(FilterTitle));
            Changed(nameof(ShowsRequests));
            RebuildShown();
            if (value == ChatFilter.Requests)
            {
                _ = LoadRequests(more: false);
            }
        }
    }

    public string FilterTitle => _filter switch
    {
        ChatFilter.Unread => "Unread",
        ChatFilter.Messages => "Messages",
        ChatFilter.Groups => "Groups",
        ChatFilter.Marketplace => "Marketplace",
        ChatFilter.Requests => "Requests",
        _ => "Chats",
    };

    public bool ShowsRequests => _filter == ChatFilter.Requests;

    /// <summary>"mayKnow" (You May Know) or "spam".</summary>
    public string RequestTab
    {
        get => _requestTab;
        set
        {
            if (Set(ref _requestTab, value))
            {
                RebuildShown();
                _ = LoadRequests(more: false);
            }
        }
    }

    /// <summary>What an empty list says.</summary>
    public string ShownEmptyText => Shown.Count > 0 || State.Length == 0 ? "" : _filter switch
    {
        ChatFilter.Requests => "No message requests",
        ChatFilter.Unread => "No unread chats",
        ChatFilter.All => "",
        _ => "No chats",
    };

    /// <summary>The filter's chats (ConversationFilter.includes on macOS). Under Unread, the open chat stays while you read it.</summary>
    private bool Includes(ConversationItem item)
    {
        var conversation = item.Conversation;
        var isRequest = !string.IsNullOrEmpty(conversation.RequestList);
        if (_filter == ChatFilter.Requests)
        {
            return isRequest && conversation.RequestList == _requestTab;
        }
        if (isRequest)
        {
            return false;
        }
        return _filter switch
        {
            ChatFilter.Unread => item.IsUnread || item == _open,
            ChatFilter.Messages => !conversation.IsGroup && !conversation.IsMarketplace,
            ChatFilter.Groups => conversation.IsGroup && !conversation.IsMarketplace,
            ChatFilter.Marketplace => conversation.IsMarketplace,
            _ => true,
        };
    }

    private void RebuildShown()
    {
        Shown.Clear();
        foreach (var item in _conversations.Values.Concat(_requests.Values).Where(Includes).OrderByDescending(i => i.LastActivity))
        {
            Shown.Add(item);
        }
        Changed(nameof(ShownEmptyText));
    }

    /// <summary>A page of the tab's requests from Messenger (the newest, or the next); they arrive as "thread" events.</summary>
    public async Task LoadRequests(bool more)
    {
        if (_loadingRequests)
        {
            return;
        }
        _loadingRequests = true;
        try
        {
            await _core.Call("requests.load", new { requestList = _requestTab, more });
            _core.Log($"Windows: loaded {(more ? "more" : "the newest")} {_requestTab} requests; {_requests.Count} requests known");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: loading {_requestTab} requests failed: {e.Message}");
        }
        finally
        {
            _loadingRequests = false;
            Changed(nameof(ShownEmptyText));
        }
    }

    public bool OpenChatIsRequest => !string.IsNullOrEmpty(_open?.Conversation.RequestList);

    /// <summary>The message field, or (for a request) Block / Delete / Accept.</summary>
    public bool ShowCompose => _open is not null && !OpenChatIsRequest;

    /// <summary>Under a request: what accepting it means (requestInfo on macOS).</summary>
    public string RequestInfo => _open is not { } chat ? "" : chat.Conversation.IsGroup
        ? "If you accept, the chat moves to your chats, and its members can see when you've read their messages."
        : $"If you accept, {RequestSender(chat)?.Name ?? chat.Name} can also call you and see info like your Active status and when you've read their messages.";

    /// <summary>The person who wrote (a 1:1 request's other participant).</summary>
    public Participant? RequestSender(ConversationItem chat) =>
        chat.Conversation.Participants.FirstOrDefault(p => p.Id != Account?.Id);

    /// <summary>Accepts the open request: it moves to your chats (the list shows All with it).</summary>
    public async Task<ConversationItem?> AcceptRequest()
    {
        if (_open is not { } chat || !OpenChatIsRequest)
        {
            return null;
        }
        if (!await ChatAction("requests.accept", new { threadID = chat.Id }, $"accepting {chat.Id}"))
        {
            return null;
        }
        Filter = ChatFilter.All;
        return chat;
    }

    /// <summary>Blocks the request's sender and deletes the request (blockRequest on macOS).</summary>
    public async Task BlockRequest(ConversationItem chat)
    {
        if (RequestSender(chat) is { } person && await ChatAction("users.block", new { userID = person.Id }, $"blocking {person.Id}"))
        {
            await DeleteChat(chat);
        }
    }

    // MARK: - Finding chats and people

    /// <summary>
    /// Your chats whose name, or a member's, contains the text, most recent first
    /// (NewMessageViewController.existingChats on macOS).
    /// </summary>
    public List<ConversationItem> FindChats(string query)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            return [];
        }
        var compare = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        const System.Globalization.CompareOptions options =
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        bool Matches(string? text) => !string.IsNullOrEmpty(text) && compare.IndexOf(text, query, options) >= 0;
        return Conversations
            .Where(c => Matches(c.Name) || c.Conversation.Participants.Any(p => p.Id != Account?.Id && Matches(p.Name)))
            .Take(30)
            .ToList();
    }

    /// <summary>
    /// Stored messages containing the text in every listed chat, newest first
    /// (messages.searchAll; the macOS app has Spotlight for this). Older history still on
    /// Messenger isn't searched. Also says whether there were more than <paramref name="limit"/>.
    /// </summary>
    public async Task<(List<MessageMatch> Matches, bool More)> FindMessages(string query, int limit = 100)
    {
        query = query.Trim();
        if (query.Length == 0)
        {
            return ([], false);
        }
        try
        {
            var page = await _core.Call<MessagesPage>("messages.searchAll", new { text = query, limit });
            var matches = (page?.Messages ?? [])
                .Where(m => Find(m.ThreadId) is not null)
                .Select(m => new MessageMatch(m, Find(m.ThreadId)!, query, Account?.Id))
                .ToList();
            _core.Log($"Windows: searched all chats: {matches.Count} messages found, more: {page?.HasMore == true}");
            return (matches, page?.HasMore == true);
        }
        catch (CoreException e)
        {
            _core.Log("Windows: searching all chats failed: " + e.Message);
            return ([], false);
        }
    }

    /// <summary>People to start a chat with: stored contacts first, then Messenger's own search.</summary>
    public async Task<List<Participant>> FindPeople(string query, bool includeMessenger)
    {
        var found = new List<Participant>();
        try
        {
            found.AddRange(await _core.Call<List<Participant>>("contacts.search", new { text = query }) ?? []);
            if (includeMessenger)
            {
                var more = await _core.Call<List<Participant>>("contacts.searchPeople", new { text = query }) ?? [];
                found.AddRange(more.Where(p => found.All(f => f.Id != p.Id)));
            }
        }
        catch (CoreException e)
        {
            _core.Log("Windows: people search failed: " + e.Message);
        }
        return found.Where(p => p.Id != Account?.Id).ToList();
    }

    /// <summary>The 1:1 chat with someone, created if needed; it's added to the list.</summary>
    public async Task<ConversationItem?> OpenDirectChat(string userId)
    {
        try
        {
            if (await _core.Call<Conversation>("threads.open", new { userID = userId }) is not { } conversation)
            {
                return null;
            }
            Upsert(conversation);
            return _conversations.GetValueOrDefault(conversation.Id);
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: opening the chat with {userId} failed: {e.Message}");
            Error = "Couldn't open the chat: " + e.Message;
            return null;
        }
    }

    /// <summary>
    /// Creates a group chat with these people (at least two besides you); it's added to the list.
    /// New groups aren't end-to-end encrypted.
    /// </summary>
    public async Task<ConversationItem?> CreateGroup(IReadOnlyList<string> userIds)
    {
        try
        {
            if (await _core.Call<Conversation>("threads.createGroup", new { userIDs = userIds }) is not { } conversation)
            {
                return null;
            }
            Upsert(conversation);
            _core.Log($"Windows: created group {conversation.Id} with {userIds.Count} people");
            return _conversations.GetValueOrDefault(conversation.Id);
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: creating a group with {userIds.Count} people failed: {e.Message}");
            Error = "Couldn't create the group: " + e.Message;
            return null;
        }
    }

    /// <summary>Whether the chat is (still) in the list, also while it's being moved.</summary>
    public bool IsListed(ConversationItem item) => Shown.Contains(item);

    private void Remove(string threadId)
    {
        if (!(_conversations.Remove(threadId, out var item) | _requests.Remove(threadId, out var request)))
        {
            return;
        }
        item ??= request!;
        Conversations.Remove(item);
        Shown.Remove(item);
        if (_open == item)
        {
            Close();
        }
        Changed(nameof(ShownEmptyText));
        ConversationsChanged?.Invoke();
    }

    /// <summary>The core (re)started: everything comes again from its events.</summary>
    public void Reset()
    {
        Forget();
        State = "";
    }

    private void Forget()
    {
        Close();
        _conversations.Clear();
        _requests.Clear();
        Conversations.Clear();
        Shown.Clear();
        Account = null;
        _threadsRequested = false;
        _history = null;
        _historyWhenConnected = null;
        _previewsRequested = false;
        _fetchedExtras.Clear();
        _historyMore.Clear();
        HistoryNeedsPin = false;
        ConversationsChanged?.Invoke();
    }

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
            _ = FetchHistory(item, older: false);
        }
        try
        {
            var page = await _core.Call<MessagesPage>("messages.list", new { threadID = item.Id, limit = PageSize });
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
                _core.Post("threads.fetchExtras", new { threadID = item.Id });
            }
            // A theme that arrived only as a sampled color: the chat's row has the theme's ID,
            // and with it the catalog's real gradient stops (as on macOS).
            if (!item.Conversation.IsEncrypted && (item.Conversation.BubbleColors?.Count ?? 0) < 2)
            {
                _core.Post("threads.refreshTheme", new { threadID = item.Id });
            }
            _ = RefreshThemeWhileOpen(item);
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
            _core.Post("threads.refreshTheme", new { threadID = item.Id });
        }
    }

    /// <summary>A theme background's link didn't work: the core fetches the chat's theme again (fresh links).</summary>
    public void RefreshThemeAssets(string threadId)
    {
        _core.Log($"Windows: a theme background in {threadId} couldn't be downloaded, refreshing the theme");
        _core.Post("threads.refreshThemeAssets", new { threadID = threadId });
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
                    var fetched = await _core.Call<FetchOlderResult>("messages.fetchOlder", new { threadID = item.Id });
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
        var page = await _core.Call<MessagesPage>("messages.list",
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
            await _core.Call("threads.resync", new { threadID = item.Id });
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
            _history = await _core.Call<HistoryStatus>("history.status");
            HistoryNeedsPin = _history is { Ready: false, NeedsPin: true };
            _core.Log($"Windows: encrypted history ready: {HistoryReady}, needs PIN: {HistoryNeedsPin}");
            UpdateEmptyText();
            UpdateHasMore();
            _ = LoadEncryptedPreviews();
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
            var method = older ? "history.older" : "history.fetch";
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
            _history = await _core.Call<HistoryStatus>("history.restore", new { pin });
            HistoryNeedsPin = _history is { Ready: false, NeedsPin: true };
            _core.Log($"Windows: encrypted history restore: ready {HistoryReady}");
            if (!HistoryReady)
            {
                return "The encrypted history is still locked.";
            }
            _historyMore.Clear();
            if (_open is { Conversation.IsEncrypted: true } item)
            {
                _ = FetchHistory(item, older: false);
            }
            _previewsRequested = false;
            _ = LoadEncryptedPreviews();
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

    // MARK: - @mentions

    /// <summary>
    /// Who can be tagged in the open chat (updateMentionCandidates on macOS): only in groups;
    /// @everyone where the chat takes it; people (not you) in unencrypted groups, by name.
    /// </summary>
    public List<MentionCandidate> MentionCandidates()
    {
        if (_open is not { Conversation.IsGroup: true } chat || OpenChatIsRequest)
        {
            return [];
        }
        var people = chat.Conversation.IsEncrypted ? [] : chat.Conversation.Participants
            .Where(p => p.Id != Account?.Id && p.Name.Length > 0)
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new MentionCandidate(p.Id, p.Name, p.AvatarUrl))
            .ToList();
        return chat.Conversation.SupportsEveryoneMention ? [MentionCandidate.Everyone(), .. people] : people;
    }

    // MARK: - Group members (MembersViewController on macOS)

    /// <summary>The open chat is a group (not a request): the members button by its name shows.</summary>
    public bool OpenChatIsGroup => _open?.Conversation.IsGroup == true && !OpenChatIsRequest;

    /// <summary>The open group's members: everyone else by name, then you.</summary>
    public List<Participant> Members() =>
        (_open?.Conversation.Participants ?? [])
            .OrderBy(p => p.Id == Account?.Id)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public bool IsYou(Participant person) => person.Id == Account?.Id;

    /// <summary>Adds people to the open group; its new members arrive with the chat's next update.</summary>
    public Task<bool> AddMembers(IReadOnlyList<string> userIds)
    {
        if (_open is not { } chat || !OpenChatIsGroup || userIds.Count == 0)
        {
            return Task.FromResult(false);
        }
        return ChatAction("threads.addParticipants", new { threadID = chat.Id, userIDs = userIds },
            $"adding {userIds.Count} members to {chat.Id}");
    }

    // MARK: - Polls (PollViews on macOS)

    /// <summary>Chats this session has asked for their active polls (threads.fetchExtras).</summary>
    private readonly HashSet<string> _fetchedExtras = [];

    /// <summary>Polls can be made in group chats that aren't encrypted, like on Messenger's web app.</summary>
    public bool CanCreatePoll => _open?.Conversation is { IsGroup: true, IsEncrypted: false } && !OpenChatIsRequest;

    /// <summary>You, as the chat's members have you (with your picture), to show among a poll option's voters.</summary>
    private Participant? Me => Account is not { } account ? null :
        _open?.Conversation.Participants.FirstOrDefault(p => p.Id == account.Id) ??
        new Participant { Id = account.Id, Name = account.Name, AvatarUrl = account.AvatarUrl };

    /// <summary>Starts a poll in the open chat; it arrives as a message ("… created a poll").</summary>
    public async Task<bool> CreatePoll(string question, IReadOnlyList<string> options)
    {
        if (_open is not { } chat || !CanCreatePoll)
        {
            return false;
        }
        try
        {
            await _core.Call("polls.create", new { threadID = chat.Id, text = question, options });
            _core.Log($"Windows: created a poll with {options.Count} options in {chat.Id}");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: creating a poll in {chat.Id} failed: {e.Message}");
            Error = "The poll couldn't be created: " + e.Message;
            return false;
        }
    }

    /// <summary>Your click on an option: it shows at once, then every option you vote for is sent (the last click wins).</summary>
    public async Task VotePoll(PollItem poll, PollOptionItem option)
    {
        if (_open is not { } chat || poll.Toggle(option, Me) is not { } selected)
        {
            return;
        }
        try
        {
            await _core.Call("polls.vote", new { threadID = chat.Id, pollID = poll.Id, selected, added = Array.Empty<NewPollOption>() });
            _core.Log($"Windows: voted in poll {poll.Id} for {selected.Count} options");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: voting in poll {poll.Id} failed: {e.Message}");
            Error = "Your vote couldn't be sent: " + e.Message;
        }
        finally
        {
            poll.VoteFinished();
        }
    }

    /// <summary>Adds choices to a poll (your votes stay as they are).</summary>
    public async Task<bool> AddPollChoices(PollItem poll, IReadOnlyList<string> choices)
    {
        if (_open is not { } chat || choices.Count == 0)
        {
            return false;
        }
        try
        {
            var added = choices.Select(c => new NewPollOption { Text = c, Voted = false }).ToList();
            await _core.Call("polls.vote", new { threadID = chat.Id, pollID = poll.Id, selected = poll.Selected, added });
            _core.Log($"Windows: added {choices.Count} choices to poll {poll.Id}");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: adding choices to poll {poll.Id} failed: {e.Message}");
            Error = "The choices couldn't be added: " + e.Message;
            return false;
        }
    }

    // MARK: - Pinned messages

    /// <summary>The open chat has pinned messages: the pin button by its name shows.</summary>
    public bool OpenChatHasPins => _open?.Conversation.PinnedMessageIds is { Count: > 0 };

    public async Task SetPinned(MessageItem message, bool pinned)
    {
        if (!message.CanAct || _open is not { } item)
        {
            return;
        }
        try
        {
            // The message and the chat come back with the pin as events.
            await _core.Call("messages.setPinned", new { threadID = item.Id, messageID = message.Id, pinned });
            _core.Log($"Windows: {(pinned ? "pinned" : "unpinned")} {message.Id}");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: {(pinned ? "pinning" : "unpinning")} {message.Id} failed: {e.Message}");
            Error = $"Couldn't {(pinned ? "pin" : "unpin")} the message: " + e.Message;
        }
    }

    /// <summary>The open chat's pinned messages, newest pin first, from the database (so old pins show too).</summary>
    public async Task<List<MessageItem>> PinnedMessages()
    {
        if (_open is not { } item)
        {
            return [];
        }
        try
        {
            var page = await _core.Call<MessagesPage>("messages.pinned", new { threadID = item.Id });
            return (page?.Messages ?? []).Select(m => new MessageItem(m, SenderName(m), Media, NameOf)).ToList();
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: listing pinned messages in {item.Id} failed: {e.Message}");
            return [];
        }
    }

    /// <summary>
    /// The message in the open chat's list, loading older pages until it's there (at most 30),
    /// or null if it couldn't be found (revealing a pinned message).
    /// </summary>
    public async Task<MessageItem?> Reveal(string messageId)
    {
        var item = _open;
        var stalled = 0;
        for (var pages = 0; item is not null && _open == item && pages <= 30 && stalled < 3; pages++)
        {
            if (Messages.FirstOrDefault(m => m.Id == messageId) is { } found)
            {
                return found;
            }
            if (!HasMoreMessages)
            {
                break;
            }
            var before = Messages.Count;
            await LoadOlder();
            if (Messages.Count == before)
            {
                // Encrypted history arrives as events a moment later (or a load was running).
                await Task.Delay(400);
                stalled = Messages.Count == before ? stalled + 1 : 0;
            }
        }
        return Messages.FirstOrDefault(m => m.Id == messageId);
    }

    // MARK: - Chat actions (the chat list's menu)

    private string? _keptUnread; // the open chat, marked unread: not read again until reopened

    /// <summary>Mark as Read / Mark as Unread (toggleRead on macOS). The core keeps "marked unread".</summary>
    public void ToggleRead(ConversationItem chat)
    {
        if (chat.IsUnread)
        {
            if (_keptUnread == chat.Id)
            {
                _keptUnread = null;
            }
            _core.Post("threads.markRead", new { threadID = chat.Id });
        }
        else
        {
            if (_open == chat)
            {
                _keptUnread = chat.Id;
            }
            _core.Post("threads.setUnread", new { threadID = chat.Id, enabled = true });
        }
        _core.Log($"Windows: marked {chat.Id} {(chat.IsUnread ? "read" : "unread")}");
    }

    public void ToggleMute(ConversationItem chat)
    {
        _core.Post("threads.mute", new { threadID = chat.Id, enabled = !chat.Conversation.IsMuted });
        _core.Log($"Windows: {(chat.Conversation.IsMuted ? "unmuted" : "muted")} {chat.Id}");
    }

    /// <summary>The chat on facebook.com (encrypted chats have their own path).</summary>
    public async Task<string> WebLink(ConversationItem chat)
    {
        try
        {
            var result = await _core.Call<PathResult>("threads.browserPath", new { threadID = chat.Id });
            return "https://www.facebook.com" + (result?.Path is { Length: > 0 } path && path.StartsWith('/') ? path : "/messages/");
        }
        catch (CoreException)
        {
            return "https://www.facebook.com/messages/";
        }
    }

    /// <summary>Delete Chat, Leave Group, Block, Rename Group: errors are shown; the chat list follows the core's events.</summary>
    public Task<bool> DeleteChat(ConversationItem chat) => ChatAction("threads.delete", new { threadID = chat.Id }, $"deleting {chat.Id}");

    public Task<bool> LeaveGroup(ConversationItem chat) => ChatAction("threads.leave", new { threadID = chat.Id }, $"leaving {chat.Id}");

    /// <summary>A 1:1 chat's ID is the person's.</summary>
    public Task<bool> Block(ConversationItem chat) => ChatAction("users.block", new { userID = chat.Id }, $"blocking {chat.Id}");

    public Task<bool> RenameGroup(ConversationItem chat, string name) =>
        ChatAction("threads.rename", new { threadID = chat.Id, text = name }, $"renaming {chat.Id}");

    private async Task<bool> ChatAction(string method, object parameters, string what)
    {
        try
        {
            await _core.Call(method, parameters);
            _core.Log($"Windows: {what} done");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: {what} failed: {e.Message}");
            Error = "That didn't work: " + e.Message;
            return false;
        }
    }

    // MARK: - Find in Chat

    /// <summary>How many pages of older history a search may fetch from Messenger (as on macOS).</summary>
    private const int SearchPageLimit = 50;

    private int _search;          // which search is current
    private bool _isSearching;
    private string _searchStatus = "";

    /// <summary>The open chat's messages matching the search, oldest first.</summary>
    public ObservableCollection<MessageItem> SearchResults { get; } = [];

    /// <summary>Results are shown in place of the chat.</summary>
    public bool IsSearching { get => _isSearching; private set => Set(ref _isSearching, value); }

    /// <summary>"3 found · searching older…".</summary>
    public string SearchStatus { get => _searchStatus; private set => Set(ref _searchStatus, value); }

    /// <summary>
    /// Searches the stored messages (ignoring case and accents), then fetches older history page
    /// by page where Messenger has it and searches again after each, until the start, the page
    /// limit, or a new search (searchChanged on macOS).
    /// </summary>
    public async Task Search(string text)
    {
        var search = ++_search;
        text = text.Trim();
        if (_open is not { } item || text.Length == 0)
        {
            ClearSearch();
            return;
        }
        await Task.Delay(250); // Typing on.
        if (search != _search || _open != item)
        {
            return;
        }
        IsSearching = true;
        SearchStatus = "Searching…";
        var pages = 0;
        var canFetch = true;
        try
        {
            while (true)
            {
                var page = await _core.Call<MessagesPage>("messages.search", new { threadID = item.Id, text, limit = 500 });
                if (search != _search || _open != item || page is null)
                {
                    return;
                }
                ShowResults(page.Messages);
                var fetching = canFetch && page.HasMore && pages < SearchPageLimit;
                var found = SearchResults.Count switch { 0 => "No matches", 1 => "1 found", var n => $"{n} found" };
                SearchStatus = fetching ? found + " · searching older…" : found;
                if (!fetching)
                {
                    _core.Log($"Windows: searched {item.Id}: {SearchResults.Count} found, {pages} older pages fetched");
                    return;
                }
                var older = await _core.Call<FetchOlderResult>("messages.fetchOlder", new { threadID = item.Id });
                if (search != _search || _open != item)
                {
                    return;
                }
                pages++;
                // No progress: search once more, then stop.
                canFetch = older is { Fetched: > 0 };
            }
        }
        catch (CoreException e)
        {
            if (search == _search)
            {
                _core.Log($"Windows: searching {item.Id} failed: {e.Message}");
                SearchStatus = "Couldn't search: " + e.Message;
            }
        }
    }

    /// <summary>Back to the chat.</summary>
    public void ClearSearch()
    {
        _search++;
        IsSearching = false;
        SearchResults.Clear();
        SearchStatus = "";
    }

    /// <summary>Adds the new matches in time order; ones already shown stay as they are (no flicker).</summary>
    private void ShowResults(List<ChatMessage> messages)
    {
        var found = messages.Select(m => m.Id).ToHashSet();
        for (var i = SearchResults.Count - 1; i >= 0; i--)
        {
            if (!found.Contains(SearchResults[i].Id))
            {
                SearchResults.RemoveAt(i);
            }
        }
        foreach (var message in messages)
        {
            if (SearchResults.Any(r => r.Id == message.Id))
            {
                continue;
            }
            var index = SearchResults.Count;
            while (index > 0 && SearchResults[index - 1].Timestamp > message.Timestamp)
            {
                index--;
            }
            SearchResults.Insert(index, new MessageItem(message, SenderName(message), Media, NameOf));
        }
    }

    // MARK: - Reacting and replying

    /// <summary>The standard reactions, as in Messenger (ReactionChoices.standard on macOS).</summary>
    public static readonly string[] StandardReactions = ["❤️", "😆", "😮", "😢", "😠", "👍"];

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
            await _core.Call("messages.react", new { threadID = item.Id, messageID = message.Id, emoji = chosen });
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
    public string BannerGlyph => _editing is not null ? "\uE70F" : "\uE97A";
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
            await _core.Call("messages.edit", new { threadID = item.Id, messageID = message.Id, text });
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
            await _core.Call("messages.unsend", new { threadID = item.Id, messageID = message.Id });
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
            await _core.Call("messages.send", new { threadID = item.Id, text, replyTo, mentions = tags });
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
                await _core.Call("messages.sendMedia", new { threadID = item.Id, paths = group });
                _core.Log($"Windows: sent {group.Count} file(s) in {item.Id}");
            }
            catch (CoreException e)
            {
                _core.Log($"Windows: sending {group.Count} file(s) in {item.Id} failed: {e.Message}");
                Error = "Couldn't send the files: " + e.Message;
            }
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
            _core.Post("threads.typing", new { threadID = item.Id, isTyping });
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
            _core.Post("threads.markRead", new { threadID = item.Id });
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
                _core.Post("threads.markRead", new { threadID = message.ThreadId });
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
