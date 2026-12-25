using System.Text.Json;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Hermes.Core;

/// <summary>
/// Where the main window opens (MainWindowController's saved frame on macOS): where you left it,
/// its size and whether it was maximized, if that's still on a screen; else, the first time, a
/// default size that fits the screen's work area (less the taskbar), centered. Without this,
/// Windows placed the window itself, often with its bottom off the screen.
/// </summary>
public static class WindowPlacement
{
    private static readonly string File = Path.Combine(AppData.Folder, "windows-window.json");

    private sealed record Saved(int X, int Y, int Width, int Height, bool Maximized);

    /// <summary>The default size, in pixels at 100% (scaled by the screen's).</summary>
    private const double DefaultWidth = 1100, DefaultHeight = 760;

    public static void Restore(AppWindow window, double scale)
    {
        if (Load() is { } saved && OnScreen(saved) is { } fitted)
        {
            window.MoveAndResize(fitted);
            if (saved.Maximized && window.Presenter is OverlappedPresenter presenter)
            {
                presenter.Maximize();
            }
            return;
        }
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = (int)Math.Min(DefaultWidth * scale, area.Width * 0.9);
        var height = (int)Math.Min(DefaultHeight * scale, area.Height * 0.9);
        window.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    /// <summary>Remembers the window's place (its restored size and place when it's maximized; not when minimized).</summary>
    public static void Save(AppWindow window)
    {
        if (window.Presenter is not OverlappedPresenter presenter || presenter.State == OverlappedPresenterState.Minimized)
        {
            return;
        }
        var maximized = presenter.State == OverlappedPresenterState.Maximized;
        // A maximized window's own rectangle is the screen's: keep the last restored one then.
        var rect = maximized && Load() is { } previous
            ? new RectInt32(previous.X, previous.Y, previous.Width, previous.Height)
            : new RectInt32(window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height);
        try
        {
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(new Saved(rect.X, rect.Y, rect.Width, rect.Height, maximized)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not remembered: it opens at the default place next time.
        }
    }

    private static Saved? Load()
    {
        try
        {
            return System.IO.File.Exists(File) ? JsonSerializer.Deserialize<Saved>(System.IO.File.ReadAllText(File)) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The saved place, made to fit the screen it's on (a screen may have become smaller, or the
    /// taskbar moved); null if its title bar isn't on any screen any more (a screen unplugged).
    /// </summary>
    private static RectInt32? OnScreen(Saved saved)
    {
        if (saved.Width < 200 || saved.Height < 200)
        {
            return null;
        }
        var titleBar = new PointInt32(saved.X + saved.Width / 2, saved.Y + 10);
        var area = DisplayArea.GetFromPoint(titleBar, DisplayAreaFallback.None)?.WorkArea;
        if (area is not { } work || titleBar.X < work.X || titleBar.X >= work.X + work.Width ||
            titleBar.Y < work.Y || titleBar.Y >= work.Y + work.Height)
        {
            return null;
        }
        var width = Math.Min(saved.Width, work.Width);
        var height = Math.Min(saved.Height, work.Height);
        var x = Math.Clamp(saved.X, work.X, work.X + work.Width - width);
        var y = Math.Clamp(saved.Y, work.Y, work.Y + work.Height - height);
        return new RectInt32(x, y, width, height);
    }
}
