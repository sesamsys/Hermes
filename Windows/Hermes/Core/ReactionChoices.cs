using System.Text.Json;

namespace Hermes.Core;

/// <summary>
/// The reactions in a message's menu (ReactionChoices on macOS): Messenger's six, then a row of
/// the ones you used recently outside those, topped up with a few common ones. The recents are
/// kept in %APPDATA%\Hermes\windows-reactions.json (an app setting: logging out keeps them).
/// </summary>
public static class ReactionChoices
{
    /// <summary>Messenger's standard reactions (the heart with U+FE0F, as before; it's easily lost when edited).</summary>
    public static readonly string[] Standard = ["\u2764\uFE0F", "😆", "😮", "😢", "😠", "👍"];

    private static readonly string[] FallbackExtras = ["😂", "😍", "🙏", "🔥", "🎉"];

    private const int RecentCount = 5;

    private static readonly string File = Path.Combine(AppData.Folder, "windows-reactions.json");

    /// <summary>The second row: the recent ones, then extras, five in all.</summary>
    public static IReadOnlyList<string> Recents => RecentsFrom(Load());

    /// <summary>You reacted with it: it goes first in the second row (Messenger's six don't).</summary>
    public static void NoteUsed(string emoji)
    {
        if (Standard.Contains(emoji))
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(AppData.Folder);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(Noted(Load(), emoji)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not remembered this time.
        }
    }

    public static List<string> RecentsFrom(IEnumerable<string> saved)
    {
        var result = saved.Where(e => !Standard.Contains(e)).Distinct().Take(RecentCount).ToList();
        foreach (var extra in FallbackExtras)
        {
            if (result.Count >= RecentCount)
            {
                break;
            }
            if (!result.Contains(extra))
            {
                result.Add(extra);
            }
        }
        return result;
    }

    public static List<string> Noted(IEnumerable<string> saved, string emoji) =>
        [emoji, .. saved.Where(e => e != emoji).Take(RecentCount - 1)];

    private static List<string> Load()
    {
        try
        {
            return System.IO.File.Exists(File)
                ? JsonSerializer.Deserialize<List<string>>(System.IO.File.ReadAllText(File)) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
