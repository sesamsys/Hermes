using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;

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
        (Glyph, Title, Subtitle) = Pill(message, attachment);
    }

    public ChatMessage Message { get; private set; }
    public Attachment Attachment { get; private set; }
    public string Id => Attachment.Id;

    public bool IsPicture { get; }
    public Visibility PictureVisibility => IsPicture ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PillVisibility => IsPicture || IsVoice ? Visibility.Collapsed : Visibility.Visible;

    // MARK: Voice messages (played in the chat by VoicePlayer)

    private double _duration;
    private double _position;
    private bool _playing;
    private bool _voiceLoading;
    private string _voiceError = "";
    private bool _durationRequested;

    public bool IsVoice => Attachment.Kind == AttachmentKind.Audio;
    public Visibility VoiceVisibility => IsVoice ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Seconds; 0 until known (from the file, or once it plays).</summary>
    public double Duration
    {
        get => _duration;
        private set
        {
            if (Set(ref _duration, value))
            {
                Changed(nameof(SliderMaximum));
                Changed(nameof(CanSeek));
                Changed(nameof(TimeText));
            }
        }
    }
    public double Position { get => _position; private set { if (Set(ref _position, value)) Changed(nameof(TimeText)); } }
    /// <summary>The slider's end (1 while the length isn't known, so it can't be dragged yet).</summary>
    public double SliderMaximum => Duration > 0 ? Duration : 1;
    public bool CanSeek => Duration > 0;
    public string PlayGlyph => _playing ? Glyphs.Pause : Glyphs.Play;
    public string PlayLabel => _playing ? "Pause" : "Play";
    public Visibility VoiceLoadingVisibility => _voiceLoading ? Visibility.Visible : Visibility.Collapsed;
    public string SpeedText => VoicePlayer.Shared.SpeedText;
    public string VoiceError { get => _voiceError; private set { if (Set(ref _voiceError, value)) Changed(nameof(VoiceErrorVisibility)); } }
    public Visibility VoiceErrorVisibility => VoiceError.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>"0:12 / 0:45" while it's started, else its length.</summary>
    public string TimeText => Duration <= 0 ? (Position > 0 ? Clock(Position) : "")
        : Position > 0 || _playing ? $"{Clock(Position)} / {Clock(Duration)}" : Clock(Duration);

    private static string Clock(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"m\:ss");
    }

    public Task<string?> VoiceFile() => _media.LocalFile(Message, Attachment);

    /// <summary>Its row is shown: the length, from the file (downloaded once).</summary>
    public async Task LoadDuration()
    {
        if (!IsVoice || _durationRequested || Duration > 0)
        {
            return;
        }
        _durationRequested = true;
        // Called while the list lays out its rows: the file is opened after this pass.
        await Task.Yield();
        if (await VoiceFile() is not { } path)
        {
            return;
        }
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var properties = await file.Properties.GetMusicPropertiesAsync();
            if (properties.Duration.TotalSeconds > 0 && Duration <= 0)
            {
                Duration = properties.Duration.TotalSeconds;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // The length shows once it plays.
        }
    }

    public void SetVoiceState(bool playing, bool loading, string? error = null)
    {
        _playing = playing;
        _voiceLoading = loading;
        if (playing || error is not null)
        {
            VoiceError = error ?? "";
        }
        Changed(nameof(PlayGlyph));
        Changed(nameof(PlayLabel));
        Changed(nameof(VoiceLoadingVisibility));
        Changed(nameof(TimeText));
    }

    public void SetDuration(double seconds)
    {
        if (seconds > 0)
        {
            Duration = seconds;
        }
    }

    public void ShowPosition(double seconds) => Position = Duration > 0 ? Math.Min(seconds, Duration) : seconds;

    public void SpeedChanged() => Changed(nameof(SpeedText));

    /// <summary>Windows couldn't play it (a format it has no decoder for, or a broken file).</summary>
    public void VoiceFailed(string reason)
    {
        _media.Log($"Windows: playing voice message {Attachment.Id} of {Message.Id} failed: {reason}");
        SetVoiceState(playing: false, loading: false, error: "Windows can't play this voice message here. Right-click › Open plays it in another app.");
    }
    public double DisplayWidth { get; }
    public double DisplayHeight { get; }
    /// <summary>Stickers have no frame; other pictures have rounded corners on a gray placeholder.</summary>
    public CornerRadius Corners => Attachment.Kind == AttachmentKind.Sticker ? new CornerRadius(0) : new CornerRadius(16);
    public Brush? Placeholder => Attachment.Kind == AttachmentKind.Sticker
        ? null
        : AppResources.Brush("ControlFillColorSecondaryBrush");

    public ImageSource? Image { get => _image; private set => Set(ref _image, value); }

    /// <summary>A play button on videos (GIFs that are videos play in the chat instead).</summary>
    public Visibility PlayVisibility => Attachment.Kind == AttachmentKind.Video ? Visibility.Visible : Visibility.Collapsed;

    // MARK: GIFs that are videos (LoopingVideoView on macOS)

    private MediaPlayer? _loop;
    private bool _onScreen;

    /// <summary>
    /// Plays a GIF that Messenger sent as an MP4 (most are): muted and looping, in the bubble,
    /// only while its row is on screen (<see cref="SetOnScreen"/>). Null for other attachments.
    /// </summary>
    public MediaPlayer? LoopPlayer { get => _loop; private set { if (Set(ref _loop, value)) Changed(nameof(LoopVisibility)); } }

    public Visibility LoopVisibility => LoopPlayer is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// Its row was shown or hidden (scrolled away, reused for another, the chat closed). Only a
    /// GIF on screen has a player: each holds video memory, so one scrolled away (or in a chat
    /// that closed) lets it go, and gets a new one when it's back.
    /// </summary>
    public void SetOnScreen(bool onScreen)
    {
        _onScreen = onScreen;
        if (onScreen)
        {
            StartLoop();
        }
        else
        {
            StopLoop();
        }
    }

    /// <summary>The GIF's video file, once it turned out to be one.</summary>
    private string? _loopPath;

    private void StartLoop()
    {
        if (_loopPath is not { } path || !_onScreen || _loop is not null)
        {
            return;
        }
        var player = new MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = true,
            AutoPlay = false,
            Source = MediaSource.CreateFromUri(new Uri(path)),
        };
        LoopPlayer = player;
        player.Play();
    }

    private void StopLoop()
    {
        if (_loop is not { } player)
        {
            return;
        }
        // Off the presenter first, then released.
        LoopPlayer = null;
        player.Pause();
        player.Source = null;
        player.Dispose();
    }

    /// <summary>Has a file to save or show in Explorer (not links, calls, polls or places).</summary>
    public Visibility FileVisibility => Attachment.Kind is AttachmentKind.Image or AttachmentKind.Gif or AttachmentKind.Sticker
        or AttachmentKind.Video or AttachmentKind.Audio or AttachmentKind.File ? Visibility.Visible : Visibility.Collapsed;

    public string Glyph { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public Visibility SubtitleVisibility => Subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Only when the row is shown (the list creates rows as you scroll).</summary>
    public async Task LoadPicture(double scale)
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
            if (Image is null && Attachment.Kind == AttachmentKind.Gif && !_isVideoFile &&
                await _media.LocalFile(Message, Attachment) is { } path && MediaService.IsVideoFile(path))
            {
                _isVideoFile = true;
                _loopPath = path;
                StartLoop();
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
            LoadPicture(_scale).Forget();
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
    private static (string, string, string) Pill(ChatMessage message, Attachment attachment)
    {
        switch (attachment.Kind)
        {
            case AttachmentKind.Audio:
                return (Glyphs.Audio, attachment.Filename is { Length: > 0 } a ? a : "Voice Message", "");
            case AttachmentKind.File:
                return (Glyphs.Document, attachment.Filename is { Length: > 0 } f ? f : "File", "");
            case AttachmentKind.Link:
                var host = Uri.TryCreate(attachment.Url, UriKind.Absolute, out var uri) ? uri.Host : "";
                var title = attachment.Title is { Length: > 0 } t ? t : attachment.Url ?? "Link";
                return (Glyphs.Link, title, attachment.Source is { Length: > 0 } source ? source : host);
            case AttachmentKind.Call:
                return Call(message, attachment);
            case AttachmentKind.Poll:
                return (Glyphs.Poll, attachment.Poll?.Question is { Length: > 0 } q ? q : attachment.Title ?? "Poll", "Poll");
            case AttachmentKind.Location:
                var place = attachment.Location;
                var name = place?.Name is { Length: > 0 } n ? n : place?.Live == true ? "Live location" : "Location";
                return (Glyphs.MapPin, name, place?.Address ?? "");
            default:
                return (Glyphs.Attach, Formatting.AttachmentLabel(attachment), "");
        }
    }

    /// <summary>
    /// "Missed video call" (one you missed), "Audio call · No answer" (yours they didn't answer),
    /// "Audio call · 5 min" (CallText on macOS).
    /// </summary>
    private static (string, string, string) Call(ChatMessage message, Attachment attachment)
    {
        var call = attachment.Call;
        var video = call?.IsVideo == true;
        var glyph = video ? Glyphs.Video : Glyphs.Phone;
        var kind = video ? "Video call" : "Audio call";
        return call?.Outcome switch
        {
            "missed" when message.IsFromMe => (glyph, kind, "No answer · " + Formatting.MessageTime(message.Timestamp)),
            "missed" => (glyph, video ? "Missed video call" : "Missed audio call", Formatting.MessageTime(message.Timestamp)),
            "started" => (glyph, kind, "Ongoing"),
            _ => (glyph, kind, call is null ? "" : CallDuration(call)),
        };
    }

    // MARK: Calls (CallCardView on macOS)

    public bool IsCall => Attachment.Kind == AttachmentKind.Call;
    /// <summary>Call Back (in the browser), on every call.</summary>
    public Visibility CallBackVisibility => IsCall ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>The pill's icon: red on a call you missed.</summary>
    public Brush GlyphBrush => AppResources.Brush(
        IsCall && Attachment.Call?.Outcome == "missed" && !Message.IsFromMe ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");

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
