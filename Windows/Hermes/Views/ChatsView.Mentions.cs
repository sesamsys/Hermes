using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Hermes.Views;

/// <summary>
/// @mentions in the message field (ComposeView's mentions on macOS). The field is plain text,
/// so the tags' places are kept here: after each change the old and new text are compared,
/// tags after the change move with it, and a tag the change touches becomes plain text (as on
/// Messenger). Offsets are UTF-16, like .NET strings and the core's.
/// </summary>
public sealed partial class ChatsView
{
    private sealed class ComposeTag
    {
        public int Offset;
        public int Length;
        public string? UserId; // null: @everyone
    }

    private readonly List<ComposeTag> _tags = [];
    private string _taggedText = ""; // the text the tags' offsets refer to
    private int _mentionAt = -1;     // where the "@" being completed is

    /// <summary>Moves or drops the tags for the field's latest change (call first on every change).</summary>
    private void TrackTags()
    {
        var old = _taggedText;
        var now = Compose.Text;
        if (old == now)
        {
            return;
        }
        var prefix = 0;
        var shortest = Math.Min(old.Length, now.Length);
        while (prefix < shortest && old[prefix] == now[prefix])
        {
            prefix++;
        }
        var suffix = 0;
        while (suffix < old.Length - prefix && suffix < now.Length - prefix &&
               old[old.Length - 1 - suffix] == now[now.Length - 1 - suffix])
        {
            suffix++;
        }
        var changedEnd = old.Length - suffix; // old [prefix, changedEnd) became something else
        var delta = now.Length - old.Length;
        for (var i = _tags.Count - 1; i >= 0; i--)
        {
            var tag = _tags[i];
            if (tag.Offset + tag.Length <= prefix)
            {
                continue; // Before the change (typing right after a tag leaves it).
            }
            if (tag.Offset >= changedEnd)
            {
                tag.Offset += delta; // After it (also typing right before a tag).
                continue;
            }
            _tags.RemoveAt(i); // Edited inside: plain text now.
        }
        _taggedText = now;
    }

    /// <summary>Opens, narrows or closes the list for the "@…" right before the insertion point.</summary>
    private void UpdateMentions()
    {
        var candidates = Store.Editing is null ? Store.MentionCandidates() : [];
        if (candidates.Count == 0 || MentionQuery() is not { } query)
        {
            HideMentions();
            return;
        }
        var matches = candidates.Where(c => c.Matches(query.Text)).ToList();
        if (matches.Count == 0)
        {
            HideMentions();
            return;
        }
        _mentionAt = query.At;
        MentionList.ItemsSource = matches;
        // "@everyone" typed out picks everyone; otherwise the first person.
        MentionList.SelectedItem = string.Equals(query.Text, "everyone", StringComparison.OrdinalIgnoreCase)
            ? matches.FirstOrDefault(m => m.IsEveryone) ?? matches[0]
            : matches.FirstOrDefault(m => !m.IsEveryone) ?? matches[0];
        MentionPanel.Visibility = Visibility.Visible;
    }

    private void HideMentions()
    {
        _mentionAt = -1;
        if (MentionPanel.Visibility == Visibility.Visible)
        {
            MentionPanel.Visibility = Visibility.Collapsed;
            MentionList.ItemsSource = null;
        }
    }

    /// <summary>
    /// The "@…" typed right before the insertion point: at the start or after a space, on one
    /// line, at most 40 characters back, and not a tag already (mentionQuery on macOS).
    /// </summary>
    private (int At, string Text)? MentionQuery()
    {
        if (Compose.SelectionLength > 0)
        {
            return null;
        }
        var text = Compose.Text;
        var caret = Math.Min(Compose.SelectionStart, text.Length);
        for (var at = caret - 1; at >= 0 && caret - at <= 40; at--)
        {
            var c = text[at];
            if (c is '\r' or '\n')
            {
                return null;
            }
            if (c != '@' || (at > 0 && !char.IsWhiteSpace(text[at - 1])))
            {
                continue;
            }
            if (_tags.Any(t => at >= t.Offset && at < t.Offset + t.Length))
            {
                return null;
            }
            var typed = text[(at + 1)..caret];
            // A space right after the @, or two in a row: not a name being typed.
            return typed.StartsWith(' ') || typed.Contains("  ", StringComparison.Ordinal) ? null : (at, typed);
        }
        return null;
    }

    /// <summary>Replaces the "@name" being typed with the tag and a space.</summary>
    private void InsertMention(MentionCandidate candidate)
    {
        var text = Compose.Text;
        var caret = Math.Min(Compose.SelectionStart, text.Length);
        var at = _mentionAt;
        if (at < 0 || at > caret)
        {
            return;
        }
        var tag = "@" + candidate.Name;
        var inserted = tag + " ";
        var delta = inserted.Length - (caret - at);
        foreach (var existing in _tags.Where(t => t.Offset >= caret))
        {
            existing.Offset += delta;
        }
        _tags.Add(new ComposeTag { Offset = at, Length = tag.Length, UserId = candidate.UserId });
        var now = text[..at] + inserted + text[caret..];
        _taggedText = now; // The field's change is this one: nothing for TrackTags to do.
        Compose.Text = now;
        Compose.SelectionStart = at + inserted.Length;
        HideMentions();
        Compose.Focus(FocusState.Programmatic);
    }

    private void Mention_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MentionCandidate candidate)
        {
            InsertMention(candidate);
        }
    }

    /// <summary>↑/↓ move through the list, Enter or Tab picks, Escape closes it. Returns whether the key was used.</summary>
    private bool MentionKey(KeyRoutedEventArgs e)
    {
        if (MentionPanel.Visibility != Visibility.Visible || MentionList.ItemsSource is not List<MentionCandidate> matches || matches.Count == 0)
        {
            return false;
        }
        var index = Math.Max(0, MentionList.SelectedIndex);
        switch (e.Key)
        {
            case VirtualKey.Down:
                MentionList.SelectedIndex = (index + 1) % matches.Count;
                MentionList.ScrollIntoView(MentionList.SelectedItem);
                return true;
            case VirtualKey.Up:
                MentionList.SelectedIndex = (index - 1 + matches.Count) % matches.Count;
                MentionList.ScrollIntoView(MentionList.SelectedItem);
                return true;
            case VirtualKey.Enter:
            case VirtualKey.Tab:
                InsertMention(matches[index]);
                return true;
            case VirtualKey.Escape:
                HideMentions();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The field's tags for the text as sent (trimmed): offsets moved by what was trimmed in front.</summary>
    private List<Mention> TagsFor(string sent)
    {
        var lead = Compose.Text.Length - Compose.Text.TrimStart().Length;
        var everyoneAllowed = Store.MentionCandidates().Any(c => c.IsEveryone);
        return _tags
            .Where(t => t.UserId is not null || everyoneAllowed)
            .Select(t => new Mention { Offset = t.Offset - lead, Length = t.Length, UserId = t.UserId })
            .Where(m => m.Offset >= 0 && m.Offset + m.Length <= sent.Length)
            .OrderBy(m => m.Offset)
            .ToList();
    }
}
