using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Hermes.Views;

public sealed partial class ChatsView
{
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
                Foreground = AppResources.SecondaryText,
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
                Style = AppResources.Caption,
                Foreground = AppResources.SecondaryText,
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
                Foreground = AppResources.SecondaryText,
            });
            // Right-click: Reveal in the Chat, Unpin.
            var menu = new MenuFlyout();
            var reveal = new MenuFlyoutItem { Text = "Reveal in the Chat", Icon = new FontIcon { Glyph = Glyphs.OpenInNewWindow } };
            reveal.Click += (_, _) =>
            {
                flyout.Hide();
                RevealMessage(message.Id).Forget();
            };
            var unpin = new MenuFlyoutItem { Text = "Unpin", Icon = new FontIcon { Glyph = Glyphs.Unpin } };
            unpin.Click += (_, _) =>
            {
                flyout.Hide();
                Store.SetPinned(message, false).Forget();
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
                RevealMessage(message.Id).Forget();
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
            container.Background = AppResources.Brush("SubtleFillColorSecondaryBrush");
            // A delay, not a timer only this method holds (it could be collected before firing).
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            container.ClearValue(BackgroundProperty);
        }
    }
}
