namespace Hermes.Core;

/// <summary>The data folder hermesd uses by default (AppData.folder on macOS).</summary>
public static class AppData
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hermes");
}
