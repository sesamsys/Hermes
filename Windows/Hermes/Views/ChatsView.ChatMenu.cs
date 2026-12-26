using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Hermes.Views;

public sealed partial class ChatsView
{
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
        Add(Glyphs.Globe, "Open on Web", () => OpenOnWeb(chat).Forget());
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(chat.IsUnread ? Glyphs.MarkRead : Glyphs.MarkUnread, chat.IsUnread ? "Mark as Read" : "Mark as Unread", () => Store.ToggleRead(chat));
        Add(conversation.IsMuted ? Glyphs.Unmute : Glyphs.Mute, conversation.IsMuted ? "Unmute" : "Mute", () => Store.ToggleMute(chat));
        if (!conversation.IsGroup)
        {
            Add(Glyphs.Contact, "View Profile", () => MediaService.OpenLink("https://www.facebook.com/" + Uri.EscapeDataString(chat.Id)).Forget());
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        if (!conversation.IsGroup)
        {
            Add(Glyphs.Block, "Block…", () => Confirm($"Block {chat.Name}?", "They won't be able to message or call you on Messenger.",
                "Block", () => Store.Block(chat)).Forget());
        }
        else
        {
            Add(Glyphs.Rename, "Rename Group…", () => RenameGroup(chat).Forget());
        }
        Add(Glyphs.Delete, "Delete Chat…", () => Confirm($"Delete the chat with {chat.Name}?",
            "This deletes your copy of the conversation. It can't be undone.", "Delete", () => Store.DeleteChat(chat)).Forget());
        if (conversation.IsGroup)
        {
            Add(Glyphs.Leave, "Leave Group…", () => Confirm($"Leave {chat.Name}?", "You won't get messages from this group anymore.",
                "Leave", () => Store.LeaveGroup(chat)).Forget());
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
}
