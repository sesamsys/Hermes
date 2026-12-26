using System.Text.Json;
using Microsoft.Win32;

namespace Hermes.Core;

/// <summary>
/// Registers the Hermes Sign In extension's native messaging host for Edge and Chrome, for this
/// user, as Windows/install-signin.ps1 does: the installer does it (and again after each
/// update), the uninstaller removes it. The host is copied out of the app's folder, so an
/// update can replace the app while a browser has the host open.
/// </summary>
public static class SignInHost
{
    private const string HostName = "hermes.signin";                     // browsersignin.HostName
    // browsersignin.ExtensionIDs: the unpacked extension and each store's (empty until published).
    public const string UnpackedExtensionId = "ohdljkialpkkopjfgjoimoobhnmofpmp"; // browsersignin.ExtensionID
    public const string EdgeStoreExtensionId = "chgncbfopagfponeiabkdgimgpgmdhno"; // browsersignin.EdgeStoreExtensionID
    public const string ChromeStoreExtensionId = "";                              // browsersignin.ChromeStoreExtensionID

    private static readonly string[] ExtensionIds =
        [.. new[] { UnpackedExtensionId, EdgeStoreExtensionId, ChromeStoreExtensionId }.Where(id => id.Length > 0)];
    private static readonly string InstallDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hermes", "SignIn");
    private static readonly string[] Keys =
    [
        $@"Software\Google\Chrome\NativeMessagingHosts\{HostName}",
        $@"Software\Microsoft\Edge\NativeMessagingHosts\{HostName}",
    ];

    /// <summary>Copies hermes-signin.exe from the app's folder and registers it (nothing if the app has none).</summary>
    public static void Register()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "hermes-signin.exe");
        if (!File.Exists(source))
        {
            return;
        }
        Directory.CreateDirectory(InstallDir);
        var exe = Path.Combine(InstallDir, "hermes-signin.exe");
        try
        {
            File.Copy(source, exe, overwrite: true);
        }
        catch (IOException) when (File.Exists(exe))
        {
            // A browser has the running one open; it's kept until the next update.
        }
        var manifest = Path.Combine(InstallDir, HostName + ".json");
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = HostName,
            ["description"] = "Hermes Sign In",
            ["path"] = exe,
            ["type"] = "stdio",
            ["allowed_origins"] = ExtensionIds.Select(id => $"chrome-extension://{id}/").ToArray(),
        }, new JsonSerializerOptions { WriteIndented = true });
        // UTF-8 without a BOM: the browsers don't accept a BOM in the manifest.
        File.WriteAllText(manifest, json, new System.Text.UTF8Encoding(false));
        foreach (var key in Keys)
        {
            using var entry = Registry.CurrentUser.CreateSubKey(key);
            entry.SetValue("", manifest);
        }
    }

    /// <summary>Removes the registration and the copied host.</summary>
    public static void Unregister()
    {
        foreach (var key in Keys)
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }
        try
        {
            if (Directory.Exists(InstallDir))
            {
                Directory.Delete(InstallDir, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A browser still has it open: the folder stays (it's no longer registered).
        }
    }
}
