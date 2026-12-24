using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Hermes.ViewModels;

namespace Hermes.Core;

/// <summary>
/// The number of unread chats (not muted) on the taskbar button (DockBadge on macOS). Windows'
/// badge API needs a packaged app, so it's an overlay icon (ITaskbarList3), drawn here.
/// </summary>
public sealed class TaskbarBadge
{
    private readonly ChatStore _store;
    private readonly nint _window;
    private ITaskbarList3? _taskbar;
    private nint _icon;
    private int _shown = -1;

    public TaskbarBadge(ChatStore store, nint window)
    {
        _store = store;
        _window = window;
        _store.ConversationsChanged += Update;
    }

    public void Update()
    {
        var unread = _store.Conversations.Count(c => c.IsUnread && !c.Conversation.IsMuted);
        if (unread == _shown)
        {
            return;
        }
        try
        {
            _taskbar ??= CreateTaskbar();
            if (_taskbar is null)
            {
                return;
            }
            var icon = unread > 0 ? Draw(unread > 99 ? "99+" : unread.ToString()) : 0;
            _taskbar.SetOverlayIcon(_window, icon, unread > 0 ? $"{unread} unread chats" : null);
            if (_icon != 0)
            {
                DestroyIcon(_icon);
            }
            _icon = icon;
            _shown = unread;
        }
        catch (COMException)
        {
            // No taskbar button yet (or Explorer restarting): the next change tries again.
            _taskbar = null;
        }
    }

    private static ITaskbarList3? CreateTaskbar()
    {
        if (Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090")) is not { } type ||
            Activator.CreateInstance(type) is not ITaskbarList3 taskbar)
        {
            return null;
        }
        taskbar.HrInit();
        return taskbar;
    }

    /// <summary>A red circle with the number in white (wider for two or three digits).</summary>
    private static nint Draw(string text)
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var red = new SolidBrush(Color.FromArgb(255, 232, 17, 35));
            g.FillEllipse(red, 0, 0, size - 1, size - 1);
            var points = text.Length switch { 1 => 19f, 2 => 15f, _ => 11f };
            using var font = new Font("Segoe UI", points, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size, size + 1), format);
        }
        return bitmap.GetHicon();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    // The taskbar's COM interface: every method up to SetOverlayIcon, in order.
    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        // ITaskbarList
        void HrInit();
        void AddTab(nint hwnd);
        void DeleteTab(nint hwnd);
        void ActivateTab(nint hwnd);
        void SetActiveAlt(nint hwnd);
        // ITaskbarList2
        void MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        // ITaskbarList3
        void SetProgressValue(nint hwnd, ulong completed, ulong total);
        void SetProgressState(nint hwnd, int flags);
        void RegisterTab(nint tab, nint mdi);
        void UnregisterTab(nint tab);
        void SetTabOrder(nint tab, nint insertBefore);
        void SetTabActive(nint tab, nint mdi, uint reserved);
        void ThumbBarAddButtons(nint hwnd, uint count, nint buttons);
        void ThumbBarUpdateButtons(nint hwnd, uint count, nint buttons);
        void ThumbBarSetImageList(nint hwnd, nint imageList);
        void SetOverlayIcon(nint hwnd, nint icon, [MarshalAs(UnmanagedType.LPWStr)] string? description);
    }
}
