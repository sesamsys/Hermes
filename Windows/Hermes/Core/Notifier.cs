using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Hermes.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Hermes.Core;

/// <summary>
/// Windows notifications for new messages and reactions, with Reply and Mark as Read
/// (App/Core/Notifier.swift). A chat's notifications are removed once it's read, here or on
/// another device. UI thread, except NotificationInvoked, which is passed to it.
/// </summary>
public sealed class Notifier
{
    /// <summary>Messages older than this aren't news (backfill, history).</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);
    private const int MaxNotified = 2000;

    private readonly ChatStore _store;
    private readonly ICoreClient _core;
    private readonly DispatcherQueue _ui;
    private readonly DateTimeOffset _launched = DateTimeOffset.Now;
    private readonly HashSet<string> _notified = [];       // message IDs and reaction keys
    private readonly Queue<string> _notifiedOrder = new();
    private readonly HashSet<string> _notifiedThreads = []; // chats with notifications up
    private bool _registered;

    public Notifier(ChatStore store, ICoreClient core, DispatcherQueue ui)
    {
        _store = store;
        _core = core;
        _ui = ui;
        _store.MessageArrived += Handle;
        _store.ReactionArrived += Handle;
        _store.CallSignal += call => Handle(call).Forget();
        _store.ConversationsChanged += ClearRead;
        _store.PropertyChanged += StoreChanged;
    }

    /// <summary>
    /// Registers with Windows (before the window shows, so a click on a notification while the
    /// app wasn't running reaches it). Unpackaged apps give their name and icon here.
    /// </summary>
    public void Register()
    {
        if (!AppNotificationManager.IsSupported())
        {
            _core.Log("Windows: notifications aren't supported here");
            return;
        }
        AppNotificationManager.Default.NotificationInvoked += (_, args) => _ui.TryEnqueue(() => Invoked(args));
        try
        {
            var icon = new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Hermes.png"));
            AppNotificationManager.Default.Register("Hermes", icon);
            _registered = true;
        }
        catch (Exception e)
        {
            _core.Log("Windows: registering for notifications failed: " + e.Message);
        }
    }

    /// <summary>The app is quitting: clicks on its notifications start it again.</summary>
    public void Unregister()
    {
        if (_registered)
        {
            AppNotificationManager.Default.Unregister();
            _registered = false;
        }
    }

    // MARK: - Posting

    private void Handle(ChatMessage message)
    {
        if (message.IsFromMe || message.IsSystem || message.IsUnsent || !string.IsNullOrEmpty(message.PendingId) ||
            !IsNew(message.Timestamp) || !Remember(message.Id))
        {
            return;
        }
        // Only listed chats (not archived, requests or spam), not muted, not on screen.
        if (_store.Find(message.ThreadId) is not { } chat || chat.Conversation.IsMuted || _store.IsShowing(message.ThreadId))
        {
            return;
        }
        var sender = chat.Conversation.Participants.FirstOrDefault(p => p.Id == message.SenderId);
        var senderName = sender?.Name is { Length: > 0 } n ? n : chat.Name;
        var body = Body(message);
        Post(chat, senderName, sender?.AvatarUrl ?? chat.Conversation.AvatarUrl, body, message.Id).Forget();
    }

    private void Handle(ReactionEvent reaction)
    {
        if (!IsNew(reaction.Timestamp) || !Remember($"{reaction.MessageId}|{reaction.SenderId}|{reaction.Emoji}"))
        {
            return;
        }
        if (_store.Find(reaction.ThreadId) is not { } chat || chat.Conversation.IsMuted || _store.IsShowing(reaction.ThreadId))
        {
            return;
        }
        var sender = chat.Conversation.Participants.FirstOrDefault(p => p.Id == reaction.SenderId);
        var text = (reaction.MessageText ?? "").Trim().ReplaceLineEndings(" ");
        var quoted = text.Length > 60 ? text[..60] + "…" : text;
        var body = quoted.Length == 0
            ? $"Reacted {reaction.Emoji} to your message"
            : $"Reacted {reaction.Emoji} to “{quoted}”";
        Post(chat, sender?.Name is { Length: > 0 } n ? n : chat.Name, sender?.AvatarUrl, body,
            $"reaction-{reaction.MessageId}-{reaction.SenderId}").Forget();
    }

    // MARK: - Incoming calls (CallManager and IncomingCallPanel on macOS)

    /// <summary>How long a call rings here at most (the core's signal that it stopped may not come).</summary>
    private static readonly TimeSpan RingFor = TimeSpan.FromSeconds(45);
    private string? _ringing;

    /// <summary>
    /// A ringing call: Windows' incoming call notification (it stays, and rings until it's
    /// gone), with Open Messenger (it's answered in the browser) and Dismiss. Removed when the
    /// call stops ringing, or after 45 seconds.
    /// </summary>
    private async Task Handle(IncomingCallEvent call)
    {
        if (!call.IsRinging)
        {
            if (call.Id == _ringing)
            {
                StopRinging();
            }
            return;
        }
        if (call.Id == _ringing || !_registered)
        {
            return;
        }
        StopRinging();
        _ringing = call.Id;
        var (name, avatarUrl) = _store.Caller(call);
        _core.Log($"Windows: {(call.IsVideo ? "video" : "audio")} call ringing in {call.ThreadId}");
        var builder = new AppNotificationBuilder()
            .SetScenario(AppNotificationScenario.IncomingCall)
            .AddArgument("action", "open")
            .AddArgument("threadID", call.ThreadId)
            .AddText(name)
            .AddText(call.IsVideo ? "Video call · answer in your browser" : "Audio call · answer in your browser")
            .AddButton(new AppNotificationButton("Open Messenger")
                .AddArgument("action", call.IsVideo ? "videoCall" : "audioCall")
                .AddArgument("threadID", call.ThreadId))
            .AddButton(new AppNotificationButton("Dismiss")
                .AddArgument("action", "dismissCall")
                .AddArgument("threadID", call.ThreadId));
        if (await NotificationPictures.Local(avatarUrl) is { } picture)
        {
            builder.SetAppLogoOverride(picture, AppNotificationImageCrop.Circle);
        }
        if (_ringing != call.Id)
        {
            return; // It stopped meanwhile.
        }
        var notification = builder.BuildNotification();
        notification.Tag = Short("call-" + call.Id);
        notification.Group = "calls";
        try
        {
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception e)
        {
            _core.Log("Windows: showing the incoming call failed: " + e.Message);
            _ringing = null;
            return;
        }
        await Task.Delay(RingFor);
        if (_ringing == call.Id)
        {
            StopRinging();
        }
    }

    private void StopRinging()
    {
        if (_ringing is { } id && _registered)
        {
            _ = AppNotificationManager.Default.RemoveByTagAndGroupAsync(Short("call-" + id), "calls");
        }
        _ringing = null;
    }

    /// <summary>A group's message is titled with the group, then "Sender: text".</summary>
    private async Task Post(ConversationItem chat, string senderName, string? avatarUrl, string body, string id)
    {
        if (!_registered)
        {
            return;
        }
        var group = chat.Conversation.IsGroup;
        var builder = new AppNotificationBuilder()
            .AddArgument("action", "open")
            .AddArgument("threadID", chat.Id)
            .AddText(group ? chat.Name : senderName)
            .AddText(group ? $"{senderName}: {body}" : body)
            .AddTextBox("reply", "Reply", "")
            .AddButton(new AppNotificationButton("Reply")
                .AddArgument("action", "reply")
                .AddArgument("threadID", chat.Id)
                .SetInputId("reply"))
            .AddButton(new AppNotificationButton("Mark as Read")
                .AddArgument("action", "markRead")
                .AddArgument("threadID", chat.Id));
        if (await NotificationPictures.Local(avatarUrl) is { } picture)
        {
            builder.SetAppLogoOverride(picture, AppNotificationImageCrop.Circle);
        }
        // Read meanwhile (here or elsewhere), or now on screen.
        if (_store.IsShowing(chat.Id))
        {
            return;
        }
        var notification = builder.BuildNotification();
        // Windows allows 64 characters for each: thread IDs fit, message IDs are hashed.
        notification.Group = Short(chat.Id);
        notification.Tag = Short(id);
        try
        {
            AppNotificationManager.Default.Show(notification);
            _notifiedThreads.Add(chat.Id);
        }
        catch (Exception e)
        {
            _core.Log("Windows: showing a notification failed: " + e.Message);
        }
    }

    private bool IsNew(long milliseconds)
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        return at > _launched.AddSeconds(-30) && DateTimeOffset.Now - at < MaxAge;
    }

    /// <summary>Edits and other updates send the same message again: notified once.</summary>
    private bool Remember(string key)
    {
        if (!_notified.Add(key))
        {
            return false;
        }
        _notifiedOrder.Enqueue(key);
        if (_notifiedOrder.Count > MaxNotified)
        {
            _notified.Remove(_notifiedOrder.Dequeue());
        }
        return true;
    }

    /// <summary>What a message says, also without text (Notifier.body on macOS).</summary>
    public static string Body(ChatMessage message)
    {
        if (message.Text is { Length: > 0 } text)
        {
            return text.ReplaceLineEndings(" ");
        }
        var attachments = message.Attachments ?? [];
        if (attachments.FirstOrDefault() is not { } first)
        {
            return "Sent a message";
        }
        return first.Kind switch
        {
            AttachmentKind.Image => attachments.Count > 1 ? $"Sent {attachments.Count} photos" : "Sent a photo",
            AttachmentKind.Gif => "Sent a GIF",
            AttachmentKind.Video => "Sent a video",
            AttachmentKind.Audio => "Sent a voice message",
            AttachmentKind.Sticker => "Sent a sticker",
            AttachmentKind.File => "Sent a file",
            AttachmentKind.Link => first.Url ?? "Sent a link",
            AttachmentKind.Call => first.Call?.Outcome == "missed"
                ? first.Call.IsVideo ? "Missed video call" : "Missed audio call"
                : first.Call?.IsVideo == true ? "Video call" : "Audio call",
            AttachmentKind.Poll => first.Poll?.Question is { Length: > 0 } q ? "📊 " + q : "Created a poll",
            AttachmentKind.Location => "📍 " + (first.Location?.Name is { Length: > 0 } place ? place : "Shared a location"),
            _ => "Sent a message",
        };
    }

    private static string Short(string id) =>
        id.Length <= 64 ? id : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32];

    // MARK: - Removing

    /// <summary>Removes the notifications of chats that were read (here or on any other device) or are gone.</summary>
    private void ClearRead()
    {
        if (_notifiedThreads.Count == 0)
        {
            return;
        }
        foreach (var threadId in _notifiedThreads.ToList())
        {
            if (_store.Find(threadId) is { Conversation.UnreadCount: > 0 })
            {
                continue;
            }
            Clear(threadId);
        }
    }

    /// <summary>Opening a chat clears its notifications.</summary>
    private void StoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatStore.OpenChat) && _store.OpenChat is { } open)
        {
            Clear(open.Id);
        }
        else if (e.PropertyName == nameof(ChatStore.State) && _store.State == ConnectionState.LoggedOut && _registered)
        {
            _notifiedThreads.Clear();
            _ = AppNotificationManager.Default.RemoveAllAsync();
        }
    }

    private void Clear(string threadId)
    {
        if (_notifiedThreads.Remove(threadId) && _registered)
        {
            _ = AppNotificationManager.Default.RemoveByGroupAsync(Short(threadId));
        }
    }

    // MARK: - Clicks and actions

    /// <summary>A notification was clicked, or Reply / Mark as Read chosen (also one that started the app).</summary>
    public void Invoked(AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue("threadID", out var threadId) || threadId.Length == 0)
        {
            return;
        }
        args.Arguments.TryGetValue("action", out var action);
        _core.Log($"Windows: notification {action ?? "open"} for {threadId}");
        switch (action)
        {
            case "reply":
                var text = args.UserInput.TryGetValue("reply", out var typed) ? typed.Trim() : "";
                if (text.Length > 0)
                {
                    Reply(threadId, text).Forget();
                }
                break;
            case "markRead":
                WhenReady(() => _store.MarkRead(threadId)).Forget();
                break;
            case "audioCall" or "videoCall":
                StopRinging();
                _store.StartCall(threadId, video: action == "videoCall").Forget();
                break;
            case "dismissCall":
                StopRinging();
                break;
            default:
                App.BringToFront();
                WhenReady(() => _store.RequestOpen(threadId)).Forget();
                break;
        }
    }

    /// <summary>Sends the reply; answering reads the chat (as on macOS).</summary>
    private async Task Reply(string threadId, string text)
    {
        if (await _store.SendTo(threadId, text))
        {
            _store.MarkRead(threadId);
        }
    }

    /// <summary>
    /// Runs once the chat list is there (a click can start the app). Gives up after a minute.
    /// </summary>
    private async Task WhenReady(Action action)
    {
        for (var waited = 0; waited < 120 && (_store.State != ConnectionState.Connected || _store.Conversations.Count == 0); waited++)
        {
            await Task.Delay(500);
        }
        action();
    }
}
