using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hermes.ViewModels;

/// <summary>
/// A link's preview under its message (LinkCardView on macOS): its picture, title, a second
/// line and the site. Shows what's known at once and loads the rest when it's first shown.
/// </summary>
public sealed class LinkPreviewItem : Observable
{
    public const double CardWidth = 300;

    private readonly LinkPreviews.Source _source;
    private bool _loadStarted;
    private string _title = "";
    private string _subtitle = "";
    private string _site = "";
    private ImageSource? _image;
    private double _pictureHeight;

    public LinkPreviewItem(LinkPreviews.Source source)
    {
        _source = source;
        Show(LinkPreviews.Current(source));
    }

    /// <summary>Whether it previews the same thing (a message update keeps the loaded card).</summary>
    public bool Previews(LinkPreviews.Source source) => source == _source;

    public Uri? Url { get; private set; }
    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set { if (Set(ref _subtitle, value)) Changed(nameof(SubtitleVisibility)); } }
    public Visibility SubtitleVisibility => Subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Site { get => _site; private set { if (Set(ref _site, value)) Changed(nameof(SiteVisibility)); } }
    public Visibility SiteVisibility => Site.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Image { get => _image; private set => Set(ref _image, value); }

    /// <summary>The picture's height at the card's width (tall ones cropped, as on the web); 0 without one.</summary>
    public double PictureHeight
    {
        get => _pictureHeight;
        private set { if (Set(ref _pictureHeight, value)) Changed(nameof(PictureVisibility)); }
    }
    public Visibility PictureVisibility => PictureHeight > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The card is on screen: fetch what's missing (once).</summary>
    public async void EnsureLoaded()
    {
        if (_loadStarted)
        {
            return;
        }
        _loadStarted = true;
        // Called while the list lays out its rows: start after this pass.
        await Task.Yield();
        if (await LinkPreviews.Load(_source) is { } loaded)
        {
            Show(loaded);
        }
    }

    private void Show(LinkPreviews.Preview preview)
    {
        Url = preview.Url;
        // A shared post puts its whole body (with line breaks) in the title: one block.
        Title = OneBlock(preview.Title);
        Subtitle = preview.Subtitle is { } subtitle ? OneBlock(subtitle) : "";
        Site = preview.Site ?? "";
        var pixels = (int)(CardWidth * 2);
        Image = preview.ImagePath is { } path
            ? new BitmapImage(new Uri(path)) { DecodePixelWidth = pixels, DecodePixelType = DecodePixelType.Physical }
            : preview.ImageUrl is { } url
                ? new BitmapImage(url) { DecodePixelWidth = pixels, DecodePixelType = DecodePixelType.Physical }
                : null;
        // A card's picture without a known size gets the web pictures' shape.
        var aspect = preview.ImageAspect is { } known && known > 0 ? known : LinkPreviews.WebImageAspect;
        PictureHeight = Image is null ? 0 : Math.Round(CardWidth * Math.Min(aspect, 1.4));
    }

    private static string OneBlock(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
