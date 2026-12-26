using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Hermes.Views;

/// <summary>
/// Signing in through the browser: Windows/SignInExtension hands the session to hermesd
/// (LoginWindowController on macOS).
/// </summary>
public sealed partial class SignInView : UserControl
{
    private readonly HermesCore _core;
    private readonly Action _restartCore;
    private bool _waiting;

    public SignInView(HermesCore core, ChatStore store, Action restartCore)
    {
        _core = core;
        _restartCore = restartCore;
        InitializeComponent();
        store.SignInFinished += Finished;
        Reset();
    }

    /// <summary>Back to the start (logged out again, or the core restarted).</summary>
    public void Reset()
    {
        _waiting = false;
        ShowStep(SignInSupport.HostInstalled() ? 2 : 1);
        ShowStatus("");
        Action.Content = "Sign In";
        Action.IsEnabled = true;
        // The default browser can change while Hermes runs; this is checked again on each click.
        AddExtension.Content = SignInSupport.ExtensionStorePage()?.Label ?? "How to add it";
    }

    /// <summary>Opens the extension's store page in the default browser, or how to load it unpacked.</summary>
    private async void AddExtension_Click(object sender, RoutedEventArgs e)
    {
        var store = SignInSupport.ExtensionStorePage();
        AddExtension.Content = store?.Label ?? "How to add it";
        if (!await Windows.System.Launcher.LaunchUriAsync(store?.Page ?? SignInSupport.SetupHelp))
        {
            ShowStatus("The browser couldn't be opened.", error: true);
        }
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (!SignInSupport.HostInstalled())
        {
            ShowStep(1);
            // The installer registers the host; a build from source needs Windows\install-signin.ps1.
            ShowStatus("The Hermes Sign In helper isn't registered on this PC. Reinstall Hermes (or, for a build, run Windows\\install-signin.ps1), then choose Try Again.", error: true);
            Action.Content = "Try Again";
            return;
        }
        if (!SignInSupport.DefaultBrowserSupported())
        {
            ShowStatus("Signing in works with Edge or Chrome as your default browser. Change it in Settings › Apps › Default apps, then choose Try Again.", error: true);
            Action.Content = "Try Again";
            return;
        }
        ShowStep(2);
        Action.IsEnabled = false;
        try
        {
            await _core.Call<SignInStarted>("signin.start", new { open = true });
            _waiting = true;
            ShowStatus("Finish signing in in your browser. Hermes continues by itself.");
            Action.Content = "Open Browser Again";
        }
        catch (CoreException ex)
        {
            ShowStatus("Browser sign-in couldn't start: " + ex.Message, error: true);
            Action.Content = "Try Again";
        }
        finally
        {
            Action.IsEnabled = true;
        }
    }

    private void Finished(SignInEvent result)
    {
        if (!_waiting)
        {
            return;
        }
        _waiting = false;
        switch (result.State)
        {
            case SignInState.Complete:
                ShowStep(3);
                ShowStatus("Finishing sign-in…");
                Action.IsEnabled = false;
                App.BringToFront();
                break;
            case SignInState.RestartRequired:
                // The session was staged for the saved account; the core picks it up when it starts.
                ShowStep(3);
                ShowStatus("Finishing sign-in…");
                App.BringToFront();
                _restartCore();
                break;
            case SignInState.Expired:
                ShowStatus("Sign-in timed out. Choose Try Again to start over.", error: true);
                Action.Content = "Try Again";
                break;
            default:
                ShowStatus("Sign-in couldn't finish: " + (result.Error ?? "unknown error"), error: true);
                Action.Content = "Try Again";
                break;
        }
    }

    private void HowItWorks_Click(object sender, RoutedEventArgs e) =>
        Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.ShowAttachedFlyout((FrameworkElement)sender);

    private void ShowStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.Foreground = (Brush)Application.Current.Resources[error ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush"];
        Status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Earlier steps are done, this one is current, later ones are upcoming.</summary>
    private void ShowStep(int step)
    {
        var steps = new[] { (Step1Badge, Step1Number), (Step2Badge, Step2Number), (Step3Badge, Step3Number) };
        for (var i = 0; i < steps.Length; i++)
        {
            var (badge, number) = steps[i];
            var n = i + 1;
            var resources = Application.Current.Resources;
            if (n < step)
            {
                badge.Background = (Brush)resources["SystemFillColorSuccessBrush"];
                badge.BorderThickness = new Thickness(0);
                number.Text = "\u2713";
                number.Foreground = (Brush)resources["TextOnAccentFillColorPrimaryBrush"];
            }
            else if (n == step)
            {
                badge.Background = (Brush)resources["AccentFillColorDefaultBrush"];
                badge.BorderThickness = new Thickness(0);
                number.Text = n.ToString();
                number.Foreground = (Brush)resources["TextOnAccentFillColorPrimaryBrush"];
            }
            else
            {
                badge.Background = null;
                badge.BorderBrush = (Brush)resources["TextFillColorTertiaryBrush"];
                badge.BorderThickness = new Thickness(1.5);
                number.Text = n.ToString();
                number.Foreground = (Brush)resources["TextFillColorTertiaryBrush"];
            }
        }
    }
}
