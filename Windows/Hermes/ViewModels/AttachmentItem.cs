using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Hermes.ViewModels;

/// <summary>
/// An attachment in a message (AttachmentView on macOS): photos, GIFs, stickers and videos as
/// pictures; files, voice messages, links, calls, polls and places as a pill with an icon.
/// </summary>
public sealed class AttachmentItem : Observable
{
    // The largest a picture is shown (AttachmentView.setUpVisual).
    private const double MaxWidth = 280;
    private const double MaxHeight = 320;
    private const double StickerSize = 140;

    private readonly MediaService _media;
    private ImageSource? _image;
    private bool _isVideoFile;
    private bool _loadRequested;
    private bool _loading;
    private double _scale = 1;

    public AttachmentItem(ChatMessage message, Attachment attachment, MediaService media)
    {
        Message = message;
        Attachment = attachment;
        _media = media;
        IsPicture = attachment.Kind is AttachmentKind.Image or AttachmentKind.Gif or AttachmentKind.Sticker or AttachmentKind.Video;
        (DisplayWidth, DisplayHeight) = Size(attachment);
        (Glyph, Title, Subtitle) = Pill(attachment);
    }

    public ChatMessage Message { get; private set; }
    public Attachment Attachment { get; private set; }
    public string Id => Attachment.Id;

    public bool IsPicture { get; }
    public Visibility PictureVisibility => IsPicture ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PillVisibility => IsPicture ? Visibility.Collapsed : Visibility.Visible;
    public double DisplayWidth { get; }
    public double DisplayHeight { get; }
    /// <summary>Stickers have no frame; other pictures have rounded corners on a gray placeholder.</summary>
    public CornerRadius Corners => Attachment.Kind == AttachmentKind.Sticker ? new CornerRadius(0) : new CornerRadius(16);
    public Brush? Placeholder => Attachment.Kind == AttachmentKind.Sticker
        ? null
        : (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"];

    public ImageSource? Image { get => _image; private set => Set(ref _image, value); }

    /// <summary>A play button on videos, and on GIFs that turn out to be videos (shown by clicking).</summary>
    public Visibility PlayVisibility =>
        Attachment.Kind == AttachmentKind.Video || _isVideoFile ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Has a file to save or show in Explorer (not links, calls, polls or places).</summary>
    public Visibility FileVisibility => Attachment.Kind is AttachmentKind.Image or AttachmentKind.Gif or AttachmentKind.Sticker
        or AttachmentKind.Video or AttachmentKind.Audio or AttachmentKind.File ? Visibility.Visible : Visibility.Collapsed;

    public string Glyph { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public Visibility SubtitleVisibility => Subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Only when the row is shown (the list creates rows as you scroll).</summary>
    public async void LoadPicture(double scale)
    {
        if (!IsPicture || _loadRequested)
        {
            return;
        }
        _loadRequested = true;
        _loading = true;
        _scale = scale;
        try
        {
            // Called while the list lays out its rows (DataContextChanged) or updates them. Opening
            // the file (StorageFile) can pump messages while it waits, and XAML fails fast with
            // E_UNEXPECTED (0xc000027b) when layout is re-entered, so start after this pass.
            await Task.Yield();
            Image ??= await _media.Picture(Message, Attachment, (int)Math.Ceiling(DisplayWidth * Math.Max(1, scale)));
            if (Image is null && Attachment.Kind == AttachmentKind.Gif &&
                await _media.LocalFile(Message, Attachment) is { } path && MediaService.IsVideoFile(path))
            {
                _isVideoFile = true;
                Changed(nameof(PlayVisibility));
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// The same attachment, as the core has it now (also the confirmed message after the echo).
    /// A picture already shown stays; one that hadn't loaded is tried again with the new details.
    /// </summary>
    public void Update(ChatMessage message, Attachment attachment)
    {
        Message = message;
        Attachment = attachment;
        if (Image is null && _loadRequested && !_loading)
        {
            _loadRequested = false;
            LoadPicture(_scale);
        }
    }

    private static (double, double) Size(Attachment attachment)
    {
        double width = attachment.Width, height = attachment.Height;
        if (width <= 0 || height <= 0)
        {
            width = height = 220;
        }
        var (boxWidth, boxHeight) = attachment.Kind == AttachmentKind.Sticker ? (StickerSize, StickerSize) : (MaxWidth, MaxHeight);
        var scale = Math.Min(1, Math.Min(boxWidth / width, boxHeight / height));
        return (Math.Max(60, Math.Round(width * scale)), Math.Max(60, Math.Round(height * scale)));
    }

    /// <summary>The pill's icon (Segoe Fluent Icons), title and second line.</summary>
    private static (string, string, string) Pill(Attachment attachment)
    {
        switch (attachment.Kind)
        {
            case AttachmentKind.Audio:
                return ("\uE8D6", attachment.Filename is { Length: > 0 } a ? a : "Voice Message", "");
            case AttachmentKind.File:
                return ("\uE8A5", attachment.Filename is { Length: > 0 } f ? f : "File", "");
            case AttachmentKind.Link:
                var host = Uri.TryCreate(attachment.Url, UriKind.Absolute, out var uri) ? uri.Host : "";
                var title = attachment.Title is { Length: > 0 } t ? t : attachment.Url ?? "Link";
                return ("\uE71B", title, attachment.Source is { Length: > 0 } source ? source : host);
            case AttachmentKind.Call:
                return Call(attachment);
            case AttachmentKind.Poll:
                return ("\uE9D2", attachment.Poll?.Question is { Length: > 0 } q ? q : attachment.Title ?? "Poll", "Poll");
            case AttachmentKind.Location:
                var place = attachment.Location;
                var name = place?.Name is { Length: > 0 } n ? n : place?.Live == true ? "Live location" : "Location";
                return ("\uE707", name, place?.Address ?? "");
            default:
                return ("\uE723", Formatting.AttachmentLabel(attachment), "");
        }
    }

    /// <summary>"Missed video call", "Audio call · 5 min" (CallCardView on macOS).</summary>
    private static (string, string, string) Call(Attachment attachment)
    {
        var call = attachment.Call;
        var video = call?.IsVideo == true;
        var glyph = video ? "\uE714" : "\uE717";
        var kind = video ? "Video call" : "Audio call";
        return call?.Outcome switch
        {
            "missed" => (glyph, video ? "Missed video call" : "Missed audio call", ""),
            "started" => (glyph, kind, "Ongoing"),
            _ => (glyph, kind, call is null ? "" : CallDuration(call)),
        };
    }

    private static string CallDuration(CallInfo call)
    {
        if (call.DurationText is { Length: > 0 } text)
        {
            return text;
        }
        if (call.Duration <= 0)
        {
            return "";
        }
        var span = TimeSpan.FromSeconds(call.Duration);
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes} min"
            : span.TotalMinutes >= 1 ? $"{(int)span.TotalMinutes} min"
            : $"{span.Seconds} s";
    }
}
