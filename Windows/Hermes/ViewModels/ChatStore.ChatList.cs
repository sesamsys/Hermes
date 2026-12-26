using System.Collections.ObjectModel;
using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Chat list

    private async Task LoadThreads()
    {
        try
        {
            var list = await _core.Call<List<Conversation>>(CoreMethod.ThreadsList) ?? [];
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

    public Task LoadMoreThreads() => _core.Call(CoreMethod.ThreadsLoadMore);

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
                LoadRequests(more: false).Forget();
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
                LoadRequests(more: false).Forget();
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
            await _core.Call(CoreMethod.RequestsLoad, new { requestList = _requestTab, more });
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
        if (!await ChatAction(CoreMethod.RequestsAccept, new { threadID = chat.Id }, $"accepting {chat.Id}"))
        {
            return null;
        }
        Filter = ChatFilter.All;
        return chat;
    }

    /// <summary>Blocks the request's sender and deletes the request (blockRequest on macOS).</summary>
    public async Task BlockRequest(ConversationItem chat)
    {
        if (RequestSender(chat) is { } person && await ChatAction(CoreMethod.UsersBlock, new { userID = person.Id }, $"blocking {person.Id}"))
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
            var page = await _core.Call<MessagesPage>(CoreMethod.MessagesSearchAll, new { text = query, limit });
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
            found.AddRange(await _core.Call<List<Participant>>(CoreMethod.ContactsSearch, new { text = query }) ?? []);
            if (includeMessenger)
            {
                var more = await _core.Call<List<Participant>>(CoreMethod.ContactsSearchPeople, new { text = query }) ?? [];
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
            if (await _core.Call<Conversation>(CoreMethod.ThreadsOpen, new { userID = userId }) is not { } conversation)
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
            if (await _core.Call<Conversation>(CoreMethod.ThreadsCreateGroup, new { userIDs = userIds }) is not { } conversation)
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

    /// <summary>
    /// Logs out (ChatStore.logout on macOS): the core disconnects and deletes the account, its
    /// chats and the encrypted chats' device from this PC, then says it's logged out; the chats
    /// are forgotten here at once rather than when that event arrives. False if the core couldn't
    /// (it isn't running): then nothing was deleted, and the chats stay.
    /// </summary>
    public async Task<bool> Logout()
    {
        try
        {
            await _core.Call(CoreMethod.Logout);
        }
        catch (CoreException e)
        {
            Error = "Couldn't log out: " + e.Message;
            return false;
        }
        Forget();
        State = ConnectionState.LoggedOut;
        return true;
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
}
