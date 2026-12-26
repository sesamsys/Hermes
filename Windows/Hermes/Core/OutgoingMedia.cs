using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Hermes.Core;

/// <summary>
/// Files staged for sending (App/Core/OutgoingMedia.swift). Each is copied into its own folder
/// in %APPDATA%\Hermes\outgoing (keeping its name), so a sent message keeps showing its picture
/// even if the original moves; pictures Messenger can't show (HEIC, TIFF, BMP) become JPEGs.
/// </summary>
public static class OutgoingMedia
{
    public static string Folder { get; } = Path.Combine(AppData.Folder, "outgoing");

    private static readonly HashSet<string> Converted = new(StringComparer.OrdinalIgnoreCase)
    {
        ".heic", ".heif", ".tif", ".tiff", ".bmp",
    };

    private static readonly HashSet<string> AlbumExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".tif", ".tiff", ".bmp",
        ".mp4", ".mov", ".m4v", ".webm",
    };

    /// <summary>Removes the copies of sent files (at logout).</summary>
    public static void Clear() => AppData.DeleteFolder(Folder);

    /// <summary>Photos and videos go in one message together (GIFs and files don't).</summary>
    public static bool IsAlbumMedia(string path) => AlbumExtensions.Contains(Path.GetExtension(path));

    private static string NewSlot()
    {
        var slot = Path.Combine(Folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(slot);
        return slot;
    }

    /// <summary>Where a voice message is recorded (VoiceRecorder), in its own folder like the other files sent.</summary>
    public static string NewVoicePath() => Path.Combine(NewSlot(), "Voice message.m4a");

    /// <summary>The copy to send: converted to JPEG if Messenger can't show the picture as it is.</summary>
    public static async Task<string> Prepare(string path)
    {
        var slot = NewSlot();
        var name = Path.GetFileName(path);
        if (Converted.Contains(Path.GetExtension(path)))
        {
            var jpeg = Path.Combine(slot, Path.GetFileNameWithoutExtension(name) + ".jpg");
            if (await ToJpeg(path, jpeg))
            {
                return jpeg;
            }
        }
        var copy = Path.Combine(slot, name);
        await Task.Run(() => File.Copy(path, copy));
        return copy;
    }

    /// <summary>A pasted picture, saved as a PNG to send.</summary>
    public static async Task<string> SavePasted(RandomAccessStreamReference bitmap)
    {
        var path = Path.Combine(NewSlot(), "Pasted Image.png");
        using var source = await bitmap.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(source);
        using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var file = await StorageFile.GetFileFromPathAsync(await CreateEmpty(path));
        using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(pixels);
        await encoder.FlushAsync();
        return path;
    }

    private static async Task<bool> ToJpeg(string source, string target)
    {
        try
        {
            var input = await StorageFile.GetFileFromPathAsync(source);
            using var stream = await input.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            // Turned the right way up: the JPEG doesn't keep the original's orientation tag.
            using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            var file = await StorageFile.GetFileFromPathAsync(await CreateEmpty(target));
            using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
            var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.9, Windows.Foundation.PropertyType.Single) };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
            encoder.SetSoftwareBitmap(pixels);
            await encoder.FlushAsync();
            return true;
        }
        catch (Exception)
        {
            // No decoder for it here (HEIC needs Windows's HEIF extension): sent as it is.
            try { File.Delete(target); } catch (IOException) { }
            return false;
        }
    }

    private static async Task<string> CreateEmpty(string path)
    {
        await File.WriteAllBytesAsync(path, []);
        return path;
    }
}
