using System.Diagnostics;
using Hermes.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - New messages zoom in (ChatViewController+Animations on macOS)

    /// <summary>Messages added at the end that zoom in once their row is made.</summary>
    private readonly HashSet<MessageItem> _arriving = [];

    /// <summary>Since the open chat was shown: what it loads at first isn't arriving.</summary>
    private Stopwatch _chatShown = Stopwatch.StartNew();

    /// <summary>
    /// A message that just came, or that you just sent, in the chat you've had open for a moment
    /// (not what opening it, Refresh or Load Earlier Messages adds, which is older); not while
    /// Find in Chat shows its matches.
    /// </summary>
    private bool IsArriving(MessageItem item) =>
        !Store.IsSearching &&
        _chatShown.Elapsed > TimeSpan.FromSeconds(1.5) &&
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - item.Timestamp < 120_000;

    private void MessageList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is MessageItem item && _arriving.Remove(item) &&
            args.ItemContainer.ContentTemplateRoot is { } row)
        {
            Animations.ZoomIn(row);
        }
    }
}
