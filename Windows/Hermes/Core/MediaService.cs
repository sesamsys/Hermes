using System.Diagnostics;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace Hermes.Core;

/// <summary>
/// Attachments' files and pictures: downloads them through the core (media.download, which
/// also decrypts encrypted chats' media and keeps it in the media folder), shows pictures,
/// and opens files safely. ImageCache and ChatStore.localFile on macOS. UI thread only.
/// </summary>
public sealed class MediaService(ICoreClient core)
{
    private const int CacheSize = 300;

    // Opened in their app by a click. Anything else is shown in Explorer, never run: a chat
    // can send any file, and opening an .exe, .lnk or script would run it.
    private static readonly HashSet<string> OpenableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".heic", ".heif", ".tif", ".tiff",
        ".mp4", ".mov", ".m4v", ".webm", ".avi", ".mkv", ".3gp",
        ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".flac",
        ".pdf", ".txt",
    };

    private readonly ICoreClient _core = core;
    private readonly Dictionary<string, string> _files = [];             // message/attachment → local file
    private readonly Dictionary<string, Task<string?>> _downloads = [];  // in progress
    private readonly Dictionary<string, ImageSource> _images = [];
    private readonly Queue<string> _imageOrder = new();
    private readonly SemaphoreSlim _downloadSlots = new(4, 4);

    private static string Key(ChatMessage message, Attachment attachment) => message.Id + "/" + attachment.Id;

    /// <summary>A line in core.log (source=app).</summary>
    public void Log(string text) => _core.Log(text);

    /// <summary>The attachment's file on this PC, downloaded (and decrypted) the first time; null if that failed.</summary>
    public Task<string?> LocalFile(ChatMessage message, Attachment attachment)
    {
        var key = Key(message, attachment);
        if (attachment.LocalPath is { Length: > 0 } local && File.Exists(local))
        {
            return Task.FromResult<string?>(local);
        }
        if (_files.TryGetValue(key, out var known) && File.Exists(known))
        {
            return Task.FromResult<string?>(known);
        }
        if (message.Id.StartsWith("pending:", StringComparison.Ordinal))
        {
            return Task.FromResult<string?>(null); // Not on Messenger yet.
        }
        if (!_downloads.TryGetValue(key, out var download))
        {
            download = Download(message, attachment, key);
            _downloads[key] = download;
        }
        return download;
    }

    private async Task<string?> Download(ChatMessage message, Attachment attachment, string key)
    {
        await _downloadSlots.WaitAsync();
        try
        {
            var result = await _core.Call<PathResult>(CoreMethod.MediaDownload,
                new { threadID = message.ThreadId, messageID = message.Id, attachmentID = attachment.Id });
            if (result is { Path.Length: > 0 } && File.Exists(result.Path))
            {
                _files[key] = result.Path;
                return result.Path;
            }
            return null;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: downloading attachment {attachment.Id} of {message.Id} failed: {e.Message}");
            return null;
        }
        finally
        {
            _downloadSlots.Release();
            _downloads.Remove(key);
        }
    }

    /// <summary>
    /// The picture to show for a photo, GIF, sticker or video (its preview), decoded at about the
    /// size it's shown; null if there's none.
    /// </summary>
    public async Task<ImageSource?> Picture(ChatMessage message, Attachment attachment, int pixelWidth)
    {
        var key = Key(message, attachment);
        if (_images.TryGetValue(key, out var cached))
        {
            return cached;
        }
        ImageSource? image;
        if (attachment.Kind == AttachmentKind.Video)
        {
            // The preview picture: on the CDN, or a file the core saved (encrypted chats).
            image = Uri.TryCreate(attachment.PreviewUrl, UriKind.Absolute, out var preview)
                ? preview.IsFile ? await FromFile(preview.LocalPath, pixelWidth)
                : preview.Scheme is "https" or "http"
                    ? new BitmapImage(preview) { DecodePixelWidth = pixelWidth, DecodePixelType = DecodePixelType.Physical }
                    : null
                : null;
        }
        else
        {
            image = await LocalFile(message, attachment) is { } path ? await FromFile(path, pixelWidth) : null;
        }
        if (image is not null)
        {
            Remember(key, image);
        }
        return image;
    }

    /// <summary>
    /// A picture file at full size for the viewer, but no wider than <paramref name="maxWidth"/>
    /// pixels (a phone photo decoded at 12,000 pixels would take hundreds of megabytes). Not cached.
    /// </summary>
    public static Task<ImageSource?> FullPicture(string path, int maxWidth) => FromFile(path, maxWidth);

    /// <summary>The downloaded file is a video, though it's labelled a GIF (Messenger sends many GIFs as MP4s).</summary>
    public static bool IsVideoFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v" or ".webm";

    private static async Task<ImageSource?> FromFile(string path, int pixelWidth)
    {
        if (IsVideoFile(path))
        {
            return null;
        }
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            // pixelWidth already counts the screen's scale.
            var image = new BitmapImage { DecodePixelWidth = pixelWidth, DecodePixelType = DecodePixelType.Physical };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException ||
                                  e.HResult == unchecked((int)0x88982F50)) // WINCODEC_ERR_COMPONENTNOTFOUND
        {
            Debug.WriteLine($"Picture {Path.GetFileName(path)} couldn't be shown: {e.Message}");
            return null;
        }
    }

    private void Remember(string key, ImageSource image)
    {
        if (!_images.ContainsKey(key))
        {
            _imageOrder.Enqueue(key);
        }
        _images[key] = image;
        while (_imageOrder.Count > CacheSize)
        {
            _images.Remove(_imageOrder.Dequeue());
        }
    }

    // MARK: - Opening

    /// <summary>
    /// Opens a link in the browser, a picture, video, audio file, PDF or text in its app, and
    /// shows anything else in Explorer. Returns an error to show, or null.
    /// </summary>
    public async Task<string?> Open(ChatMessage message, Attachment attachment)
    {
        if (attachment.Kind == AttachmentKind.Link)
        {
            return await OpenLink(attachment.Url);
        }
        if (attachment.Kind == AttachmentKind.Location && attachment.Location is { } place)
        {
            var at = FormattableString.Invariant($"{place.Latitude},{place.Longitude}");
            return await OpenLink("https://www.bing.com/maps?q=" + Uri.EscapeDataString(at));
        }
        if (attachment.Kind is AttachmentKind.Call or AttachmentKind.Poll)
        {
            return null; // Nothing to open.
        }
        if (await LocalFile(message, attachment) is not { } path)
        {
            return "The attachment couldn't be downloaded.";
        }
        MarkFromInternet(path, message);
        if (OpenableExtensions.Contains(Path.GetExtension(path)))
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                return null;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // No app for it: show it instead.
            }
        }
        ShowInFolder(path);
        return null;
    }

    public async Task<string?> ShowInFolder(ChatMessage message, Attachment attachment)
    {
        if (await LocalFile(message, attachment) is not { } path)
        {
            return "The attachment couldn't be downloaded.";
        }
        MarkFromInternet(path, message);
        ShowInFolder(path);
        return null;
    }

    /// <summary>Copies the attachment to where the user chose. Returns an error to show, or null.</summary>
    public async Task<string?> SaveAs(ChatMessage message, Attachment attachment, nint window)
    {
        if (await LocalFile(message, attachment) is not { } path)
        {
            return "The attachment couldn't be downloaded.";
        }
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
            SuggestedFileName = Path.GetFileNameWithoutExtension(attachment.Filename is { Length: > 0 } name ? name : path),
        };
        var extension = Path.GetExtension(attachment.Filename is { Length: > 0 } n && Path.HasExtension(n) ? n : path);
        picker.FileTypeChoices.Add(extension.Length > 0 ? extension.TrimStart('.').ToUpperInvariant() + " file" : "File",
            [extension.Length > 0 ? extension : "."]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, window);
        if (await picker.PickSaveFileAsync() is not { } target)
        {
            return null;
        }
        try
        {
            File.Copy(path, target.Path, overwrite: true);
            MarkFromInternet(target.Path, message);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "Couldn't save it: " + e.Message;
        }
    }

    public static async Task<string?> OpenLink(string? link)
    {
        // Only web links: a message can carry any URL, and other schemes can start programs.
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            return "This link can't be opened.";
        }
        return await Windows.System.Launcher.LaunchUriAsync(uri) ? null : "The link couldn't be opened.";
    }

    private static void ShowInFolder(string path) =>
        // Windows paths can't contain quotes, so this argument can't be broken out of.
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();

    /// <summary>
    /// Marks someone else's file as downloaded from the internet (the Mark of the Web), so
    /// Windows warns before running it, as it does for browser downloads. Your own outgoing
    /// copies are left as they are.
    /// </summary>
    private static void MarkFromInternet(string path, ChatMessage message)
    {
        if (message.IsFromMe && path.StartsWith(OutgoingMedia.Folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Not NTFS (no alternate data streams): nothing to mark.
        }
    }
}
