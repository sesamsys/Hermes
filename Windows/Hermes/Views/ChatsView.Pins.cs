using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - Pinned messages (PinnedMessagesViewController on macOS)

    /// <summary>The pinned messages flyout's content (PinsFlyout in ChatsView.xaml).</summary>
    public PinsFlyoutModel Pins { get; } = new();

    private async void Pinned_Click(object sender, RoutedEventArgs e)
    {
        var pinned = await Store.PinnedMessages();
        Pins.Show(pinned.Select(message => new PinnedItem(message, Store.NameOf(message.Message.SenderId))));
        FlyoutBase.ShowAttachedFlyout(PinnedButton);
    }

    private void Pinned_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PinnedItem pin)
        {
            FlyoutBase.GetAttachedFlyout(PinnedButton)?.Hide();
            RevealMessage(pin.Message.Id).Forget();
        }
    }

    private void PinReveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is PinnedItem pin)
        {
            FlyoutBase.GetAttachedFlyout(PinnedButton)?.Hide();
            RevealMessage(pin.Message.Id).Forget();
        }
    }

    private void PinUnpin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is PinnedItem pin)
        {
            FlyoutBase.GetAttachedFlyout(PinnedButton)?.Hide();
            Store.SetPinned(pin.Message, false).Forget();
        }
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
