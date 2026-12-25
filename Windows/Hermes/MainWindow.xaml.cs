using System.ComponentModel;
using Hermes.Core;
using Hermes.ViewModels;
using Hermes.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Hermes;

/// <summary>
/// The app's one window: the sign-in screen while logged out, the chats otherwise
/// (AppDelegate and MainWindowController on macOS).
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly HermesCore _core;
    private readonly ChatStore _store;
    private SignInView? _signIn;
    private ChatsView? _chats;

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        App.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Hermes.ico"));
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        // Where you left it, or a size that fits the screen, centered (not where Windows puts it).
        WindowPlacement.Restore(AppWindow, scale);
        AppWindow.Closing += (_, _) => WindowPlacement.Save(AppWindow);

        _core = new HermesCore(DispatcherQueue);
        _store = new ChatStore(_core);
        _store.PropertyChanged += StoreChanged;
        Notifier = new Notifier(_store, _core, DispatcherQueue);
        Notifier.Register();
        _badge = new TaskbarBadge(_store, App.WindowHandle);
        _core.Stopped += reason => ShowProblem("Hermes's core stopped unexpectedly. " + reason);
        Activated += (_, e) => _store.IsActive = e.WindowActivationState != WindowActivationState.Deactivated;
        Closed += (_, _) =>
        {
            Notifier.Unregister();
            _core.Stop();
        };
        StartCore();
        StartUpdates();
        UiWatchdog.Start(DispatcherQueue, _core);
    }

    /// <summary>Message and reaction notifications; also handles clicks on them.</summary>
    public Notifier Notifier { get; }

    private readonly TaskbarBadge _badge;

    /// <summary>Starts the core again, e.g. so it picks up a session staged by signing in again.</summary>
    public void RestartCore()
    {
        _core.Stop();
        StartCore();
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private void StartCore()
    {
        try
        {
            _store.Reset();
            _core.Start();
            ShowLoading("");
        }
        catch (Exception e) when (e is FileNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowProblem("Hermes couldn't start its core: " + e.Message);
        }
    }

    private void StoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ChatStore.State))
        {
            return;
        }
        if (_store.State == ConnectionState.LoggedOut)
        {
            _signIn ??= new SignInView(_core, _store, RestartCore);
            _signIn.Reset();
            Show(_signIn);
        }
        else if (_store.State.Length > 0)
        {
            _chats ??= new ChatsView(_store);
            Show(_chats);
        }
    }

    private void Show(FrameworkElement view)
    {
        Loading.Visibility = Visibility.Collapsed;
        foreach (var child in Root.Children.Where(c => c != Loading).ToList())
        {
            if (child != view)
            {
                Root.Children.Remove(child);
            }
        }
        if (!Root.Children.Contains(view))
        {
            Root.Children.Add(view);
        }
    }

    private void ShowLoading(string text)
    {
        Show(Loading);
        Loading.Visibility = Visibility.Visible;
        LoadingRing.IsActive = true;
        LoadingText.Text = text;
        RestartButton.Visibility = Visibility.Collapsed;
    }

    private void ShowProblem(string text)
    {
        ShowLoading(text);
        LoadingRing.IsActive = false;
        RestartButton.Visibility = Visibility.Visible;
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => RestartCore();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
