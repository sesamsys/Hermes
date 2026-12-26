using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Windows.ApplicationModel.DataTransfer;
using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using InputScope = Microsoft.UI.Xaml.Input.InputScope;
using InputScopeName = Microsoft.UI.Xaml.Input.InputScopeName;
using InputScopeNameValue = Microsoft.UI.Xaml.Input.InputScopeNameValue;

namespace Hermes.Views;

/// <summary>The chat list and the open chat (MainWindowController, ConversationListViewController
/// and ChatViewController on macOS).</summary>
public sealed partial class ChatsView : UserControl
{
    private ScrollViewer? _messageScroller;
    private ScrollViewer? _listScroller;
    private bool _loadingMoreChats;
    private bool _typing;
    // Scrolling the open chat: stay at the newest message unless you scroll up.
    private bool _followEnd = true;
    private bool _settled;   // the chat finished opening at its end; older pages may load now
    private int _openCount;  // which opening is current

    public ChatsView(ChatStore store)
    {
        Store = store;
        InitializeComponent();
        Store.Messages.CollectionChanged += MessagesChanged;
        Staged.CollectionChanged += (_, _) =>
        {
            StagedList.Visibility = Staged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSendButton();
        };
        // A click on a notification.
        Store.OpenRequested += chat =>
        {
            ChatSearch.Text = "";
            Show(chat);
        };
        // The list is collapsed until a chat opens, and has no ScrollViewer before that: it's
        // looked for again whenever it's needed (EnsureMessageScroller), not only now.
        MessageList.Loaded += (_, _) => EnsureMessageScroller();
        MessageList.LayoutUpdated += (_, _) =>
        {
            if (_messageScroller is null && MessageList.Visibility == Visibility.Visible)
            {
                EnsureMessageScroller();
            }
        };
        ConversationList.Loaded += (_, _) =>
        {
            if (_listScroller is null && FindScroller(ConversationList) is { } scroller)
            {
                _listScroller = scroller;
                scroller.ViewChanged += ListScrolled;
            }
        };
        // The open chat's theme follows the chat and the appearance.
        Store.OpenChatUpdated += ApplyTheme;
        Store.OpenChatUpdated += CancelRecordingIfAnotherChat;
        ActualThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    // MARK: - Chat theme (ChatTheme.cs)

    private string? _backdropId;
    private bool _backdropShown;
    private bool _backdropLoading;
    private string? _backdropFailedUrl;

    private string? _themedChatId;

    private void ApplyTheme()
    {
        // Another chat: what was playing there stops.
        if (Store.OpenChat?.Id != _themedChatId)
        {
            _themedChatId = Store.OpenChat?.Id;
            VoicePlayer.Shared.Stop();
            _chatShown = System.Diagnostics.Stopwatch.StartNew();
            _arriving.Clear();
        }
        ChatTheme.Set(Store.OpenChat?.Conversation, ActualTheme == ElementTheme.Dark);
        var variant = Store.OpenChat is null ? null : ChatTheme.Background;
        ChatBackdrop.Visibility = variant is null ? Visibility.Collapsed : Visibility.Visible;
        var colors = ChatTheme.Parse(variant?.BackgroundColors);
        BackdropColors.Fill = colors.Count switch
        {
            0 => null,
            1 => new SolidColorBrush(colors[0]),
            // Top to bottom.
            _ => new LinearGradientBrush { GradientStops = ChatTheme.Stops(colors), StartPoint = new(0.5, 0), EndPoint = new(0.5, 1) },
        };
        ShowBackdropPicture(variant).Forget();
        // The quick reaction and its color follow the chat and its theme.
        UpdateSendButton();
    }

    /// <summary>The theme's picture, once it's on disk; the same one doesn't blink when the chat updates.</summary>
    private async Task ShowBackdropPicture(Core.ChatThemeVariant? variant)
    {
        var id = variant?.BackgroundId;
        var url = variant?.BackgroundUrl;
        // Shown (or loading) already; or it failed with this link (a fresh one is tried).
        if (id == _backdropId && (_backdropShown || _backdropLoading || url == _backdropFailedUrl))
        {
            return;
        }
        if (id != _backdropId)
        {
            _backdropId = id;
            _backdropShown = false;
            _backdropLoading = false;
            _backdropFailedUrl = null;
            BackdropImage.Opacity = 0;
            BackdropImage.Source = null;
        }
        if (string.IsNullOrEmpty(id))
        {
            return;
        }
        _backdropLoading = true;
        var image = await ThemeBackgrounds.Image(id, url, ChatTheme.ThreadId, Store.RefreshThemeAssets);
        if (_backdropId != id)
        {
            return;
        }
        _backdropLoading = false;
        if (image is null)
        {
            _backdropFailedUrl = url;
            return;
        }
        _backdropShown = true;
        BackdropImage.Source = image;
        BackdropImage.Opacity = 1;
    }

    public ChatStore Store { get; }

    /// <summary>Files added to the message being written.</summary>
    public ObservableCollection<StagedFile> Staged { get; } = [];

    // x:Bind helpers.
    public static bool HasText(string? text) => !string.IsNullOrEmpty(text);
    public static Visibility VisibleIfText(string? text) => HasText(text) ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfNull(object? value) => value is null ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfNotNull(object? value) => value is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>The chat's messages: a chat is open and Find in Chat isn't showing results.</summary>
    public static Visibility VisibleIfChat(object? chat, bool searching) =>
        chat is not null && !searching ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility VisibleIfTextAndNotSearching(string? text, bool searching) =>
        HasText(text) && !searching ? Visibility.Visible : Visibility.Collapsed;

    private async void ConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = ConversationList.SelectedItem as ConversationItem;
        if (selected == Store.OpenChat)
        {
            return; // Selected again after a move.
        }
        if (selected is null && Store.OpenChat is { } open)
        {
            // The open chat moved in the list (a new message, read on another device), or the
            // filter changed: the selection drops, but the chat stays open, and is selected
            // again if it's in the list.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (Store.OpenChat == open && ConversationList.SelectedItem is null && Store.IsListed(open))
                {
                    ConversationList.SelectedItem = open;
                    // Follow it to its new place (the top, after a message).
                    ConversationList.ScrollIntoView(open);
                }
            });
            return;
        }
        StopTyping();
        Viewer.Close();
        CloseFind(focusCompose: false);
        Compose.Text = "";
        Staged.Clear();
        var opening = ++_openCount;
        _settled = false;
        SetFollowEnd(true);
        await Store.Open(ConversationList.SelectedItem as ConversationItem);
        if (opening != _openCount)
        {
            return; // Another chat was chosen meanwhile.
        }
        // Opened from a message the search box found: Find in Chat for the same text.
        if (_findAfterOpen is { } findText)
        {
            _findAfterOpen = null;
            StartFind(findText);
        }
        ScrollToEnd();
        if (Store.OpenChat is { } chat)
        {
            // What's on screen, to compare with what the store loaded.
            Store.LogView($"Windows: chat {chat.Id} list shows {MessageList.Items.Count} items, " +
                          $"visible: {MessageList.Visibility}, height: {MessageList.ActualHeight:0}");
        }
        Compose.Focus(FocusState.Programmatic);
        // Rows get their real heights as they're shown, which can move the end: go there again
        // once that has settled, and only then let scrolling to the top load older messages.
        // (A delay, not a DispatcherQueueTimer: one only this method referred to could be
        // collected before it fired, and the chat then never settled.)
        await Task.Delay(600);
        if (opening == _openCount)
        {
            if (_followEnd)
            {
                ScrollToEnd();
            }
            _settled = true;
        }
    }

    // MARK: - Scrolling

    private void MessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems?[0] is not MessageItem item)
        {
            return;
        }
        var atEnd = e.NewStartingIndex == Store.Messages.Count - 1;
        if (atEnd && IsArriving(item))
        {
            _arriving.Add(item);
        }
        // At the bottom, the list keeps the newest message in view by itself (scrolling as well
        // jumped twice: a flicker). Scrolled up, your own message brings you down to it.
        if (atEnd && !_followEnd && item.IsFromMe)
        {
            SetFollowEnd(true);
            ScrollToEnd();
        }
    }

    /// <summary>The chat's ScrollViewer, once the list has one (its scrolling then loads older messages).</summary>
    private ScrollViewer? EnsureMessageScroller()
    {
        if (_messageScroller is null && FindScroller(MessageList) is { } scroller)
        {
            _messageScroller = scroller;
            scroller.ViewChanged += MessageScrolled;
            Store.LogView("Windows: watching the chat's scrolling");
        }
        return _messageScroller;
    }

    private bool IsNearBottom() =>
        EnsureMessageScroller() is not { } scroller || scroller.ScrollableHeight - scroller.VerticalOffset < 120;

    /// <summary>
    /// At the end, the list keeps the newest message in view as rows change size and messages
    /// arrive; scrolled up, it keeps what you're reading in place while older pages are added above.
    /// </summary>
    private void SetFollowEnd(bool follow)
    {
        _followEnd = follow;
        var mode = follow ? ItemsUpdatingScrollMode.KeepLastItemInView : ItemsUpdatingScrollMode.KeepItemsInView;
        // Only on a change: setting it lays the list out again.
        if (MessageList.ItemsPanelRoot is ItemsStackPanel panel && panel.ItemsUpdatingScrollMode != mode)
        {
            panel.ItemsUpdatingScrollMode = mode;
        }
    }

    private void ScrollToEnd()
    {
        if (Store.Messages.Count == 0)
        {
            return;
        }
        MessageList.ScrollIntoView(Store.Messages[^1]);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => EnsureMessageScroller()?.ChangeView(null, _messageScroller!.ScrollableHeight, null, true));
    }

    /// <summary>Scrolling only decides whether the list follows the newest message.</summary>
    private void MessageScrolled(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        // Not while an older page loads: a short chat is at its bottom and top at once, and
        // following the end then would jump to the newest message as the page is added.
        if (_messageScroller is not null && _settled && !e.IsIntermediate && !Store.IsLoadingOlder)
        {
            SetFollowEnd(IsNearBottom());
        }
    }

    /// <summary>
    /// Load Earlier Messages, at the top of the chat: one page. The list stays at the top, so the
    /// page shows from its oldest message, with the button above it for the next one; nothing is
    /// moved for you (loading as you scroll, as on macOS, kept fighting the list's own scrolling).
    /// </summary>
    private async void LoadOlder_Click(object sender, RoutedEventArgs e)
    {
        SetFollowEnd(false);
        await Store.LoadOlder();
    }

    // MARK: - The app's menu (⋯ above the chat list)

    private void CheckForUpdates_Click(object sender, RoutedEventArgs e) => App.CheckForUpdates().Forget();

    private void About_Click(object sender, RoutedEventArgs e) => App.ShowAbout().Forget();

    /// <summary>Log Out names the account, as on macOS.</summary>
    private void AppMenu_Opening(object sender, object e)
    {
        LogOutItem.Text = Store.Account is { Name.Length: > 0 } account ? $"Log Out {account.Name}…" : "Log Out…";
        LogOutItem.IsEnabled = Store.Account is not null;
    }

    /// <summary>Asks first: logging out deletes the account and its chats from this PC (AppDelegate.logOut on macOS).</summary>
    private void LogOut_Click(object sender, RoutedEventArgs e) =>
        Confirm($"Log out of {(Store.Account is { Name.Length: > 0 } account ? account.Name : "Messenger")}?",
            "The account and its chats are removed from this PC. To use it again, sign in again, then restore your encrypted chats with your PIN.",
            "Log Out",
            async () =>
            {
                if (!await Store.Logout())
                {
                    return false;
                }
                AppData.ForgetAccount();
                return true;
            }).Forget();

    // MARK: - Calls (in the browser, as on macOS)

    private void AudioCall_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat)
        {
            Store.StartCall(chat.Id, video: false).Forget();
        }
    }

    private void VideoCall_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat)
        {
            Store.StartCall(chat.Id, video: true).Forget();
        }
    }

    /// <summary>Call Back on a call in the chat (CallCardView on macOS).</summary>
    private void CallBack_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsCall: true } item)
        {
            Store.StartCall(item.Message.ThreadId, video: item.Attachment.Call?.IsVideo == true).Forget();
        }
    }

    // MARK: - Refresh (Ctrl+R, F5; Conversation › Refresh on macOS)

    private void Refresh_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Refresh_Click(sender, new RoutedEventArgs());
    }

    private bool _refreshing;

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is null || _refreshing)
        {
            return;
        }
        _refreshing = true;
        var opening = ++_openCount;
        _settled = false;
        SetFollowEnd(true);
        try
        {
            await Store.Refresh();
        }
        finally
        {
            _refreshing = false;
        }
        if (opening != _openCount)
        {
            return;
        }
        ScrollToEnd();
        // As when a chat opens: once the rows have their heights, at the end again, then
        // scrolling to the top may load older messages.
        await Task.Delay(600);
        if (opening == _openCount)
        {
            ScrollToEnd();
            _settled = true;
        }
    }

    private async void ListScrolled(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_listScroller is not { } scroller || _loadingMoreChats || scroller.ScrollableHeight - scroller.VerticalOffset > 400)
        {
            return;
        }
        _loadingMoreChats = true;
        try
        {
            // New chats (or requests) arrive as "thread" events.
            if (Store.ShowsRequests)
            {
                await Store.LoadRequests(more: true);
            }
            else
            {
                await Store.LoadMoreThreads();
            }
        }
        catch (Core.CoreException)
        {
            // Nothing more to load, or not connected; scrolling again tries again.
        }
        finally
        {
            _loadingMoreChats = false;
        }
    }

    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        if (root is ScrollViewer scroller)
        {
            return scroller;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindScroller(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    // MARK: - Composing

    private void Compose_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // The @mention list takes ↑/↓, Enter, Tab and Escape while it's open.
        if (MentionKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == VirtualKey.Escape && Store.HasBanner)
        {
            e.Handled = true;
            CancelBanner();
            return;
        }
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }
        // Shift+Enter is a new line; Enter sends.
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (!shift)
        {
            e.Handled = true;
            Send().Forget();
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_sendButtonSends)
        {
            Send().Forget();
        }
        else
        {
            SendQuickReaction();
        }
        Compose.Focus(FocusState.Programmatic);
    }

    private async Task Send()
    {
        if (Store.Editing is { } edited)
        {
            // Enter saves the edit; what you were writing before comes back.
            var newText = Compose.Text.Trim();
            FinishEditing();
            if (await Store.SaveEdit(edited, newText) is { } problem)
            {
                await ShowMessage("The message couldn't be edited",
                    "Messenger only allows editing a message for 15 minutes after sending it, and only five times.\n\n" + problem);
            }
            return;
        }
        var text = Compose.Text.Trim();
        var files = Staged.Select(f => f.Path).ToList();
        if (text.Length == 0 && files.Count == 0)
        {
            return;
        }
        var mentions = text.Length > 0 ? TagsFor(text) : [];
        HideMentions();
        Compose.Text = "";
        Staged.Clear();
        StopTyping();
        // The files first, then the text (as on macOS).
        if (files.Count > 0)
        {
            await Store.SendFiles(files);
        }
        if (text.Length > 0)
        {
            await Store.Send(text, mentions);
        }
    }

    // MARK: - Adding files

    private void Stage(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (Staged.All(f => !string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                Staged.Add(new StagedFile(path));
            }
        }
        Compose.Focus(FocusState.Programmatic);
    }

    private void Unstage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StagedFile file)
        {
            Staged.Remove(file);
        }
    }

    /// <summary>
    /// The + button: Attach Files… and, where polls can be made (groups that aren't encrypted),
    /// Create Poll… (ComposeView's + menu on macOS). Elsewhere it attaches files at once.
    /// </summary>
    private void Plus_Click(object sender, RoutedEventArgs e)
    {
        if (!Store.CanCreatePoll)
        {
            AttachFiles().Forget();
            return;
        }
        var attach = new MenuFlyoutItem { Text = "Attach Files…", Icon = new FontIcon { Glyph = Glyphs.Attach } };
        attach.Click += (_, _) => AttachFiles().Forget();
        var poll = new MenuFlyoutItem { Text = "Create Poll…", Icon = new FontIcon { Glyph = Glyphs.Poll } };
        poll.Click += (_, _) => CreatePoll().Forget();
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft, Items = { attach, poll } };
        menu.ShowAt((FrameworkElement)sender);
    }

    private async Task AttachFiles()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        var files = await picker.PickMultipleFilesAsync();
        Stage(files.Select(f => f.Path).Where(p => p.Length > 0));
    }

    private void Chat_DragOver(object sender, DragEventArgs e)
    {
        if (Store.OpenChat is not null && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Add to message";
        }
    }

    private async void Chat_Drop(object sender, DragEventArgs e)
    {
        if (Store.OpenChat is null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            // Files only: a dropped folder isn't sent.
            Stage(items.OfType<Windows.Storage.StorageFile>().Select(f => f.Path).Where(p => p.Length > 0));
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Pasting files or a picture adds them to the message; text pastes as usual.</summary>
    private async void Compose_Paste(object sender, TextControlPasteEventArgs e)
    {
        var content = Clipboard.GetContent();
        var files = content.Contains(StandardDataFormats.StorageItems);
        var picture = !files && content.Contains(StandardDataFormats.Bitmap) && !content.Contains(StandardDataFormats.Text);
        if (!files && !picture)
        {
            return;
        }
        e.Handled = true;
        try
        {
            if (files)
            {
                var items = await content.GetStorageItemsAsync();
                Stage(items.OfType<Windows.Storage.StorageFile>().Select(f => f.Path).Where(p => p.Length > 0));
            }
            else
            {
                Stage([await Core.OutgoingMedia.SavePasted(await content.GetBitmapAsync())]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Store.Error = "Couldn't paste it: " + ex.Message;
        }
    }

    // MARK: - Editing (Ctrl+E) and unsending

    private string? _draftBeforeEditing;

    private void Edit_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (Store.LastEditable() is { } message)
        {
            StartEditing(message);
        }
    }

    /// <summary>The message's text goes into the message field; Enter saves it, Escape cancels (startEditing on macOS).</summary>
    private void StartEditing(MessageItem message)
    {
        if (Store.Editing is null)
        {
            _draftBeforeEditing = Compose.Text;
        }
        Store.StartEdit(message);
        Compose.Text = message.Message.Text;
        Compose.SelectionStart = Compose.Text.Length;
        Compose.Focus(FocusState.Programmatic);
    }

    private void FinishEditing()
    {
        Store.CancelEdit();
        Compose.Text = _draftBeforeEditing ?? "";
        Compose.SelectionStart = Compose.Text.Length;
        _draftBeforeEditing = null;
    }

    private async Task ConfirmUnsend(MessageItem message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Unsend this message?",
            Content = "It will be removed for everyone in the chat.",
            PrimaryButtonText = "Unsend",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            if (Store.Editing == message)
            {
                FinishEditing();
            }
            await Store.Unsend(message);
        }
    }

    private async Task ShowMessage(string title, string text)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
        };
        await dialog.ShowAsync();
    }

    // MARK: - Attachments

    /// <summary>
    /// What each attachment's row shows now: the list reuses rows as you scroll, so a GIF stops
    /// when its row is given to another attachment, or leaves the screen (SetOnScreen).
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, AttachmentItem> _shownAttachments = new();

    private void Attachment_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_shownAttachments.TryGetValue(sender, out var previous) && previous != args.NewValue)
        {
            previous.SetOnScreen(false);
            _shownAttachments.Remove(sender);
        }
        // Pictures load once their message is shown.
        if (args.NewValue is AttachmentItem item)
        {
            _shownAttachments.AddOrUpdate(sender, item);
            item.SetOnScreen(sender.IsLoaded);
            item.LoadPicture(sender.XamlRoot?.RasterizationScale ?? 1.5).Forget();
            item.LoadDuration().Forget();
        }
    }

    private void Attachment_Loaded(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as AttachmentItem)?.SetOnScreen(true);

    private void Attachment_Unloaded(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as AttachmentItem)?.SetOnScreen(false);

    // MARK: - Voice messages (VoicePlayer)

    private async void VoicePlay_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsVoice: true } item)
        {
            await VoicePlayer.Shared.Toggle(item);
        }
    }

    private void VoiceSpeed_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsVoice: true } item)
        {
            VoicePlayer.Shared.NextSpeed(item);
        }
    }

    /// <summary>A drag on the slider (the player moving it changes it by less than this).</summary>
    private void VoiceSeek_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsVoice: true, CanSeek: true } item &&
            Math.Abs(e.NewValue - item.Position) > 0.5)
        {
            VoicePlayer.Shared.Seek(item, e.NewValue);
        }
    }

    // A link preview fetches what it's missing once it's shown (LinkPreviewItem.EnsureLoaded).
    private void LinkCard_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        (args.NewValue as LinkPreviewItem)?.EnsureLoaded().Forget();
    }

    private async void LinkCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LinkPreviewItem { Url: { } url })
        {
            e.Handled = true;
            // http and https only (MediaService.OpenLink).
            if (await MediaService.OpenLink(url.AbsoluteUri) is { } problem)
            {
                Store.Error = problem;
            }
        }
    }

    private void Attachment_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // A voice message plays in the chat (its buttons); its menu has Open in App.
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsVoice: false } item)
        {
            e.Handled = true;
            Open(item);
        }
    }

    /// <summary>Pictures and videos in the viewer; files, links and places as before.</summary>
    private void Open(AttachmentItem item)
    {
        if (!item.IsPicture)
        {
            Store.OpenAttachment(item).Forget();
            return;
        }
        // Every picture and video loaded in the chat, oldest first, to step through.
        var items = Store.Messages.SelectMany(m => m.Attachments).Where(a => a.IsPicture).ToList();
        if (!items.Contains(item))
        {
            items = [item];
        }
        Viewer.Show(Store, items, item);
    }



    private void Compose_TextChanged(object sender, TextChangedEventArgs e)
    {
        TrackTags();
        UpdateMentions();
        ScheduleComposeLink().Forget();
        UpdateSendButton();
        // Editing a sent message isn't typing a new one.
        if (Store.Editing is not null)
        {
            return;
        }
        var typing = Compose.Text.Length > 0;
        if (typing != _typing)
        {
            _typing = typing;
            Store.SetTyping(typing);
        }
    }

    private void StopTyping()
    {
        if (_typing)
        {
            _typing = false;
            Store.SetTyping(false);
        }
    }

    private void ErrorBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => Store.Error = "";

    // MARK: - Finding a chat (Ctrl+F)

    private void FindChat_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ChatSearch.Focus(FocusState.Keyboard);
    }

    private int _listSearch; // which search box search is current

    /// <summary>
    /// Chats by name at once, then (after a pause in typing) messages from every chat. The
    /// results replace the chat list while there's text.
    /// </summary>
    private async void ChatSearch_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var search = ++_listSearch;
        var query = sender.Text.Trim();
        if (query.Length == 0)
        {
            EndListSearch();
            return;
        }
        var chats = Store.FindChats(query);
        ChatResults.ItemsSource = chats;
        ChatResultsHeader.Visibility = ChatResults.Visibility = chats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchResultsPanel.Visibility = Visibility.Visible;
        ConversationList.Visibility = Visibility.Collapsed;
        SearchNote.Text = "Searching messages…";
        await Task.Delay(300);
        if (search != _listSearch)
        {
            return;
        }
        var (messages, more) = await Store.FindMessages(query);
        if (search != _listSearch)
        {
            return;
        }
        MessageResults.ItemsSource = messages;
        MessageResultsHeader.Visibility = MessageResults.Visibility = messages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchNote.Text = (chats.Count, messages.Count) switch
        {
            (0, 0) => "No chats or messages found. Only messages Hermes has loaded are searched; Find in Chat (Ctrl+Shift+F) also looks further back in one chat.",
            _ when more => $"The newest {messages.Count} messages found are shown. Only messages Hermes has loaded are searched.",
            _ => "Only messages Hermes has loaded are searched; Find in Chat (Ctrl+Shift+F) also looks further back in one chat.",
        };
    }

    /// <summary>Back to the chat list.</summary>
    private void EndListSearch()
    {
        _listSearch++;
        SearchResultsPanel.Visibility = Visibility.Collapsed;
        ConversationList.Visibility = Visibility.Visible;
        ChatResults.ItemsSource = null;
        MessageResults.ItemsSource = null;
    }

    /// <summary>Enter opens the first chat found, or else the first message.</summary>
    private void ChatSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if ((ChatResults.ItemsSource as List<ConversationItem>)?.FirstOrDefault() is { } chat)
        {
            OpenFromSearch(chat, null);
        }
        else if ((MessageResults.ItemsSource as List<MessageMatch>)?.FirstOrDefault() is { } match)
        {
            OpenFromSearch(match.Chat, sender.Text.Trim());
        }
    }

    private void ChatSearch_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && ChatSearch.Text.Length > 0)
        {
            e.Handled = true;
            ChatSearch.Text = "";
            EndListSearch();
        }
    }

    private void ChatResult_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ConversationItem chat)
        {
            OpenFromSearch(chat, null);
        }
    }

    /// <summary>A message found: its chat, with Find in Chat searching for the same text there.</summary>
    private void MessageResult_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MessageMatch match)
        {
            OpenFromSearch(match.Chat, ChatSearch.Text.Trim());
        }
    }

    private string? _findAfterOpen;

    private void OpenFromSearch(ConversationItem chat, string? findText)
    {
        ChatSearch.Text = "";
        EndListSearch();
        if (findText is { Length: > 0 } && Store.OpenChat == chat)
        {
            StartFind(findText); // Already open: no selection change to wait for.
            return;
        }
        _findAfterOpen = findText;
        Show(chat);
    }

    /// <summary>Find in Chat with the text, as if typed.</summary>
    private void StartFind(string text)
    {
        OpenFind();
        FindText.Text = text;
        FindText.SelectionStart = text.Length;
    }

    /// <summary>
    /// Selects the chat in the list (which opens it) and scrolls the list to it; if the filter
    /// hides it, the list shows All (or its requests) first.
    /// </summary>
    private void Show(ConversationItem chat)
    {
        if (!Store.IsListed(chat))
        {
            if (chat.Conversation.RequestList is { Length: > 0 } list)
            {
                Store.Filter = ChatFilter.Requests;
                Store.RequestTab = list;
                SelectRequestTab(list);
            }
            else
            {
                Store.Filter = ChatFilter.All;
            }
        }
        ConversationList.SelectedItem = chat;
        ConversationList.ScrollIntoView(chat);
    }

    // MARK: - The list's filter and message requests

    private void FilterMenu_Opening(object? sender, object e)
    {
        foreach (var item in FilterMenu.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = item.Tag as string == Store.Filter.ToString();
        }
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string tag && Enum.TryParse<ChatFilter>(tag, out var filter))
        {
            Store.Filter = filter;
        }
    }

    private void RequestTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tab)
        {
            Store.RequestTab = tab;
        }
    }

    private void SelectRequestTab(string tab)
    {
        foreach (var item in RequestTabsBar.Items)
        {
            item.IsSelected = item.Tag as string == tab;
        }
    }

    /// <summary>The chat moves to your chats, and the list shows it there (acceptRequest on macOS).</summary>
    private async void AcceptRequest_Click(object sender, RoutedEventArgs e)
    {
        if (await Store.AcceptRequest() is { } chat)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                Show(chat);
                Compose.Focus(FocusState.Programmatic);
            });
        }
    }

    private void DeleteRequest_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat)
        {
            Confirm("Delete this message request?", "The chat is deleted, and the sender isn't told.", "Delete",
                () => Store.DeleteChat(chat)).Forget();
        }
    }

    private void BlockRequest_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat && Store.RequestSender(chat) is { } person)
        {
            Confirm($"Block {person.Name}?", "They won't be able to message or call you on Messenger, and the request is deleted.",
                "Block", async () =>
                {
                    await Store.BlockRequest(chat);
                    return true;
                }).Forget();
        }
    }

    // MARK: - Find in Chat (Ctrl+Shift+F)

    private void FindInChat_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        OpenFind();
    }

    private void FindInChat_Click(object sender, RoutedEventArgs e) => OpenFind();

    private void OpenFind()
    {
        if (Store.OpenChat is null)
        {
            return;
        }
        FindBar.Visibility = Visibility.Visible;
        FindText.Focus(FocusState.Programmatic);
        FindText.SelectAll();
    }

    private void FindText_TextChanged(object sender, TextChangedEventArgs e) => Store.Search(FindText.Text).Forget();

    private void FindText_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseFind(focusCompose: true);
        }
    }

    private void CloseFind_Click(object sender, RoutedEventArgs e) => CloseFind(focusCompose: true);

    /// <summary>Back to the chat, at its newest message (endSearch on macOS).</summary>
    private void CloseFind(bool focusCompose)
    {
        if (FindBar.Visibility == Visibility.Collapsed)
        {
            return;
        }
        var wasSearching = Store.IsSearching;
        FindBar.Visibility = Visibility.Collapsed;
        FindText.Text = "";
        Store.ClearSearch();
        if (wasSearching)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                SetFollowEnd(true);
                ScrollToEnd();
            });
        }
        if (focusCompose)
        {
            Compose.Focus(FocusState.Programmatic);
        }
    }

    // MARK: - New chat (Ctrl+N)

    private void NewChat_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        NewChat_Click(sender, new RoutedEventArgs());
    }

    /// <summary>
    /// Finds people on Messenger: one person opens your chat with them (starting one if there's
    /// none), several start a new group (MainWindowController.newChat on macOS).
    /// </summary>
    private async void NewChat_Click(object sender, RoutedEventArgs e)
    {
        var chosen = await PickPeople("New Chat", "Add one person for a direct chat, or several for a group.",
            "Chat", new HashSet<string>());
        if (chosen is null)
        {
            return;
        }
        var chat = chosen.Count == 1
            ? await Store.OpenDirectChat(chosen[0].Id)
            : await Store.CreateGroup(chosen.Select(p => p.Id).ToList());
        if (chat is not null)
        {
            Show(chat);
        }
    }

    // MARK: - Encrypted history

    private bool _pinDialogOpen;

    /// <summary>
    /// Asks for the six-digit Messenger PIN (EncryptedHistoryImporter.pinAlert on macOS).
    /// Restoring happens only when Restore is chosen; a wrong PIN keeps the dialog open with
    /// the error, and trying again is up to the user.
    /// </summary>
    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_pinDialogOpen)
        {
            return;
        }
        _pinDialogOpen = true;
        var pinBox = new PasswordBox
        {
            MaxLength = 6,
            PlaceholderText = "Six-digit PIN",
            InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.NumericPin) } },
        };
        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = AppResources.Brush("SystemFillColorCriticalBrush"),
            Visibility = Visibility.Collapsed,
        };
        var progress = new ProgressBar { IsIndeterminate = true, Visibility = Visibility.Collapsed };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Enter your PIN to restore your chats",
            PrimaryButtonText = "Restore",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Content = new StackPanel
            {
                Spacing = 12,
                MaxWidth = 380,
                Children =
                {
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = "Your encrypted chats' history is unlocked with your six-digit Messenger PIN. " +
                               "An incorrect PIN uses one of Messenger's limited recovery attempts.",
                    },
                    pinBox,
                    error,
                    progress,
                },
            },
        };
        static bool Complete(string pin) => pin.Length == 6 && pin.All(char.IsAsciiDigit);
        pinBox.PasswordChanged += (_, _) => dialog.IsPrimaryButtonEnabled = Complete(pinBox.Password);
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            var pin = pinBox.Password;
            pinBox.Password = "";
            pinBox.IsEnabled = false;
            dialog.IsPrimaryButtonEnabled = false;
            error.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Visible;
            var problem = await Store.RestoreHistory(pin);
            progress.Visibility = Visibility.Collapsed;
            pinBox.IsEnabled = true;
            if (problem is not null)
            {
                args.Cancel = true;
                error.Text = problem;
                error.Visibility = Visibility.Visible;
            }
            deferral.Complete();
        };
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            _pinDialogOpen = false;
        }
    }
}
