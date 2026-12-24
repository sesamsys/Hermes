namespace Hermes.Views;

/// <summary>A file added to the message being written, sent with it.</summary>
public sealed class StagedFile(string path)
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);
}
