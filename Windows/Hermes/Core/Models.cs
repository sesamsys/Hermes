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
    /// <summary>The chat takes a thread-wide @everyone tag.</summary>
    [JsonPropertyName("supportsEveryoneMention")] public bool SupportsEveryoneMention { get; set; }
    [JsonPropertyName("isEncrypted")] public bool IsEncrypted { get; set; }
    [JsonPropertyName("isMuted")] public bool IsMuted { get; set; }
    [JsonPropertyName("isMarketplace")] public bool IsMarketplace { get; set; }
    /// <summary>A message request: "mayKnow" or "spam". Not shown in the chat list.</summary>
    [JsonPropertyName("requestList")] public string? RequestList { get; set; }
    [JsonPropertyName("participants")] public List<Participant> Participants { get; set; } = [];
    /// <summary>Pinned messages' IDs, newest pin first.</summary>
    [JsonPropertyName("pinnedMessageIDs")] public List<string>? PinnedMessageIds { get; set; }
    /// <summary>
    /// The chat's Messenger theme for your bubbles: one "#rrggbb", or several for a gradient
    /// (top to bottom of the visible chat). Null for the default theme.
    /// </summary>
    [JsonPropertyName("bubbleColors")] public List<string>? BubbleColors { get; set; }
    /// <summary>The same, the dark variant's (when the theme has different ones).</summary>
    [JsonPropertyName("bubbleColorsDark")] public List<string>? BubbleColorsDark { get; set; }
    /// <summary>The theme's background and incoming bubbles (null for themes without any).</summary>
    [JsonPropertyName("theme")] public ChatThemeInfo? Theme { get; set; }
    /// <summary>The chat's own quick reaction (the button by the message field); null for the default like.</summary>
    [JsonPropertyName("quickEmoji")] public string? QuickEmoji { get; set; }
}

/// <summary>What a chat theme shows besides your bubbles, per appearance (apiTheme).</summary>
public sealed class ChatThemeInfo
{
    [JsonPropertyName("light")] public ChatThemeVariant Light { get; set; } = new();
    [JsonPropertyName("dark")] public ChatThemeVariant Dark { get; set; } = new();
}

/// <summary>
/// A theme's background picture (a signed link that expires after a few days; the ID stays,
/// so the file is kept by it), the colors around it, and the incoming bubbles' colors
/// ("#rrggbb", top to bottom) (apiThemeVariant).
/// </summary>
public sealed class ChatThemeVariant
{
    [JsonPropertyName("backgroundID")] public string? BackgroundId { get; set; }
    [JsonPropertyName("backgroundURL")] public string? BackgroundUrl { get; set; }
    [JsonPropertyName("backgroundColors")] public List<string>? BackgroundColors { get; set; }
    [JsonPropertyName("incomingColors")] public List<string>? IncomingColors { get; set; }
    [JsonPropertyName("incomingTextColor")] public string? IncomingTextColor { get; set; }
}

public static class AttachmentKind
{
    public const string Image = "image";
    public const string Gif = "gif";
    public const string Video = "video";
    public const string Audio = "audio";
    public const string Sticker = "sticker";
    public const string File = "file";
    public const string Link = "link";
    public const string Call = "call";
    public const string Poll = "poll";
    public const string Location = "location";
}

public sealed class Attachment
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("previewURL")] public string? PreviewUrl { get; set; }
    /// <summary>The file on this PC: a downloaded copy, or what you're sending.</summary>
    [JsonPropertyName("localPath")] public string? LocalPath { get; set; }
    [JsonPropertyName("width")] public int Width { get; set; }
    [JsonPropertyName("height")] public int Height { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("mimeType")] public string? MimeType { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    /// <summary>A shared post's description line.</summary>
    [JsonPropertyName("subtitle")] public string? Subtitle { get; set; }
    /// <summary>Where a shared post is from ("Instagram", a page), shown instead of the link's host.</summary>
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("call")] public CallInfo? Call { get; set; }
    [JsonPropertyName("poll")] public PollInfo? Poll { get; set; }
    [JsonPropertyName("location")] public LocationInfo? Location { get; set; }
}

public sealed class CallInfo
{
    [JsonPropertyName("isVideo")] public bool IsVideo { get; set; }
    /// <summary>"started", "ended" or "missed".</summary>
    [JsonPropertyName("outcome")] public string Outcome { get; set; } = "";
    /// <summary>Seconds, when known (encrypted chats).</summary>
    [JsonPropertyName("duration")] public int Duration { get; set; }
    /// <summary>Messenger's own wording of the duration, in regular chats.</summary>
    [JsonPropertyName("durationText")] public string? DurationText { get; set; }
}

/// <summary>A group chat's poll (apiPoll).</summary>
public sealed class PollInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("question")] public string? Question { get; set; }
    /// <summary>
    /// In the order they were added. The card only knows the first three until the votes are
    /// synced; then <see cref="MoreCount"/> is how many more there are.
    /// </summary>
    [JsonPropertyName("options")] public List<PollOption>? Options { get; set; }
    [JsonPropertyName("moreCount")] public int MoreCount { get; set; }
    /// <summary>Messenger's own wording of the card's button ("Vote", "Change vote"), for when the votes aren't known here.</summary>
    [JsonPropertyName("buttonTitle")] public string? ButtonTitle { get; set; }
    /// <summary>The votes are known here (the options have IDs, counts and voters).</summary>
    [JsonPropertyName("isComplete")] public bool IsComplete { get; set; }
}

public sealed class PollOption
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("voteCount")] public int VoteCount { get; set; }
    /// <summary>The share of the chat's members who voted for it.</summary>
    [JsonPropertyName("percent")] public int Percent { get; set; }
    [JsonPropertyName("voted")] public bool Voted { get; set; }
    /// <summary>Who voted for it; the card may only have their pictures.</summary>
    [JsonPropertyName("voters")] public List<Participant>? Voters { get; set; }
}

/// <summary>An option added while voting (apiNewPollOption), and whether you vote for it.</summary>
public sealed class NewPollOption
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("voted")] public bool Voted { get; set; }
}

public sealed class LocationInfo
{
    [JsonPropertyName("latitude")] public double Latitude { get; set; }
    [JsonPropertyName("longitude")] public double Longitude { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("address")] public string? Address { get; set; }
    [JsonPropertyName("live")] public bool Live { get; set; }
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
    [JsonPropertyName("isPinned")] public bool IsPinned { get; set; }
    /// <summary>Earlier versions of an edited message (oldest first), as far as Hermes saw them.</summary>
    [JsonPropertyName("previousTexts")] public List<string>? PreviousTexts { get; set; }
    /// <summary>People (or @everyone) tagged in the text.</summary>
    [JsonPropertyName("mentions")] public List<Mention>? Mentions { get; set; }
}

/// <summary>
/// A tag in a message's text ("@Anna"). Offset and Length count UTF-16 code units, as .NET
/// strings do (and NSString on macOS).
/// </summary>
public sealed class Mention
{
    [JsonPropertyName("offset")] public int Offset { get; set; }
    [JsonPropertyName("length")] public int Length { get; set; }
    /// <summary>The person tagged; null for the whole chat (@everyone).</summary>
    [JsonPropertyName("userID")] public string? UserId { get; set; }
}

public sealed class MessagesPage
{
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = [];
    [JsonPropertyName("hasMore")] public bool HasMore { get; set; }
}

/// <summary>The chat list's filters (ConversationFilter on macOS).</summary>
public enum ChatFilter { All, Unread, Messages, Groups, Marketplace, Requests }

/// <summary>Messenger's two request lists (requests.load's requestList, a chat's requestList).</summary>
public static class RequestTabs
{
    public const string MayKnow = "mayKnow";
    public const string Spam = "spam";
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

/// <summary>Someone else reacting to one of your messages, for a notification.</summary>
public sealed class ReactionEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("messageID")] public string MessageId { get; set; } = "";
    [JsonPropertyName("senderID")] public string SenderId { get; set; } = "";
    [JsonPropertyName("emoji")] public string Emoji { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("messageText")] public string? MessageText { get; set; }
}

/// <summary>
/// A call signal (apiIncomingCallEvent): ringing when it starts (with the caller), and the same
/// ID once it stops ringing (answered, declined, or given up).
/// </summary>
public sealed class IncomingCallEvent
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("callerID")] public string CallerId { get; set; } = "";
    [JsonPropertyName("isVideo")] public bool IsVideo { get; set; }
    /// <summary>Milliseconds since 1970.</summary>
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("isRinging")] public bool IsRinging { get; set; }
}

/// <summary>Someone else read the chat up to <see cref="Timestamp"/> (apiReadReceiptEvent).</summary>
public sealed class ReadReceiptEvent
{
    [JsonPropertyName("threadID")] public string ThreadId { get; set; } = "";
    [JsonPropertyName("readerID")] public string ReaderId { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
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

/// <summary>messages.fetchOlder: how many messages one page of Messenger's history added.</summary>
public sealed class FetchOlderResult
{
    [JsonPropertyName("fetched")] public int Fetched { get; set; }
    [JsonPropertyName("hasMore")] public bool HasMore { get; set; }
}

/// <summary>{path}: media.download's file, threads.browserPath's page on facebook.com.</summary>
public sealed class PathResult
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
}

public sealed class SignInEvent
{
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("error")] public string? Error { get; set; }
}
