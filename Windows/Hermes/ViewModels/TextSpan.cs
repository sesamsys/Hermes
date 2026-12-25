using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>A run of a message's text; tags (@mentions) are bold.</summary>
public sealed record TextSpan(string Text, bool IsTag)
{
    /// <summary>The text cut at its tags (offsets in UTF-16, which .NET strings are). Tags out of range are ignored.</summary>
    public static IReadOnlyList<TextSpan> Split(string text, IReadOnlyList<Mention>? mentions)
    {
        var tags = (mentions ?? [])
            .Where(m => m.Offset >= 0 && m.Length > 0 && m.Offset + m.Length <= text.Length)
            .OrderBy(m => m.Offset)
            .ToList();
        if (tags.Count == 0)
        {
            return [new TextSpan(text, false)];
        }
        var spans = new List<TextSpan>();
        var at = 0;
        foreach (var tag in tags)
        {
            if (tag.Offset < at)
            {
                continue; // Overlapping: keep the first.
            }
            if (tag.Offset > at)
            {
                spans.Add(new TextSpan(text[at..tag.Offset], false));
            }
            spans.Add(new TextSpan(text.Substring(tag.Offset, tag.Length), true));
            at = tag.Offset + tag.Length;
        }
        if (at < text.Length)
        {
            spans.Add(new TextSpan(text[at..], false));
        }
        return spans;
    }
}
