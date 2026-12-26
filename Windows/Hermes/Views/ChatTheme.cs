using System.Runtime.CompilerServices;
using Hermes.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;

namespace Hermes.Views;

/// <summary>
/// The open chat's Messenger theme, for the current appearance (BubbleColors on macOS): your
/// bubbles' color or gradient, the incoming bubbles' colors and text, and the background.
/// Chats without a theme get Messenger's default (solid blue). UI thread only.
/// </summary>
public static class ChatTheme
{
    /// <summary>Messenger's default theme: solid blue, a different blue in the dark variant.</summary>
    private static readonly Color DefaultLight = Hex("#0099ff")!.Value;
    private static readonly Color DefaultDark = Hex("#0e92eb")!.Value;
    private static readonly Color IncomingLight = Color.FromArgb(255, 0xE8, 0xE8, 0xEB);
    private static readonly Color IncomingDark = Color.FromArgb(255, 0x3B, 0x3B, 0x3D);

    /// <summary>Something changed: the chat, its theme or the appearance.</summary>
    public static event Action? Changed;

    public static IReadOnlyList<Color> Outgoing { get; private set; } = [DefaultLight];
    public static IReadOnlyList<Color> Incoming { get; private set; } = [IncomingLight];
    public static Color OutgoingText { get; private set; } = Colors.White;
    public static Color IncomingText { get; private set; } = Colors.Black;
    /// <summary>The theme colors incoming bubbles (else they're the plain gray).</summary>
    public static bool HasIncomingColors { get; private set; }
    /// <summary>The background for this appearance; null for themes without one.</summary>
    public static ChatThemeVariant? Background { get; private set; }
    public static string? ThreadId { get; private set; }

    /// <summary>The chat shown (null for none) and whether the app is dark.</summary>
    public static void Set(Conversation? conversation, bool dark)
    {
        var light = Parse(conversation?.BubbleColors);
        var darkColors = Parse(conversation?.BubbleColorsDark);
        // Each variant falls back to the other, then to Messenger blue.
        var outgoing = dark
            ? darkColors.Count > 0 ? darkColors : light.Count > 0 ? light : [DefaultDark]
            : light.Count > 0 ? light : darkColors.Count > 0 ? darkColors : [DefaultLight];
        var variant = conversation?.Theme is { } theme ? dark ? theme.Dark : theme.Light : null;
        var incoming = Parse(variant?.IncomingColors);
        Outgoing = outgoing;
        Incoming = incoming.Count > 0 ? incoming : [dark ? IncomingDark : IncomingLight];
        HasIncomingColors = incoming.Count > 0;
        OutgoingText = ContrastingText(Outgoing);
        IncomingText = variant?.IncomingTextColor is { } text && Hex(text) is { } textColor ? textColor
            : incoming.Count > 0 ? ContrastingText(incoming)
            : dark ? Colors.White : Colors.Black;
        Background = variant is { BackgroundId.Length: > 0 } or { BackgroundColors.Count: > 0 } ? variant : null;
        ThreadId = conversation?.Id;
        Changed?.Invoke();
    }

    /// <summary>Black or white, whichever reads better on the colors on average (a bubble shows any part of a gradient).</summary>
    private static Color ContrastingText(IReadOnlyList<Color> colors)
    {
        if (colors.Count == 0)
        {
            return Colors.White;
        }
        var luminance = colors.Average(c => 0.2126 * c.R / 255 + 0.7152 * c.G / 255 + 0.0722 * c.B / 255);
        return luminance > 0.55 ? Colors.Black : Colors.White;
    }

    public static List<Color> Parse(IEnumerable<string>? hex) =>
        (hex ?? []).Select(Hex).Where(c => c is not null).Select(c => c!.Value).ToList();

    /// <summary>A "#rrggbb" string as a color, null when malformed.</summary>
    public static Color? Hex(string hex) =>
        hex.Length == 7 && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : null;

    /// <summary>Stops spread evenly, top to bottom.</summary>
    public static GradientStopCollection Stops(IReadOnlyList<Color> colors)
    {
        var stops = new GradientStopCollection();
        for (var i = 0; i < colors.Count; i++)
        {
            stops.Add(new GradientStop { Color = colors[i], Offset = colors.Count == 1 ? 0 : (double)i / (colors.Count - 1) });
        }
        return stops;
    }
}

/// <summary>
/// Paints a bubble in the open chat's theme: <c>local:ThemeBubble.Side="Outgoing"</c> (or
/// "Incoming") on its Border, whose TextBlock child gets the text color. A gradient spans the
/// visible chat, top to bottom, as in Messenger's apps: each bubble shows the part of it where
/// it is, so it changes as the chat scrolls (EffectiveViewportChanged says where the visible
/// part is, in the bubble's own coordinates).
/// </summary>
public static class ThemeBubble
{
    public static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached(
        "Side", typeof(string), typeof(ThemeBubble), new PropertyMetadata(null, SideChanged));

    public static string? GetSide(DependencyObject element) => (string?)element.GetValue(SideProperty);
    public static void SetSide(DependencyObject element, string? value) => element.SetValue(SideProperty, value);

    private static readonly ConditionalWeakTable<Border, Painter> Painters = new();

    /// <summary>
    /// Links in a bubble's text: the text's color on your bubbles and on themed incoming ones
    /// (some themes have light or dark bubbles), the system's link color on plain incoming ones.
    /// </summary>
    public static void ColorLinks(TextBlock text)
    {
        var side = text.Parent is Border border ? GetSide(border) : null;
        var matchText = side == "Outgoing" || (side == "Incoming" && ChatTheme.HasIncomingColors);
        foreach (var link in text.Inlines.OfType<Microsoft.UI.Xaml.Documents.Hyperlink>())
        {
            if (matchText)
            {
                link.Foreground = text.Foreground;
            }
            else
            {
                link.ClearValue(Microsoft.UI.Xaml.Documents.TextElement.ForegroundProperty);
            }
        }
    }

    private static void SideChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is Border border && !Painters.TryGetValue(border, out _))
        {
            Painters.Add(border, new Painter(border));
        }
    }

    private sealed class Painter
    {
        private readonly Border _border;
        private Rect _viewport;
        private LinearGradientBrush? _gradient;
        private bool _subscribed;

        public Painter(Border border)
        {
            _border = border;
            border.Loaded += (_, _) => Attach();
            border.Unloaded += (_, _) => Detach();
            if (border.IsLoaded)
            {
                Attach();
            }
        }

        private void Attach()
        {
            if (!_subscribed)
            {
                _subscribed = true;
                ChatTheme.Changed += Paint;
                _border.EffectiveViewportChanged += ViewportChanged;
            }
            Paint();
        }

        // Unsubscribed while not shown, so the theme doesn't keep recycled rows alive.
        private void Detach()
        {
            if (_subscribed)
            {
                _subscribed = false;
                ChatTheme.Changed -= Paint;
                _border.EffectiveViewportChanged -= ViewportChanged;
            }
        }

        private void ViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
        {
            _viewport = args.EffectiveViewport;
            Place();
        }

        private void Paint()
        {
            var outgoing = GetSide(_border) == "Outgoing";
            var colors = outgoing ? ChatTheme.Outgoing : ChatTheme.Incoming;
            if (colors.Count > 1)
            {
                _gradient = new LinearGradientBrush { GradientStops = ChatTheme.Stops(colors), MappingMode = BrushMappingMode.Absolute };
                Place();
                _border.Background = _gradient;
            }
            else
            {
                _gradient = null;
                _border.Background = new SolidColorBrush(colors.Count == 1 ? colors[0] : Colors.Transparent);
            }
            if (_border.Child is TextBlock text)
            {
                text.Foreground = new SolidColorBrush(outgoing ? ChatTheme.OutgoingText : ChatTheme.IncomingText);
                ColorLinks(text);
            }
        }

        /// <summary>The gradient from the visible chat's top to its bottom, in the bubble's coordinates.</summary>
        private void Place()
        {
            if (_gradient is null || _viewport.Height <= 0 || double.IsInfinity(_viewport.Height))
            {
                return;
            }
            _gradient.StartPoint = new Point(0, _viewport.Y);
            _gradient.EndPoint = new Point(0, _viewport.Y + _viewport.Height);
        }
    }
}

/// <summary>
/// Theme background pictures, kept on disk by their ID (the links expire, the ID doesn't)
/// (ThemeBackgrounds on macOS).
/// </summary>
public static class ThemeBackgrounds
{
    private static readonly string Folder = Path.Combine(AppData.Folder, "themebackgrounds");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Dictionary<string, Task<string?>> Loading = [];
    /// <summary>Chats whose expired links were refreshed this session (once each, so a bad link can't loop).</summary>
    private static readonly HashSet<string> Refreshed = [];

    /// <summary>Removes the downloaded backgrounds (at logout).</summary>
    public static void Clear()
    {
        Refreshed.Clear();
        AppData.DeleteFolder(Folder);
    }

    /// <summary>The IDs are numbers; anything else isn't used as a file name.</summary>
    private static string? FileFor(string id) =>
        id.Length > 0 && id.All(char.IsAsciiDigit) ? Path.Combine(Folder, id + ".png") : null;

    /// <summary>
    /// The picture (downloaded once, however many ask). A link that fails makes the core fetch
    /// the chat's theme again (<paramref name="refresh"/>), which sends the chat with a fresh link.
    /// </summary>
    public static async Task<ImageSource?> Image(string id, string? url, string? threadId, Action<string> refresh)
    {
        if (FileFor(id) is not { } file)
        {
            return null;
        }
        if (!File.Exists(file))
        {
            if (!Loading.TryGetValue(id, out var task))
            {
                Loading[id] = task = Download(file, url);
            }
            var path = await task;
            Loading.Remove(id);
            if (path is null)
            {
                if (threadId is not null && Refreshed.Add(threadId))
                {
                    refresh(threadId);
                }
                return null;
            }
        }
        return new BitmapImage(new Uri(file));
    }

    private static async Task<string?> Download(string file, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
        {
            return null;
        }
        try
        {
            var data = await Http.GetByteArrayAsync(uri);
            Directory.CreateDirectory(Folder);
            var temporary = file + ".part";
            await File.WriteAllBytesAsync(temporary, data);
            File.Move(temporary, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
