using System.Security.Cryptography;
using System.Text;

namespace Hermes.Core;

/// <summary>
/// People's pictures for notifications. Windows shows an unpackaged app's notification picture
/// only from a file, so each Facebook picture is downloaded once into
/// %LOCALAPPDATA%\Hermes\NotificationPictures (it's a cache: safe to delete).
/// </summary>
public static class NotificationPictures
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hermes", "NotificationPictures");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Removes the downloaded pictures (at logout).</summary>
    public static void Clear() => AppData.DeleteFolder(Folder);

    /// <summary>A local file:// picture for the link, or null (no link, not Facebook's, or the download failed).</summary>
    public static async Task<Uri?> Local(string? link)
    {
        // Only Facebook's picture servers: a link from the core, fetched without any cookies.
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host.EndsWith(".fbcdn.net", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".fbsbx.com", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        // The same picture has a new signature in its query now and then: keyed without it.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.Host + uri.AbsolutePath)))[..32];
        var path = Path.Combine(Folder, key + ".jpg");
        if (File.Exists(path))
        {
            return new Uri(path);
        }
        try
        {
            Directory.CreateDirectory(Folder);
            var data = await Http.GetByteArrayAsync(uri);
            if (data.Length == 0 || data.Length > 2_000_000)
            {
                return null;
            }
            var temporary = path + ".tmp";
            await File.WriteAllBytesAsync(temporary, data);
            File.Move(temporary, path, overwrite: true);
            return new Uri(path);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
