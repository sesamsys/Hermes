using System.Collections.ObjectModel;
using Hermes.Core;
using Microsoft.UI.Xaml;

namespace Hermes.ViewModels;

/// <summary>Messenger web app's limits on polls (PollLimits on macOS).</summary>
public static class PollLimits
{
    public const int QuestionLength = 200;
    public const int OptionLength = 140;
    /// <summary>Choices typed at once (when creating a poll, or adding to one).</summary>
    public const int Options = 10;
    public const int MinOptions = 2;

    /// <summary>Options are the same when they only differ in case or surrounding spaces.</summary>
    public static string Key(string text) => text.Trim().ToUpperInvariant();
}

/// <summary>
/// A group chat's poll, under its system message ("… created a poll"), on its creator's side
/// (PollBubblesView on macOS): an option per row, the wider the more votes it has (the leader
/// widest), filled where you voted, its voters' pictures on it. Clicking an option votes for it
/// or takes the vote back; you can vote for several. Your clicks show at once; Messenger's copy
/// of the poll replaces what's shown only once your votes are sent.
/// </summary>
public sealed class PollItem : Observable
{
    private PollInfo _latest;
    private int _votesSending;
    private bool _applied;   // shown once: options added after this are new choices
    private string _question = "";
    private string _footer = "";

    public PollItem(PollInfo poll)
    {
        _latest = poll;
        Apply(poll);
    }

    public string Id => _latest.Id;
    public PollInfo Poll { get; private set; } = new();
    public ObservableCollection<PollOptionItem> Options { get; } = [];

    public string Question { get => _question; private set { if (Set(ref _question, value)) Changed(nameof(QuestionVisibility)); } }
    public Visibility QuestionVisibility => Question.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Under the options: how many more there are, or Messenger's button wording while the votes aren't known.</summary>
    public string Footer { get => _footer; private set { if (Set(ref _footer, value)) Changed(nameof(FooterVisibility)); } }
    public Visibility FooterVisibility => Footer.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The votes are known here, so options can be voted for and added.</summary>
    public bool CanVote => Poll.IsComplete && Options.All(o => o.Id.Length > 0);
    public Visibility AddChoiceVisibility => CanVote ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The options you voted for.</summary>
    public List<string> Selected => Options.Where(o => o.Voted).Select(o => o.Id).ToList();

    /// <summary>Messenger's copy of the poll; held back while your votes are on their way.</summary>
    public void Update(PollInfo poll)
    {
        _latest = poll;
        if (_votesSending == 0)
        {
            Apply(poll);
        }
    }

    /// <summary>Your click: the option toggles at once (your other votes stay). Returns every option you now vote for.</summary>
    public List<string>? Toggle(PollOptionItem option, Participant? me)
    {
        if (!CanVote || !Options.Contains(option))
        {
            return null;
        }
        var poll = Copy(Poll);
        var changed = poll.Options!.First(o => o.Id == option.Id);
        changed.Voters ??= [];
        if (changed.Voted)
        {
            changed.Voted = false;
            changed.VoteCount = Math.Max(0, changed.VoteCount - 1);
            changed.Voters.RemoveAll(v => v.Id == me?.Id);
        }
        else
        {
            changed.Voted = true;
            changed.VoteCount++;
            if (me is not null && changed.Voters.All(v => v.Id != me.Id))
            {
                changed.Voters.Insert(0, me);
            }
        }
        _votesSending++;
        Apply(poll);
        return Selected;
    }

    /// <summary>A vote you clicked was sent (or not): once they all are, Messenger's copy shows.</summary>
    public void VoteFinished()
    {
        _votesSending = Math.Max(0, _votesSending - 1);
        if (_votesSending == 0)
        {
            Apply(_latest);
        }
    }

    private void Apply(PollInfo poll)
    {
        Poll = poll;
        var options = poll.Options ?? [];
        var leader = options.Count == 0 ? 0 : options.Max(o => o.VoteCount);
        // Rows are matched by ID, or by text while the card's options have none.
        for (var i = Options.Count - 1; i >= 0; i--)
        {
            if (options.All(o => Key(o) != Options[i].Key))
            {
                Options.RemoveAt(i);
            }
        }
        for (var i = 0; i < options.Count; i++)
        {
            var share = leader > 0 ? (double)options[i].VoteCount / leader : 0;
            var existing = Options.FirstOrDefault(o => o.Key == Key(options[i]));
            if (existing is null)
            {
                Options.Insert(Math.Min(i, Options.Count),
                    new PollOptionItem(this, options[i], share, Key(options[i])) { IsNew = _applied });
            }
            else
            {
                existing.Update(options[i], share);
                var at = Options.IndexOf(existing);
                if (at != i && i < Options.Count)
                {
                    Options.Move(at, i);
                }
            }
        }
        _applied = true;
        Question = poll.Question ?? "";
        Footer = poll.MoreCount > 0
            ? poll.MoreCount == 1 ? "1 more choice" : $"{poll.MoreCount} more choices"
            : !poll.IsComplete && poll.ButtonTitle is { Length: > 0 } button ? button + " on Messenger's website" : "";
        Changed(nameof(CanVote));
        Changed(nameof(AddChoiceVisibility));
    }

    private static string Key(PollOption option) => option.Id.Length > 0 ? option.Id : "text:" + option.Text;

    private static PollInfo Copy(PollInfo poll) => new()
    {
        Id = poll.Id,
        Question = poll.Question,
        MoreCount = poll.MoreCount,
        ButtonTitle = poll.ButtonTitle,
        IsComplete = poll.IsComplete,
        Options = (poll.Options ?? []).Select(o => new PollOption
        {
            Id = o.Id,
            Text = o.Text,
            VoteCount = o.VoteCount,
            Percent = o.Percent,
            Voted = o.Voted,
            Voters = [.. o.Voters ?? []],
        }).ToList(),
    };
}

/// <summary>An option of a poll: filled in the accent if you voted for it, faint with a ring if not.</summary>
public sealed class PollOptionItem : Observable
{
    /// <summary>The narrowest and widest rows; the leader is widest.</summary>
    private const double MinRowWidth = 200;
    private const double MaxRowWidth = 340;

    private string _text = "";
    private bool _voted;
    private double _width = MinRowWidth;
    private string _detail = "";
    private IReadOnlyList<PersonItem> _voters = [];

    public PollOptionItem(PollItem owner, PollOption option, double share, string key)
    {
        Owner = owner;
        Key = key;
        Update(option, share);
    }

    /// <summary>The poll it's in (for the click).</summary>
    public PollItem Owner { get; }
    public string Key { get; }
    public string Id { get; private set; } = "";
    public string Text { get => _text; private set => Set(ref _text, value); }

    public bool Voted
    {
        get => _voted;
        private set
        {
            if (Set(ref _voted, value))
            {
                Changed(nameof(VotedOpacity));
                Changed(nameof(UnvotedOpacity));
                Changed(nameof(VotedVisibility));
                Changed(nameof(UnvotedVisibility));
            }
        }
    }

    /// <summary>The fill over the faint background, shown where you voted.</summary>
    public double VotedOpacity => Voted ? 1 : 0;

    /// <summary>The accent text and the ring, where you haven't (crossfading with the fill).</summary>
    public double UnvotedOpacity => Voted ? 0 : 1;

    /// <summary>A choice added after the poll was shown: it fades in once, when it first shows.</summary>
    public bool IsNew { get; set; }
    public Visibility VotedVisibility => Voted ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UnvotedVisibility => Voted ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Wider by its share of the leader's votes.</summary>
    public double RowWidth { get => _width; private set => Set(ref _width, value); }

    /// <summary>The first three voters' pictures.</summary>
    public IReadOnlyList<PersonItem> Voters { get => _voters; private set => Set(ref _voters, value); }

    /// <summary>"2 votes: Anna, You", for the tooltip and screen readers.</summary>
    public string Detail { get => _detail; private set => Set(ref _detail, value); }

    public void Update(PollOption option, double share)
    {
        Id = option.Id;
        Text = option.Text;
        Voted = option.Voted;
        RowWidth = MinRowWidth + (MaxRowWidth - MinRowWidth) * share;
        var voters = option.Voters ?? [];
        if (!voters.Select(v => v.Id).SequenceEqual(Voters.Select(v => v.Id)))
        {
            Voters = voters.Take(3).Select(v => new PersonItem(v)).ToList();
        }
        var count = option.VoteCount == 1 ? "1 vote" : $"{option.VoteCount} votes";
        var names = voters.Select(v => v.Name).Where(n => n.Length > 0).ToList();
        Detail = names.Count == 0 ? $"{Text}, {count}" : $"{Text}, {count}: {string.Join(", ", names)}";
    }
}
