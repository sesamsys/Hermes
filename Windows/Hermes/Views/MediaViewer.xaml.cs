using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Media.Core;
using Windows.System;

namespace Hermes.Views;

/// <summary>
/// The open chat's pictures and videos over the window (MediaViewer.swift on macOS): ← / →
/// step through them, Escape closes. A picture shows the chat's small copy at once and the
/// full one once it's downloaded; videos (and GIFs sent as videos) play here.
/// </summary>
public sealed partial class MediaViewer : UserControl
{
    private ChatStore? _store;
    private List<AttachmentItem> _items = [];
    private int _index;
    private int _showing; // which item's load is current

    public MediaViewer() => InitializeComponent();

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <param name="items">The chat's pictures and videos, oldest first.</param>
    public void Show(ChatStore store, List<AttachmentItem> items, AttachmentItem start)
    {
        _store = store;
        _items = items;
        _index = Math.Max(0, items.IndexOf(start));
        Visibility = Visibility.Visible;
        Focus(FocusState.Programmatic);
        ShowCurrent().Forget();
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }
        _showing++;
        StopVideo();
        Picture.Source = null;
        Visibility = Visibility.Collapsed;
        _items = [];
    }

    private async Task ShowCurrent()
    {
        if (_store is not { } store || _index < 0 || _index >= _items.Count)
        {
            return;
        }
        var showing = ++_showing;
        var item = _items[_index];
        var message = item.Message;
        Caption.Text = message.IsFromMe ? "You" : store.NameOf(message.SenderId);
        Detail.Text = Formatting.MessageTime(message.Timestamp);
        Counter.Text = _items.Count > 1 ? $"{_index + 1} of {_items.Count}" : "";
        Previous.Visibility = _index > 0 ? Visibility.Visible : Visibility.Collapsed;
        Next.Visibility = _index < _items.Count - 1 ? Visibility.Visible : Visibility.Collapsed;

        StopVideo();
        Problem.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Collapsed;
        Zoom.Visibility = Visibility.Visible;
        Zoom.ChangeView(0, 0, 1, disableAnimation: true);
        // The chat's copy at once; a video shows its preview until it plays.
        Picture.Source = item.Image;
        Spinner.IsActive = true;

        var path = await store.Media.LocalFile(message, item.Attachment);
        if (showing != _showing)
        {
            return; // Moved on (or closed) meanwhile.
        }
        if (path is null)
        {
            Spinner.IsActive = false;
            ShowProblem("This couldn't be downloaded.");
            return;
        }
        if (item.Attachment.Kind == AttachmentKind.Video || MediaService.IsVideoFile(path))
        {
            Spinner.IsActive = false;
            Play(path, gif: item.Attachment.Kind == AttachmentKind.Gif);
            return;
        }
        var scale = XamlRoot?.RasterizationScale ?? 1;
        var width = (int)Math.Min(4096, Math.Max(ActualWidth, 800) * scale * 2);
        var full = await MediaService.FullPicture(path, width);
        if (showing != _showing)
        {
            return;
        }
        Spinner.IsActive = false;
        if (full is not null)
        {
            Picture.Source = full;
        }
        else if (Picture.Source is null)
        {
            ShowProblem("This picture can't be shown here. Open in App may show it.");
        }
    }

    /// <summary>A video with its controls; a GIF sent as a video loops silently, as in the chat on macOS.</summary>
    private void Play(string path, bool gif)
    {
        Zoom.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Visible;
        Player.AreTransportControlsEnabled = !gif;
        Player.AutoPlay = true;
        Player.Source = MediaSource.CreateFromUri(new Uri(path));
        if (Player.MediaPlayer is { } player)
        {
            player.IsLoopingEnabled = gif;
            player.IsMuted = gif;
        }
    }

    private void StopVideo()
    {
        Player.MediaPlayer?.Pause();
        Player.Source = null;
    }

    private void ShowProblem(string text)
    {
        Problem.Text = text;
        Problem.Visibility = Visibility.Visible;
    }

    private void Step(int by)
    {
        var next = _index + by;
        if (next >= 0 && next < _items.Count)
        {
            _index = next;
            ShowCurrent().Forget();
        }
    }

    /// <summary>The picture fits the window until zoomed.</summary>
    private void Zoom_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Picture.MaxWidth = Math.Max(1, e.NewSize.Width - 48);
        Picture.MaxHeight = Math.Max(1, e.NewSize.Height - 12);
    }

    private void Viewer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Close();
                break;
            case VirtualKey.Left:
                Step(-1);
                break;
            case VirtualKey.Right:
                Step(1);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Step(1);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_store is { } store && _index < _items.Count)
        {
            store.SaveAttachment(_items[_index], App.WindowHandle).Forget();
        }
    }

    private void OpenInApp_Click(object sender, RoutedEventArgs e)
    {
        if (_store is { } store && _index < _items.Count)
        {
            StopVideo();
            store.OpenAttachment(_items[_index]).Forget();
        }
    }
}
