using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>A run of a message's text; tags (@mentions) are bold, links open in the browser.</summary>
public sealed record TextSpan(string Text, bool IsTag, Uri? Link = null)
{
    /// <summary>
    /// The text cut at its tags and links (offsets in UTF-16, which .NET strings are). Tags out
    /// of range are ignored; a link inside a tag is part of the tag.
    /// </summary>
    public static IReadOnlyList<TextSpan> Split(string text, IReadOnlyList<Mention>? mentions)
    {
        var tags = (mentions ?? [])
            .Where(m => m.Offset >= 0 && m.Length > 0 && m.Offset + m.Length <= text.Length)
            .OrderBy(m => m.Offset)
            .ToList();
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
                AddWithLinks(spans, text[at..tag.Offset]);
            }
            spans.Add(new TextSpan(text.Substring(tag.Offset, tag.Length), true));
            at = tag.Offset + tag.Length;
        }
        if (at < text.Length || spans.Count == 0)
        {
            AddWithLinks(spans, text[at..]);
        }
        return spans;
    }

    private static void AddWithLinks(List<TextSpan> spans, string text)
    {
        var at = 0;
        foreach (var (start, length, url) in LinkPreviews.LinksIn(text))
        {
            if (start > at)
            {
                spans.Add(new TextSpan(text[at..start], false));
            }
            spans.Add(new TextSpan(text.Substring(start, length), false, url));
            at = start + length;
        }
        if (at < text.Length || spans.Count == 0)
        {
            spans.Add(new TextSpan(text[at..], false));
        }
    }
}
