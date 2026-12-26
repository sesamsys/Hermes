namespace Hermes.Core;

/// <summary>The data folder hermesd uses by default (AppData.folder on macOS).</summary>
public static class AppData
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hermes");

    /// <summary>
    /// What the app itself keeps of the account, removed when you log out (logOutNow on macOS;
    /// the core removes the account, its chats and media). The app's own settings, like the
    /// window's place and the update check, stay.
    /// </summary>
    public static void ForgetAccount()
    {
        OutgoingMedia.Clear();
        LinkPreviews.Clear();
        Views.ThemeBackgrounds.Clear();
        NotificationPictures.Clear();
    }

    /// <summary>Deletes a cache folder; what's in use (a file being sent, say) stays until next time.</summary>
    internal static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Partly deleted: the rest goes at the next logout.
        }
    }
}
