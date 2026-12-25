using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Hermes;

/// <summary>
/// Starts the app once per user: launching it again brings the running window forward, so two
/// cores never share one data folder.
/// </summary>
public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // First (Velopack): run by the installer, an update or the uninstaller with its own
        // arguments, it does that and exits. The sign-in host is registered on install and
        // after each update (a new hermes-signin.exe), removed on uninstall.
        Velopack.VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => Core.SignInHost.Register())
            .OnAfterUpdateFastCallback(_ => Core.SignInHost.Register())
            .OnBeforeUninstallFastCallback(_ => Core.SignInHost.Unregister())
            .Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        var instance = AppInstance.FindOrRegisterForKey("main");
        if (!instance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Off the STA thread: waiting for it here would deadlock.
            Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }
        // A second launch (or a notification click that started one) is passed here.
        instance.Activated += (_, activation) => App.Activate(activation);
        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
