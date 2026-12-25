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
        Staged.CollectionChanged += (_, _) => StagedList.Visibility = Staged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
        _ = ShowBackdropPicture(variant);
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

    private void CheckForUpdates_Click(object sender, RoutedEventArgs e) => _ = App.CheckForUpdates();

    private void About_Click(object sender, RoutedEventArgs e) => _ = App.ShowAbout();

    // MARK: - Calls (in the browser, as on macOS)

    private void AudioCall_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat)
        {
            _ = Store.StartCall(chat.Id, video: false);
        }
    }

    private void VideoCall_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat)
        {
            _ = Store.StartCall(chat.Id, video: true);
        }
    }

    /// <summary>Call Back on a call in the chat (CallCardView on macOS).</summary>
    private void CallBack_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AttachmentItem { IsCall: true } item)
        {
            _ = Store.StartCall(item.Message.ThreadId, video: item.Attachment.Call?.IsVideo == true);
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
            Send();
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => Send();

    private async void Send()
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
            AttachFiles();
            return;
        }
        var attach = new MenuFlyoutItem { Text = "Attach Files…", Icon = new FontIcon { Glyph = "\uE723" } };
        attach.Click += (_, _) => AttachFiles();
        var poll = new MenuFlyoutItem { Text = "Create Poll…", Icon = new FontIcon { Glyph = "\uE9D2" } };
        poll.Click += (_, _) => _ = CreatePoll();
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft, Items = { attach, poll } };
        menu.ShowAt((FrameworkElement)sender);
    }

    private async void AttachFiles()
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

    // MARK: - A message's menu: reactions, Reply, Copy

    /// <summary>Right-click (or Shift+F10, or the menu key) on a message.</summary>
    private void Message_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not MessageItem message)
        {
            return;
        }
        var attachment = AttachmentAt(args.OriginalSource, sender);
        // A message that's sending or unsent has no menu, but its attachment can still be opened.
        if (!message.CanAct && attachment is null)
        {
            return;
        }
        args.Handled = true;
        var options = new FlyoutShowOptions();
        if (args.TryGetPosition(sender, out var point))
        {
            options.Position = point;
        }
        MessageMenu(message, attachment).ShowAt((FrameworkElement)sender, options);
    }

    /// <summary>A double-click opens the reactions too, as in Messages (not on an attachment: a click opens it).</summary>
    private void Message_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is MessageItem { CanAct: true } message &&
            AttachmentAt(e.OriginalSource, element) is null)
        {
            e.Handled = true;
            MessageMenu(message, null).ShowAt(element, new FlyoutShowOptions { Position = e.GetPosition(element) });
        }
    }

    /// <summary>The attachment the pointer was on (inside the message's row), if any.</summary>
    private static AttachmentItem? AttachmentAt(object? source, object row)
    {
        var top = row as DependencyObject;
        for (var node = source as DependencyObject; node is not null && !ReferenceEquals(node, top); node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { DataContext: AttachmentItem attachment })
            {
                return attachment;
            }
        }
        return null;
    }

    /// <summary>
    /// The tapbacks as a row (your current one checked; choosing it again removes it), then
    /// Reply, Copy and Other Reaction… (singleMessageMenu on macOS).
    /// </summary>
    /// <param name="attachment">The picture or file right-clicked: Open, Save As… and Show in Folder are added for it.</param>
    private Flyout MessageMenu(MessageItem message, AttachmentItem? attachment)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
        var resources = Application.Current.Resources;
        var canAct = message.CanAct;

        // The tapbacks: one row of emoji (a command bar would keep a second row for labels).
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var mine = message.ReactionOf(Store.Account?.Id);
        foreach (var emoji in ChatStore.StandardReactions)
        {
            var button = new ToggleButton
            {
                Content = new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 20 },
                IsChecked = emoji == mine,
                Width = 44,
                Height = 44,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(0),
            };
            if (emoji != mine)
            {
                button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }
            var name = emoji == mine ? "Remove your reaction" : "React " + emoji;
            ToolTipService.SetToolTip(button, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                flyout.Hide();
                _ = Store.React(message, emoji);
            };
            row.Children.Add(button);
        }

        var items = new StackPanel { Spacing = 0 };
        void Add(string glyph, string title, Action action)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 });
            content.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            var item = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8, 10, 8),
            };
            item.Click += (_, _) =>
            {
                flyout.Hide();
                action();
            };
            items.Children.Add(item);
        }
        if (attachment is not null)
        {
            Add("\uE8A7", "Open", () => Open(attachment));
            if (attachment.IsPicture)
            {
                Add("\uE7AC", "Open in App", () => _ = Store.OpenAttachment(attachment));
            }
            if (attachment.FileVisibility == Visibility.Visible)
            {
                Add("\uE74E", "Save As…", () => _ = Store.SaveAttachment(attachment, App.WindowHandle));
                Add("\uE838", "Show in Folder", () => _ = Store.ShowAttachmentInFolder(attachment));
            }
        }
        // A Find in Chat match: back to the chat, at this message.
        if (Store.IsSearching && Store.SearchResults.Contains(message))
        {
            Add("\uE8A7", "Show in Chat", () => _ = RevealMessage(message.Id));
        }
        if (canAct)
        {
            Add("\uE97A", "Reply", () =>
            {
                Store.StartReply(message);
                Compose.Focus(FocusState.Programmatic);
            });
            if (message.Message.Text.Length > 0 && !message.Message.IsUnsent)
            {
                Add("\uE8C8", "Copy", () =>
                {
                    var package = new DataPackage();
                    package.SetText(message.Message.Text);
                    Clipboard.SetContent(package);
                });
            }
            Add("\uE76E", "Other Reaction…", () => DispatcherQueue.TryEnqueue(() => _ = PickOtherReaction(message)));
            if (mine is { Length: > 0 } custom && !ChatStore.StandardReactions.Contains(custom))
            {
                Add("\uE711", $"Remove Reaction {custom}", () => _ = Store.React(message, custom));
            }
            var pinned = message.Message.IsPinned;
            Add(pinned ? "\uE77A" : "\uE718", pinned ? "Unpin Message" : "Pin Message", () => _ = Store.SetPinned(message, !pinned));
            if (message.CanEdit)
            {
                Add("\uE70F", "Edit (Ctrl+E)", () => StartEditing(message));
            }
            if (message.CanUnsend)
            {
                Add("\uE74D", "Unsend…", () => DispatcherQueue.TryEnqueue(() => _ = ConfirmUnsend(message)));
            }
        }

        var panel = new StackPanel { Spacing = 6 };
        // Reactions only for messages on Messenger (not ones still sending, failed or unsent).
        if (canAct)
        {
            panel.Children.Add(row);
            panel.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(-4, 0, -4, 0),
                Background = (Brush)resources["DividerStrokeColorDefaultBrush"],
            });
        }
        panel.Children.Add(items);
        flyout.Content = panel;
        // Snug like a menu, not a dialog-sized flyout.
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(FlyoutPresenter.PaddingProperty, new Thickness(6)));
        style.Setters.Add(new Setter(FlyoutPresenter.MinWidthProperty, 0d));
        flyout.FlyoutPresenterStyle = style;
        return flyout;
    }

    /// <summary>Any emoji: typed, pasted, or picked from Windows' emoji panel (Win+.).</summary>
    private async Task PickOtherReaction(MessageItem message)
    {
        var box = new TextBox { PlaceholderText = "An emoji (Win+. opens the emoji panel)", MaxLength = 16 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "React with",
            PrimaryButtonText = "React",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Content = box,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = FirstEmoji(box.Text) is not null;
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && FirstEmoji(box.Text) is { } emoji)
        {
            await Store.React(message, emoji);
        }
    }

    /// <summary>The first character the text starts with, if it isn't a plain letter, digit or space.</summary>
    private static string? FirstEmoji(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return null;
        }
        var first = System.Globalization.StringInfo.GetNextTextElement(text);
        return first.Length > 0 && !(first.Length == 1 && (char.IsLetterOrDigit(first[0]) || char.IsWhiteSpace(first[0]) || char.IsPunctuation(first[0])))
            ? first
            : null;
    }

    private void CancelReply_Click(object sender, RoutedEventArgs e)
    {
        CancelBanner();
        Compose.Focus(FocusState.Programmatic);
    }

    /// <summary>Stops replying, or editing (putting back what you were writing).</summary>
    private void CancelBanner()
    {
        if (Store.Editing is not null)
        {
            FinishEditing();
        }
        else
        {
            Store.CancelReply();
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

    private void Attachment_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        // Pictures load once their message is shown.
        if (args.NewValue is AttachmentItem item)
        {
            item.LoadPicture(sender.XamlRoot?.RasterizationScale ?? 1.5);
            item.LoadDuration();
        }
    }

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
        (args.NewValue as LinkPreviewItem)?.EnsureLoaded();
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
            _ = Store.OpenAttachment(item);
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
            _ = Confirm("Delete this message request?", "The chat is deleted, and the sender isn't told.", "Delete",
                () => Store.DeleteChat(chat));
        }
    }

    private void BlockRequest_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is { } chat && Store.RequestSender(chat) is { } person)
        {
            _ = Confirm($"Block {person.Name}?", "They won't be able to message or call you on Messenger, and the request is deleted.",
                "Block", async () =>
                {
                    await Store.BlockRequest(chat);
                    return true;
                });
        }
    }

    // MARK: - A chat's menu (ConversationListViewController.menuNeedsUpdate on macOS)

    private void Chat_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not ConversationItem chat)
        {
            return;
        }
        args.Handled = true;
        var conversation = chat.Conversation;
        var menu = new MenuFlyout();
        void Add(string glyph, string title, Action action)
        {
            var item = new MenuFlyoutItem { Text = title, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("\uE774", "Open on Web", () => _ = OpenOnWeb(chat));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(chat.IsUnread ? "\uE8C3" : "\uE715", chat.IsUnread ? "Mark as Read" : "Mark as Unread", () => Store.ToggleRead(chat));
        Add(conversation.IsMuted ? "\uEA8F" : "\uE7ED", conversation.IsMuted ? "Unmute" : "Mute", () => Store.ToggleMute(chat));
        if (!conversation.IsGroup)
        {
            Add("\uE77B", "View Profile", () => _ = MediaService.OpenLink("https://www.facebook.com/" + Uri.EscapeDataString(chat.Id)));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        if (!conversation.IsGroup)
        {
            Add("\uE8F8", "Block…", () => _ = Confirm($"Block {chat.Name}?", "They won't be able to message or call you on Messenger.",
                "Block", () => Store.Block(chat)));
        }
        else
        {
            Add("\uE8AC", "Rename Group…", () => _ = RenameGroup(chat));
        }
        Add("\uE74D", "Delete Chat…", () => _ = Confirm($"Delete the chat with {chat.Name}?",
            "This deletes your copy of the conversation. It can't be undone.", "Delete", () => Store.DeleteChat(chat)));
        if (conversation.IsGroup)
        {
            Add("\uE89B", "Leave Group…", () => _ = Confirm($"Leave {chat.Name}?", "You won't get messages from this group anymore.",
                "Leave", () => Store.LeaveGroup(chat)));
        }
        var options = new FlyoutShowOptions();
        if (args.TryGetPosition(sender, out var point))
        {
            options.Position = point;
        }
        menu.ShowAt((FrameworkElement)sender, options);
    }

    private async Task OpenOnWeb(ConversationItem chat)
    {
        if (await MediaService.OpenLink(await Store.WebLink(chat)) is { } problem)
        {
            Store.Error = problem;
        }
    }

    /// <summary>Asks before something that can't be undone (NSAlert.confirm on macOS).</summary>
    private async Task Confirm(string title, string detail, string button, Func<Task<bool>> action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = button,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await action();
        }
    }

    private async Task RenameGroup(ConversationItem chat)
    {
        var box = new TextBox { Text = chat.Name, PlaceholderText = "Group name", MaxLength = 250 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Rename Group",
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { new TextBlock { Text = "Everyone in the group sees the new name.", TextWrapping = TextWrapping.Wrap }, box },
            },
            PrimaryButtonText = "Rename",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }
        var name = box.Text.Trim();
        if (name.Length > 0 && name != chat.Name)
        {
            await Store.RenameGroup(chat, name);
        }
    }

    // MARK: - Group members (MembersViewController on macOS)

    /// <summary>
    /// The group's members (you last). Clicking someone opens your chat with them; right-click:
    /// Message, View Profile. Add Members… adds people from a search.
    /// </summary>
    private void Members_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is not { } chat)
        {
            return;
        }
        var members = Store.Members();
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Width = 320, Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = chat.Name,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = members.Count == 1 ? "1 person" : $"{members.Count} people",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 420 };
        foreach (var person in members)
        {
            var you = Store.IsYou(person);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(0, 4, 0, 4), Tag = person };
            row.Children.Add(new PersonPicture
            {
                Width = 32,
                Height = 32,
                DisplayName = person.Name,
                ProfilePicture = Uri.TryCreate(person.AvatarUrl, UriKind.Absolute, out var picture)
                    ? new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(picture) { DecodePixelWidth = 64 }
                    : null,
            });
            row.Children.Add(new TextBlock
            {
                Text = you ? $"{person.Name} (you)" : person.Name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!you)
            {
                var menu = new MenuFlyout();
                var message = new MenuFlyoutItem { Text = "Message", Icon = new FontIcon { Glyph = "\uE8BD" } };
                message.Click += (_, _) =>
                {
                    flyout.Hide();
                    _ = MessagePerson(person);
                };
                var profile = new MenuFlyoutItem { Text = "View Profile", Icon = new FontIcon { Glyph = "\uE77B" } };
                profile.Click += (_, _) => _ = MediaService.OpenLink("https://www.facebook.com/" + Uri.EscapeDataString(person.Id));
                menu.Items.Add(message);
                menu.Items.Add(profile);
                row.ContextFlyout = menu;
                ToolTipService.SetToolTip(row, "Message " + person.Name);
            }
            list.Items.Add(row);
        }
        list.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is FrameworkElement { Tag: Participant person } && !Store.IsYou(person))
            {
                flyout.Hide();
                _ = MessagePerson(person);
            }
        };
        panel.Children.Add(list);
        var add = new Button { Content = "Add Members…", HorizontalAlignment = HorizontalAlignment.Stretch };
        add.Click += (_, _) =>
        {
            flyout.Hide();
            DispatcherQueue.TryEnqueue(() => _ = AddMembers());
        };
        panel.Children.Add(add);
        flyout.Content = panel;
        flyout.ShowAt(MembersButton);
    }

    /// <summary>Your 1:1 chat with them (created if there's none yet).</summary>
    private async Task MessagePerson(Participant person)
    {
        if (await Store.OpenDirectChat(person.Id) is { } chat)
        {
            Show(chat);
        }
    }

    /// <summary>Finds people (as New Chat does) and adds the chosen ones to the open group.</summary>
    private async Task AddMembers()
    {
        if (Store.OpenChat is not { } group)
        {
            return;
        }
        var already = Store.Members().Select(m => m.Id).ToHashSet();
        var chosen = await PickPeople("Add Members", $"Find people to add to {group.Name}.", "Add", already);
        if (chosen is { Count: > 0 })
        {
            await Store.AddMembers(chosen.Select(p => p.Id).ToList());
        }
    }

    private bool _peoplePickerOpen;

    /// <summary>
    /// Asks for people on Messenger (NewChatViewController on macOS, which serves New Chat and Add
    /// Members too). Each person picked from the suggestions (a click, or Enter) becomes a row
    /// with a remove button; Enter on a typed name takes the first match. With people chosen and
    /// the box empty, Enter confirms. Returns null when canceled.
    /// </summary>
    private async Task<List<PersonItem>?> PickPeople(string title, string note, string action, IReadOnlySet<string> excluded)
    {
        if (_peoplePickerOpen)
        {
            return null;
        }
        _peoplePickerOpen = true;
        var chosen = new List<PersonItem>();
        var searches = 0;
        var box = new AutoSuggestBox
        {
            PlaceholderText = "To: name",
            QueryIcon = new SymbolIcon(Symbol.Find),
            UpdateTextOnSelect = false,
            ItemTemplate = (DataTemplate)Resources["PersonTemplate"],
        };
        var chips = new StackPanel { Spacing = 4 };
        var status = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Content = new StackPanel
            {
                Spacing = 8,
                Width = 380,
                Children =
                {
                    new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap },
                    box,
                    chips,
                    status,
                },
            },
        };
        var confirmed = false;
        List<PersonItem> Available(IEnumerable<Participant> found) =>
            found.Where(p => !excluded.Contains(p.Id) && chosen.All(c => c.Id != p.Id))
                .Select(p => new PersonItem(p)).ToList();
        void ShowChosen()
        {
            chips.Children.Clear();
            foreach (var person in chosen)
            {
                var chip = new Grid { ColumnSpacing = 8 };
                chip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                chip.Children.Add(new TextBlock { Text = person.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var remove = new Button
                {
                    Content = new FontIcon { Glyph = "\uE711", FontSize = 10 },
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(6, 2, 6, 2),
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remove " + person.Name);
                remove.Click += (_, _) =>
                {
                    chosen.Remove(person);
                    ShowChosen();
                    box.Focus(FocusState.Programmatic);
                };
                Grid.SetColumn(remove, 1);
                chip.Children.Add(remove);
                chips.Children.Add(chip);
            }
            dialog.IsPrimaryButtonEnabled = chosen.Count > 0;
        }
        void Add(PersonItem person)
        {
            if (chosen.All(c => c.Id != person.Id))
            {
                chosen.Add(person);
                ShowChosen();
            }
            box.Text = "";
            box.ItemsSource = null;
            status.Text = "";
            searches++;
        }
        box.TextChanged += async (sender, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }
            var search = ++searches;
            var query = sender.Text.Trim();
            if (query.Length == 0)
            {
                sender.ItemsSource = null;
                status.Text = "";
                return;
            }
            // Stored contacts at once; Messenger's search once typing pauses.
            var local = await Store.FindPeople(query, includeMessenger: false);
            if (search != searches)
            {
                return;
            }
            sender.ItemsSource = Available(local);
            status.Text = "Searching Messenger…";
            await Task.Delay(350);
            if (search != searches)
            {
                return;
            }
            var all = Available(await Store.FindPeople(query, includeMessenger: true));
            if (search != searches)
            {
                return;
            }
            sender.ItemsSource = all;
            status.Text = all.Count == 0 ? "No one found." : "";
        };
        box.QuerySubmitted += (sender, args) =>
        {
            if (args.ChosenSuggestion is PersonItem person)
            {
                Add(person);
            }
            else if (sender.Text.Trim().Length > 0)
            {
                if ((sender.ItemsSource as List<PersonItem>)?.FirstOrDefault() is { } first)
                {
                    Add(first);
                }
            }
            else if (chosen.Count > 0)
            {
                confirmed = true;
                dialog.Hide();
            }
        };
        dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                confirmed = true;
            }
        }
        finally
        {
            _peoplePickerOpen = false;
        }
        return confirmed && chosen.Count > 0 ? chosen : null;
    }

    // MARK: - Pinned messages (PinnedMessagesViewController on macOS)

    private async void Pinned_Click(object sender, RoutedEventArgs e)
    {
        var pinned = await Store.PinnedMessages();
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Width = 340, Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "Pinned Messages", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (pinned.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "No pinned messages",
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
        }
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 420 };
        foreach (var message in pinned)
        {
            var row = new StackPanel { Padding = new Thickness(0, 6, 0, 6), Spacing = 2, Tag = message };
            var top = new Grid { ColumnSpacing = 8 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(new TextBlock
            {
                Text = message.IsFromMe ? "You" : Store.NameOf(message.Message.SenderId),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var time = new TextBlock
            {
                Text = Formatting.ListTime(message.Timestamp),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            };
            Grid.SetColumn(time, 1);
            top.Children.Add(time);
            row.Children.Add(top);
            row.Children.Add(new TextBlock
            {
                Text = Notifier.Body(message.Message),
                MaxLines = 2,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            // Right-click: Reveal in the Chat, Unpin.
            var menu = new MenuFlyout();
            var reveal = new MenuFlyoutItem { Text = "Reveal in the Chat", Icon = new FontIcon { Glyph = "\uE8A7" } };
            reveal.Click += (_, _) =>
            {
                flyout.Hide();
                _ = RevealMessage(message.Id);
            };
            var unpin = new MenuFlyoutItem { Text = "Unpin", Icon = new FontIcon { Glyph = "\uE77A" } };
            unpin.Click += (_, _) =>
            {
                flyout.Hide();
                _ = Store.SetPinned(message, false);
            };
            menu.Items.Add(reveal);
            menu.Items.Add(unpin);
            row.ContextFlyout = menu;
            list.Items.Add(row);
        }
        list.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is FrameworkElement { Tag: MessageItem message })
            {
                flyout.Hide();
                _ = RevealMessage(message.Id);
            }
        };
        if (pinned.Count > 0)
        {
            panel.Children.Add(list);
        }
        flyout.Content = panel;
        flyout.ShowAt(PinnedButton);
    }

    /// <summary>Scrolls the chat to the message (loading older pages if needed) and highlights it for a moment.</summary>
    private async Task RevealMessage(string messageId)
    {
        CloseFind(focusCompose: false);
        var item = await Store.Reveal(messageId);
        if (item is null)
        {
            Store.Error = "That message isn't in the loaded history.";
            return;
        }
        SetFollowEnd(false);
        MessageList.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        MessageList.UpdateLayout();
        if (MessageList.ContainerFromItem(item) is ListViewItem container)
        {
            container.Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
            // A delay, not a timer only this method holds (it could be collected before firing).
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            container.ClearValue(BackgroundProperty);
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

    private void FindText_TextChanged(object sender, TextChangedEventArgs e) => _ = Store.Search(FindText.Text);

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
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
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
