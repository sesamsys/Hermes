using Microsoft.Win32;

namespace Hermes.Core;

/// <summary>What browser sign-in needs on this PC (the checks LoginWindowController makes on macOS).</summary>
public static class SignInSupport
{
    private const string HostName = "hermes.signin"; // browsersignin.HostName

    /// <summary>Whether Windows/install-signin.ps1 registered the sign-in host for Edge or Chrome.</summary>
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

    /// <summary>Whether the default browser can run the Hermes Sign In extension (Edge or Chrome).</summary>
    public static bool DefaultBrowserSupported()
    {
        using var choice = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
        var progId = choice?.GetValue("ProgId") as string ?? "";
        // Unknown means Windows didn't say; don't stop the user then.
        return progId.Length == 0 ||
               progId.StartsWith("MSEdgeHTM", StringComparison.OrdinalIgnoreCase) ||
               progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase);
    }
}
