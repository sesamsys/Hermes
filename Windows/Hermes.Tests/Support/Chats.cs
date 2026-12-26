using Hermes.Core;

namespace Hermes.Tests.Support;

internal static class Chats
{
    public static Conversation Chat(string id, long lastActivity, string? name = null, bool group = false,
        int unread = 0, string? request = null) => new()
    {
        Id = id,
        Name = name ?? "Chat " + id,
        LastActivity = lastActivity,
        IsGroup = group,
        UnreadCount = unread,
        RequestList = request,
    };

    public static object State(string state, Account? account = null) => new StateEvent { State = state, Account = account };
}
