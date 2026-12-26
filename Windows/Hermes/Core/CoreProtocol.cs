namespace Hermes.Core;

/// <summary>The requests hermesd answers (LibHermes/api.go): the method names of its JSON lines.</summary>
public static class CoreMethod
{
    public const string Log = "log";
    public const string Logout = "logout";
    public const string AppSetActive = "app.setActive";
    public const string ContactsSearch = "contacts.search";
    public const string ContactsSearchPeople = "contacts.searchPeople";
    public const string HistoryFetch = "history.fetch";
    public const string HistoryOlder = "history.older";
    public const string HistoryRestore = "history.restore";
    public const string HistoryStatus = "history.status";
    public const string MediaDownload = "media.download";
    public const string MessagesEdit = "messages.edit";
    public const string MessagesFetchOlder = "messages.fetchOlder";
    public const string MessagesList = "messages.list";
    public const string MessagesPinned = "messages.pinned";
    public const string MessagesReact = "messages.react";
    public const string MessagesSearch = "messages.search";
    public const string MessagesSearchAll = "messages.searchAll";
    public const string MessagesSend = "messages.send";
    public const string MessagesSendMedia = "messages.sendMedia";
    public const string MessagesSetPinned = "messages.setPinned";
    public const string MessagesUnsend = "messages.unsend";
    public const string PollsCreate = "polls.create";
    public const string PollsVote = "polls.vote";
    public const string RequestsAccept = "requests.accept";
    public const string RequestsLoad = "requests.load";
    public const string SigninStart = "signin.start";
    public const string ThreadsAddParticipants = "threads.addParticipants";
    public const string ThreadsBrowserPath = "threads.browserPath";
    public const string ThreadsCreateGroup = "threads.createGroup";
    public const string ThreadsDelete = "threads.delete";
    public const string ThreadsFetchExtras = "threads.fetchExtras";
    public const string ThreadsLeave = "threads.leave";
    public const string ThreadsList = "threads.list";
    public const string ThreadsLoadMore = "threads.loadMore";
    public const string ThreadsMarkRead = "threads.markRead";
    public const string ThreadsMute = "threads.mute";
    public const string ThreadsOpen = "threads.open";
    public const string ThreadsRefreshTheme = "threads.refreshTheme";
    public const string ThreadsRefreshThemeAssets = "threads.refreshThemeAssets";
    public const string ThreadsRename = "threads.rename";
    public const string ThreadsResync = "threads.resync";
    public const string ThreadsSetUnread = "threads.setUnread";
    public const string ThreadsTyping = "threads.typing";
    public const string UsersBlock = "users.block";
}

/// <summary>The events hermesd sends (LibHermes/api.go), by name.</summary>
public static class CoreEvent
{
    public const string State = "state";
    public const string Thread = "thread";
    public const string ThreadRemoved = "threadRemoved";
    public const string Message = "message";
    public const string Reaction = "reaction";
    public const string HistoryMessage = "historyMessage";
    public const string MessageRemoved = "messageRemoved";
    public const string PendingResolved = "pendingResolved";
    public const string Typing = "typing";
    public const string IncomingCall = "incomingCall";
    public const string ReadReceipt = "readReceipt";
    public const string Signin = "signin";
}
