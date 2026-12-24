using System.Text.Json.Serialization;

namespace Hermes.Core;

// The JSON shapes of LibHermes/api.go that this client uses (the macOS app's copy is
// App/Core/Models.swift). Keep them in sync with api.go; fields the client doesn't use
// yet are left out and ignored when decoding.

public sealed class Account
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("avatarURL")] public string? AvatarUrl { get; set; }
}

public sealed class Participant
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("avatarURL")] public string? AvatarUrl { get; set; }
    [JsonPropertyName("readWatermark")] public long ReadWatermark { get; set; }
    /// <summary>What Messenger's people search says about someone ("Friends", a mutual friend).</summary>
    [JsonPropertyName("detail")] public string? Detail { get; set; }
}

public sealed class Conversation
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("avatarURL")] public string? AvatarUrl { get; set; }
    [JsonPropertyName("snippet")] public string Snippet { get; set; } = "";
    [JsonPropertyName("snippetSenderID")] public string? SnippetSenderId { get; set; }
    [JsonPropertyName("snippetUnsent")] public bool SnippetUnsent { get; set; }
    [JsonPropertyName("lastActivity")] public long LastActivity { get; set; }
    [JsonPropertyName("unreadCount")] public int UnreadCount { get; set; }
    [JsonPropertyName("isGroup")] public bool IsGroup { get; set; }
    [JsonPropertyName("isEncrypted")] public bool IsEncrypted { get; set; }
    [JsonPropertyName("isMuted")] public bool IsMuted { get; set; }
    /// <summary>A message request: "mayKnow" or "spam". Not shown in the chat list.</summary>
    [JsonPropertyName("requestList")] public string? RequestList { get; set; }
    [JsonPropertyName("participants")] public List<Participant> Participants { get; set; } = [];
}

public sealed class Attachment
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
}

public sealed class Reaction
{
    [JsonPropertyName("senderID")] public string SenderId { get; set; } = "";
    [JsonPropertyName("emoji")] public string Emoji { get; set; } = "";
}

public sealed class Reply
{
    [JsonPropertyName("messageID")] public string MessageId { get; set; } = "";
    [JsonPropertyName("senderID")] public string? SenderId { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class ChatMessage
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("senderID")] public string SenderId { get; set; } = "";
    [JsonPropertyName("isFromMe")] public bool IsFromMe { get; set; }
    [JsonPropertyName("isSystem")] public bool IsSystem { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("attachments")] public List<Attachment> Attachments { get; set; } = [];
    [JsonPropertyName("replyTo")] public Reply? ReplyTo { get; set; }
    [JsonPropertyName("reactions")] public List<Reaction> Reactions { get; set; } = [];
    /// <summary>"pending" or "sent"; the client sets "failed" when a send fails.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("isUnsent")] public bool IsUnsent { get; set; }
    [JsonPropertyName("isEdited")] public bool IsEdited { get; set; }
    [JsonPropertyName("pendingID")] public string? PendingId { get; set; }
}

public sealed class MessagesPage
{
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = [];
    [JsonPropertyName("hasMore")] public bool HasMore { get; set; }
}

public static class ConnectionState
{
    public const string LoggedOut = "loggedOut";
    public const string Connecting = "connecting";
    public const string Connected = "connected";
    public const string Disconnected = "disconnected";
}

public sealed class StateEvent
{
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("account")] public Account? Account { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class PendingResolvedEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("pendingID")] public string PendingId { get; set; } = "";
    [JsonPropertyName("messageID")] public string? MessageId { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

public sealed class ThreadRemovedEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
}

public sealed class MessageRemovedEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("messageID")] public string MessageId { get; set; } = "";
}

public sealed class TypingEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("senderID")] public string SenderId { get; set; } = "";
    [JsonPropertyName("isTyping")] public bool IsTyping { get; set; }
}

// Encrypted history (LibHermes/secure_history.go).

public sealed class HistoryStatus
{
    /// <summary>The backup is unlocked: history.fetch and history.older work.</summary>
    [JsonPropertyName("ready")] public bool Ready { get; set; }
    /// <summary>Unlocking it needs the Messenger PIN (history.restore).</summary>
    [JsonPropertyName("needsPIN")] public bool NeedsPin { get; set; }
}

public sealed class HistoryPage
{
    [JsonPropertyName("fetched")] public int Fetched { get; set; }
    [JsonPropertyName("received")] public int Received { get; set; }
    [JsonPropertyName("hasMore")] public bool HasMore { get; set; }
    [JsonPropertyName("nextBefore")] public long NextBefore { get; set; }
    [JsonPropertyName("repairPending")] public bool RepairPending { get; set; }
}

// hermesd's own sign-in requests (LibHermes/cmd/hermesd/signin.go).

public sealed class SignInStarted
{
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("requestID")] public string RequestId { get; set; } = "";
}

public static class SignInState
{
    public const string Complete = "complete";
    public const string RestartRequired = "restartRequired";
    public const string Expired = "expired";
    public const string Failed = "failed";
}

public sealed class SignInEvent
{
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("error")] public string? Error { get; set; }
}
