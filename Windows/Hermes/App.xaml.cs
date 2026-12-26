using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace Hermes;

public partial class App : Application
{
    private static MainWindow? _window;

    /// <summary>The main window's handle, for the file pickers (unpackaged apps must give them one).</summary>
    public static nint WindowHandle { get; set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => WriteCrash(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
        // Started by a click on a notification (the app wasn't running): act on it now.
        Activate(AppInstance.GetCurrent().GetActivatedEventArgs());
    }

    /// <summary>Another launch of the app: show the window that's already open.</summary>
    public static void BringToFront() => _window?.DispatcherQueue.TryEnqueue(() => _window.BringToFront());

    /// <summary>Check for Updates… (the chat list's menu; Hermes › Check for Updates… on macOS).</summary>
    public static Task CheckForUpdates() => _window?.CheckForUpdates() ?? Task.CompletedTask;

    public static Task ShowAbout() => _window?.ShowAbout() ?? Task.CompletedTask;

    /// <summary>
    /// An activation passed on by another launch (Program.cs), or this one's: a notification
    /// click is handled, anything else brings the window forward.
    /// </summary>
    public static void Activate(AppActivationArguments activation)
    {
        if (_window is not { } window)
        {
            return;
        }
        if (activation.Kind == ExtendedActivationKind.AppNotification && activation.Data is AppNotificationActivatedEventArgs click)
        {
            window.DispatcherQueue.TryEnqueue(() => window.Notifier.Invoked(click));
        }
        else
        {
            BringToFront();
        }
    }

    /// <summary>
    /// Keeps what went wrong in %APPDATA%\Hermes\windows-app.log (the core may be gone by then,
    /// so not core.log). Exceptions here carry no message contents.
    /// </summary>
    internal static void WriteCrash(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hermes");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "windows-app.log"), $"{DateTime.Now:O} {exception}\n\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
