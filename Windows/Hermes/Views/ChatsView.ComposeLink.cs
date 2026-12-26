using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - The preview of a link being written (ComposeView's link card on macOS)

    private Uri? _composeLink;          // the link the card shows
    private Uri? _dismissedLink;        // × on it: not shown again for this link
    private int _composeLinkCheck;      // the latest check; earlier ones give way

    /// <summary>A pause in typing before the link is looked at, so a half-typed one isn't fetched.</summary>
    private static readonly TimeSpan ComposeLinkDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>The message's text changed: show the preview of its link, as the sent message will.</summary>
    private async Task ScheduleComposeLink()
    {
        var check = ++_composeLinkCheck;
        // Gone at once when the link is (sent, deleted); a new one waits for the pause.
        if (LinkPreviews.FirstLink(Compose.Text) is null)
        {
            ShowComposeLink(null);
            return;
        }
        await Task.Delay(ComposeLinkDelay);
        if (check != _composeLinkCheck)
        {
            return;
        }
        var source = LinkPreviews.SourceFor(Compose.Text, []) as LinkPreviews.WebSource;
        ShowComposeLink(source is { Url: var url } && url != _dismissedLink ? source : null);
    }

    private void ShowComposeLink(LinkPreviews.WebSource? source)
    {
        if (source?.Url == _composeLink)
        {
            return;
        }
        _composeLink = source?.Url;
        if (source is null)
        {
            ComposeLinkCard.Content = null;
            ComposeLinkCard.Visibility = Visibility.Collapsed;
            return;
        }
        var item = new LinkPreviewItem(source);
        ComposeLinkCard.Content = item;
        ComposeLinkCard.Visibility = Visibility.Visible;
        item.EnsureLoaded().Forget();
    }

    private void DismissComposeLink_Click(object sender, RoutedEventArgs e)
    {
        _dismissedLink = _composeLink;
        ShowComposeLink(null);
        Compose.Focus(FocusState.Programmatic);
    }
}
