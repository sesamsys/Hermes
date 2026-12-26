using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Hermes.Views;

public sealed partial class ChatsView
{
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
    /// The tapbacks in two rows (your current one checked; choosing it again removes it; the
    /// smiley picks any other), then Reply, Copy and the rest (singleMessageMenu on macOS).
    /// </summary>
    /// <param name="attachment">The picture or file right-clicked: Open, Save As… and Show in Folder are added for it.</param>
    private Flyout MessageMenu(MessageItem message, AttachmentItem? attachment)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
        var canAct = message.CanAct;

        // The tapbacks, two rows as on macOS: Messenger's six, then your recent ones and the
        // smiley for any other (ReactionMenuView). Your current one is checked.
        var mine = message.ReactionOf(Store.Account?.Id);
        var recents = ReactionChoices.Recents;
        ToggleButton ReactionButton(UIElement content, bool isMine, string name, Action pick)
        {
            var button = new ToggleButton
            {
                Content = content,
                IsChecked = isMine,
                Width = 44,
                Height = 44,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(0),
            };
            if (!isMine)
            {
                button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }
            ToolTipService.SetToolTip(button, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                flyout.Hide();
                pick();
            };
            return button;
        }
        StackPanel ReactionRow(IEnumerable<string> emoji)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var e in emoji)
            {
                row.Children.Add(ReactionButton(
                    new TextBlock { Text = e, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 20 },
                    e == mine, e == mine ? "Remove your reaction" : "React " + e,
                    () =>
                    {
                        ReactionChoices.NoteUsed(e);
                        Store.React(message, e).Forget();
                    }));
            }
            return row;
        }
        var standardRow = ReactionRow(ChatStore.StandardReactions);
        var recentRow = ReactionRow(recents);
        recentRow.Children.Add(ReactionButton(new FontIcon { Glyph = Glyphs.Emoji, FontSize = 18 }, false, "Other Reaction…",
            () => DispatcherQueue.TryEnqueue(() => PickOtherReaction(message).Forget())));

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
            Add(Glyphs.OpenInNewWindow, "Open", () => Open(attachment));
            if (attachment.IsPicture)
            {
                Add(Glyphs.OpenInApp, "Open in App", () => Store.OpenAttachment(attachment).Forget());
            }
            if (attachment.FileVisibility == Visibility.Visible)
            {
                Add(Glyphs.Save, "Save As…", () => Store.SaveAttachment(attachment, App.WindowHandle).Forget());
                Add(Glyphs.FolderOpen, "Show in Folder", () => Store.ShowAttachmentInFolder(attachment).Forget());
            }
        }
        // A Find in Chat match: back to the chat, at this message.
        if (Store.IsSearching && Store.SearchResults.Contains(message))
        {
            Add(Glyphs.OpenInNewWindow, "Show in Chat", () => RevealMessage(message.Id).Forget());
        }
        if (canAct)
        {
            Add(Glyphs.Reply, "Reply", () =>
            {
                Store.StartReply(message);
                Compose.Focus(FocusState.Programmatic);
            });
            if (message.Message.Text.Length > 0 && !message.Message.IsUnsent)
            {
                Add(Glyphs.Copy, "Copy", () =>
                {
                    var package = new DataPackage();
                    package.SetText(message.Message.Text);
                    Clipboard.SetContent(package);
                });
            }
            // One not in either row (set elsewhere): removed from here.
            if (mine is { Length: > 0 } custom && !ChatStore.StandardReactions.Contains(custom) && !recents.Contains(custom))
            {
                Add(Glyphs.Cancel, $"Remove Reaction {custom}", () => Store.React(message, custom).Forget());
            }
            var pinned = message.Message.IsPinned;
            Add(pinned ? Glyphs.Unpin : Glyphs.Pin, pinned ? "Unpin Message" : "Pin Message", () => Store.SetPinned(message, !pinned).Forget());
            if (message.CanEdit)
            {
                Add(Glyphs.Edit, "Edit (Ctrl+E)", () => StartEditing(message));
            }
            if (message.CanUnsend)
            {
                Add(Glyphs.Delete, "Unsend…", () => DispatcherQueue.TryEnqueue(() => ConfirmUnsend(message).Forget()));
            }
        }

        var panel = new StackPanel { Spacing = 6 };
        // Reactions only for messages on Messenger (not ones still sending, failed or unsent).
        if (canAct)
        {
            panel.Children.Add(standardRow);
            panel.Children.Add(recentRow);
            panel.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(-4, 0, -4, 0),
                Background = AppResources.Brush("DividerStrokeColorDefaultBrush"),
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
            ReactionChoices.NoteUsed(emoji);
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
}
