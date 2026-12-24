using Microsoft.UI.Xaml;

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
    }

    /// <summary>Another launch of the app: show the window that's already open.</summary>
    public static void BringToFront() => _window?.DispatcherQueue.TryEnqueue(() => _window.BringToFront());

    /// <summary>
    /// Keeps what went wrong in %APPDATA%\Hermes\windows-app.log (the core may be gone by then,
    /// so not core.log). Exceptions here carry no message contents.
    /// </summary>
    private static void WriteCrash(Exception? exception)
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
