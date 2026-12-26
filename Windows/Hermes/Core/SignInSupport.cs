using Microsoft.Win32;

namespace Hermes.Core;

/// <summary>What browser sign-in needs on this PC (the checks LoginWindowController makes on macOS).</summary>
public static class SignInSupport
{
    private const string HostName = "hermes.signin"; // browsersignin.HostName

    /// <summary>How to add the extension when it isn't in the default browser's store (loading it unpacked).</summary>
    public static readonly Uri SetupHelp = new("https://github.com/sesamsys/Hermes/blob/windows-port/docs/Windows.md#setting-it-up");

    public enum Browser { Unknown, Edge, Chrome, Other }

    /// <summary>Whether the sign-in host is registered for Edge or Chrome (the installer, or Windows/install-signin.ps1).</summary>
    public static bool HostInstalled()
    {
        foreach (var key in new[] { @"Software\Microsoft\Edge\NativeMessagingHosts\", @"Software\Google\Chrome\NativeMessagingHosts\" })
        {
            using var host = Registry.CurrentUser.OpenSubKey(key + HostName);
            if (host?.GetValue(null) is string manifest && File.Exists(manifest))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The default browser for https links (Unknown when Windows doesn't say).</summary>
    public static Browser DefaultBrowser()
    {
        using var choice = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
        var progId = choice?.GetValue("ProgId") as string ?? "";
        if (progId.Length == 0)
        {
            return Browser.Unknown;
        }
        if (progId.StartsWith("MSEdgeHTM", StringComparison.OrdinalIgnoreCase))
        {
            return Browser.Edge;
        }
        return progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase) ? Browser.Chrome : Browser.Other;
    }

    /// <summary>Whether the default browser can run the Hermes Sign In extension (Edge or Chrome).</summary>
    // Unknown means Windows didn't say; don't stop the user then.
    public static bool DefaultBrowserSupported() => DefaultBrowser() != Browser.Other;

    /// <summary>
    /// The extension's page in the default browser's store, with the button's label, or null when
    /// it isn't published there (then it's loaded unpacked, see <see cref="SetupHelp"/>). Each
    /// store installs only into its own browser, and the sign-in tab opens in the default one.
    /// </summary>
    public static (string Label, Uri Page)? ExtensionStorePage() => DefaultBrowser() switch
    {
        Browser.Edge or Browser.Unknown when SignInHost.EdgeStoreExtensionId.Length > 0 =>
            ("Add to Edge", new Uri($"https://microsoftedge.microsoft.com/addons/detail/{SignInHost.EdgeStoreExtensionId}")),
        Browser.Chrome when SignInHost.ChromeStoreExtensionId.Length > 0 =>
            ("Add to Chrome", new Uri($"https://chromewebstore.google.com/detail/{SignInHost.ChromeStoreExtensionId}")),
        _ => null,
    };
}
