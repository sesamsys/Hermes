using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hermes.Core;

/// <summary>
/// Link previews: a picture, title and site (LinkPreviews.swift on macOS). Web pages' details
/// come from their Open Graph tags (macOS asks Apple's LinkPresentation), fetched once and kept
/// in memory and in <c>linkpreviews\</c>; Facebook and Instagram links use Messenger's own card
/// when the message has one (their pages need a login).
/// <para>
/// A preview fetches a page someone sent you, as Messages and the Mac app do. So it's careful:
/// http and https only, never an address on this PC or your network (checked when connecting,
/// for every redirect), at most 512 KB of the page (only its meta tags are read) and 5 MB of picture.
/// </para>
/// </summary>
public static partial class LinkPreviews
{
    public sealed record Preview(Uri? Url, string Title, string? Subtitle, string? Site, string? ImagePath, Uri? ImageUrl,
                                 double? ImageAspect);

    /// <summary>Where a message's preview comes from: a web page to fetch, or Messenger's card.</summary>
    public abstract record Source;
    public sealed record WebSource(Uri Url) : Source;
    public sealed record CardSource(Uri? Url, string? Title, string? Subtitle, string? Site, Uri? ImageUrl, double? ImageAspect) : Source;

    /// <summary>Web pages' pictures are shown in the shape most share pictures have (1.91:1), cropped.</summary>
    public const double WebImageAspect = 1 / 1.91;

    private const int MaxPageBytes = 512 * 1024;
    private const int MaxImageBytes = 5 * 1024 * 1024;
    private static readonly string Folder = Path.Combine(AppData.Folder, "linkpreviews");
    private static readonly Dictionary<Uri, Preview> Web = [];
    private static readonly Dictionary<Uri, Task<Preview?>> InFlight = [];

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectCallback = ConnectPublicOnly,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders =
        {
            // Pages send their share tags to browsers; a plain client often gets less.
            { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36" },
            { "Accept", "text/html,application/xhtml+xml;q=0.9,image/*;q=0.8" },
        },
    };

    // MARK: - Finding the link in a message

    private static readonly string[] FacebookDomains =
        ["facebook.com", "fb.com", "fb.watch", "fb.me", "messenger.com", "m.me", "instagram.com", "instagr.am"];

    [GeneratedRegex(@"\b(?:https?://|www\.)[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    /// <summary>
    /// The web links in a text (MessageFormatting.links on macOS): http and https ones, and
    /// "www." ones (as https), without punctuation that ends a sentence. Offsets in UTF-16.
    /// </summary>
    public static IEnumerable<(int Start, int Length, Uri Url)> LinksIn(string text)
    {
        foreach (Match match in LinkPattern().Matches(text))
        {
            var link = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"');
            // A ")" that closes one opened before the link isn't part of it.
            if (link.EndsWith(')') && !link.Contains('('))
            {
                link = link.TrimEnd(')');
            }
            var absolute = link.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + link : link;
            if (link.Length > 4 && Uri.TryCreate(absolute, UriKind.Absolute, out var url) && IsWeb(url) && url.Host.Contains('.'))
            {
                yield return (match.Index, link.Length, url);
            }
        }
    }

    /// <summary>The first web link in the text.</summary>
    public static Uri? FirstLink(string text) => LinksIn(text).Select(l => l.Url).FirstOrDefault();

    /// <summary>
    /// What a message's preview shows: the first web link in its text (or the card's link), or
    /// for Facebook and Instagram links (and cards without a link), Messenger's card. A
    /// Facebook link without a card (sent as text) is fetched like any other.
    /// </summary>
    public static Source? SourceFor(string text, IReadOnlyList<Attachment> attachments)
    {
        var textUrl = FirstLink(text);
        if (textUrl is not null && !IsFacebook(textUrl))
        {
            return new WebSource(textUrl);
        }
        if (attachments.FirstOrDefault(a => a.Kind == AttachmentKind.Link) is not { } attachment)
        {
            return textUrl is null ? null : new WebSource(textUrl);
        }
        var cardUrl = Uri.TryCreate(attachment.Url, UriKind.Absolute, out var u) && IsWeb(UnwrapRedirect(u)) ? UnwrapRedirect(u) : textUrl;
        // A shared place links to Maps and has its own card: not fetched.
        if (cardUrl is not null && !IsFacebook(cardUrl) && !IsMaps(cardUrl))
        {
            return new WebSource(cardUrl);
        }
        var title = attachment.Title is { Length: > 0 } t ? t : null;
        var imageUrl = Uri.TryCreate(attachment.PreviewUrl, UriKind.Absolute, out var image) && image.Scheme == "https" ? image : null;
        if (title is null && imageUrl is null)
        {
            return cardUrl is not null && !IsMaps(cardUrl) ? new WebSource(cardUrl) : null;
        }
        double? aspect = attachment.Width > 0 && attachment.Height > 0 ? (double)attachment.Height / attachment.Width : null;
        var site = attachment.Source is { Length: > 0 } s ? s : cardUrl is null ? null : SiteOf(cardUrl);
        return new CardSource(cardUrl, title, attachment.Subtitle is { Length: > 0 } sub ? sub : null, site, imageUrl, aspect);
    }

    /// <summary>The preview links to Maps, so it already shows the place a location attachment would.</summary>
    public static bool CoversLocation(Source? source) => source switch
    {
        WebSource web => IsMaps(web.Url),
        CardSource card => card.Url is { } url && IsMaps(url),
        _ => false,
    };

    /// <summary>The text is just a link (then only the preview shows).</summary>
    public static bool IsOnlyLink(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length == 0 || LinksIn(trimmed).FirstOrDefault() is { Start: 0 } link && link.Length == trimmed.Length;
    }

    private static bool IsWeb(Uri url) => url.Scheme is "http" or "https";

    private static bool IsFacebook(Uri url)
    {
        var host = url.Host.ToLowerInvariant();
        return FacebookDomains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));
    }

    private static bool IsMaps(Uri url)
    {
        var host = url.Host.ToLowerInvariant();
        return host.Contains("maps.") || host.EndsWith("goo.gl", StringComparison.Ordinal) || url.AbsolutePath.Contains("/maps");
    }

    /// <summary>l.facebook.com/l.php?u=&lt;real URL&gt; → the real URL.</summary>
    private static Uri UnwrapRedirect(Uri url)
    {
        if (!url.Host.StartsWith("l.facebook.com", StringComparison.OrdinalIgnoreCase) &&
            !url.Host.StartsWith("lm.facebook.com", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }
        var target = System.Web.HttpUtility.ParseQueryString(url.Query)["u"];
        return Uri.TryCreate(target, UriKind.Absolute, out var real) ? real : url;
    }

    public static string? SiteOf(Uri url) =>
        url.Host.Length == 0 ? null : url.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.Host[4..] : url.Host;

    // MARK: - What to show

    /// <summary>What's known now: a loaded preview, the card, or the site's name while the page loads.</summary>
    public static Preview Current(Source source) => source switch
    {
        WebSource web => Cached(web.Url) ?? new Preview(web.Url, SiteOf(web.Url) ?? web.Url.OriginalString, null, SiteOf(web.Url), null, null, null),
        CardSource card => new Preview(card.Url, card.Title ?? card.Site ?? "Link", card.Subtitle, card.Site, null, card.ImageUrl, card.ImageAspect),
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    /// <summary>Forgets the fetched previews, on disk and in memory (at logout).</summary>
    public static void Clear()
    {
        Web.Clear();
        AppData.DeleteFolder(Folder);
    }

    /// <summary>A web page's preview once fetched (null when nothing new: a card, or already loaded).</summary>
    public static async Task<Preview?> Load(Source source)
    {
        if (source is not WebSource { Url: var url } || Cached(url) is not null)
        {
            return null;
        }
        if (!InFlight.TryGetValue(url, out var task))
        {
            InFlight[url] = task = Fetch(url);
        }
        var fetched = await task;
        InFlight.Remove(url);
        // A failure becomes the plain link (not tried again until the next launch).
        var preview = fetched ?? new Preview(url, SiteOf(url) ?? url.OriginalString, null, SiteOf(url), null, null, null);
        Web[url] = preview;
        return preview;
    }

    private sealed record Stored(string Title, string? Site, bool HasImage);

    private static string FileFor(Uri url, string extension) =>
        Path.Combine(Folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri))) + extension);

    private static Preview? Cached(Uri url)
    {
        if (Web.TryGetValue(url, out var preview))
        {
            return preview;
        }
        try
        {
            var json = FileFor(url, ".json");
            if (!File.Exists(json) || JsonSerializer.Deserialize<Stored>(File.ReadAllText(json)) is not { } stored)
            {
                return null;
            }
            var image = FileFor(url, ".img");
            var hasImage = stored.HasImage && File.Exists(image);
            preview = new Preview(url, stored.Title, null, stored.Site, hasImage ? image : null, null, hasImage ? WebImageAspect : null);
            Web[url] = preview;
            return preview;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // MARK: - Fetching a page

    private static async Task<Preview?> Fetch(Uri url)
    {
        try
        {
            var (finalUrl, html) = await ReadHead(url);
            if (html is null)
            {
                return null;
            }
            var tags = MetaTags(html);
            var site = tags.GetValueOrDefault("og:site_name") is { Length: > 0 } name ? name : SiteOf(finalUrl);
            var title = FirstOf(tags, "og:title", "twitter:title") ?? TitleTag(html);
            Uri? imageUrl = FirstOf(tags, "og:image:secure_url", "og:image", "twitter:image", "twitter:image:src") is { } image &&
                            Uri.TryCreate(finalUrl, WebUtility.HtmlDecode(image), out var resolved) && IsWeb(resolved) ? resolved : null;
            string? imagePath = null;
            if (imageUrl is not null && await DownloadImage(imageUrl) is { } bytes)
            {
                Directory.CreateDirectory(Folder);
                imagePath = FileFor(url, ".img");
                await File.WriteAllBytesAsync(imagePath, bytes);
            }
            // A Facebook or Instagram page that needs a login has no picture: a plain link then.
            if (IsFacebook(url) && imagePath is null)
            {
                return null;
            }
            title = title is { Length: > 0 } ? WebUtility.HtmlDecode(title).Trim() : site ?? url.OriginalString;
            Directory.CreateDirectory(Folder);
            await File.WriteAllTextAsync(FileFor(url, ".json"), JsonSerializer.Serialize(new Stored(title, site, imagePath is not null)));
            return new Preview(url, title, null, site, imagePath, null, imagePath is null ? null : WebImageAspect);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The page's start (up to its head's end, at most 512 KB), and where it ended up after redirects.</summary>
    private static async Task<(Uri, string?)> ReadHead(Uri url)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        var finalUrl = response.RequestMessage?.RequestUri ?? url;
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml"))
        {
            return (finalUrl, null);
        }
        await using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[MaxPageBytes];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length))) > 0)
        {
            length += read;
            // What just came, with the end of what came before (a tag split between reads).
            var start = Math.Max(0, length - read - 16);
            if (Encoding.UTF8.GetString(buffer, start, length - start).Contains("</head>", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }
        return (finalUrl, Encoding.UTF8.GetString(buffer, 0, length));
    }

    private static async Task<byte[]?> DownloadImage(Uri url)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.Ordinal) != true ||
            response.Content.Headers.ContentLength > MaxImageBytes)
        {
            return null;
        }
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            if (memory.Length + read > MaxImageBytes)
            {
                return null;
            }
            memory.Write(buffer, 0, read);
        }
        return memory.Length > 0 ? memory.ToArray() : null;
    }

    [GeneratedRegex(@"<meta\s[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaPattern();

    [GeneratedRegex(@"\b(property|name|content)\s*=\s*(""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase)]
    private static partial Regex AttributePattern();

    [GeneratedRegex(@"<title[^>]*>([^<]*)</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitlePattern();

    /// <summary>The page's meta tags by property or name (the first of each), lowercased.</summary>
    private static Dictionary<string, string> MetaTags(string html)
    {
        var tags = new Dictionary<string, string>();
        foreach (Match meta in MetaPattern().Matches(html))
        {
            string? key = null, content = null;
            foreach (Match attribute in AttributePattern().Matches(meta.Value))
            {
                var value = attribute.Groups[3].Success ? attribute.Groups[3].Value : attribute.Groups[4].Value;
                if (attribute.Groups[1].Value.Equals("content", StringComparison.OrdinalIgnoreCase))
                {
                    content = value;
                }
                else
                {
                    key ??= value.ToLowerInvariant();
                }
            }
            if (key is not null && content is { Length: > 0 })
            {
                tags.TryAdd(key, content);
            }
        }
        return tags;
    }

    private static string? FirstOf(Dictionary<string, string> tags, params string[] keys) =>
        keys.Select(k => tags.GetValueOrDefault(k)).FirstOrDefault(v => v is { Length: > 0 });

    private static string? TitleTag(string html) => TitlePattern().Match(html) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// Connects only to public addresses: a link (or a redirect) to this PC or your network
    /// isn't fetched. The address checked is the one connected to, so a name can't change in between.
    /// </summary>
    private static async ValueTask<Stream> ConnectPublicOnly(SocketsHttpConnectionContext context, CancellationToken cancellation)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellation);
        var address = addresses.FirstOrDefault(IsPublic)
                      ?? throw new HttpRequestException($"{context.DnsEndPoint.Host} isn't a public address");
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellation);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 10 || b[0] == 0 || b[0] >= 224 ||
                     (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||   // carrier-grade NAT
                     (b[0] == 169 && b[1] == 254) ||                 // link-local
                     (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                     (b[0] == 192 && b[1] == 168) ||
                     (b[0] == 192 && b[1] == 0 && b[2] == 0) ||
                     (b[0] == 198 && (b[1] == 18 || b[1] == 19)));
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast ||
                     (b[0] & 0xFE) == 0xFC); // unique local (fc00::/7)
        }
        return false;
    }
}
