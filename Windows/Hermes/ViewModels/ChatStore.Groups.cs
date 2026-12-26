using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - @mentions

    /// <summary>
    /// Who can be tagged in the open chat (updateMentionCandidates on macOS): only in groups;
    /// @everyone where the chat takes it; people (not you) in unencrypted groups, by name.
    /// </summary>
    public List<MentionCandidate> MentionCandidates()
    {
        if (_open is not { Conversation.IsGroup: true } chat || OpenChatIsRequest)
        {
            return [];
        }
        var people = chat.Conversation.IsEncrypted ? [] : chat.Conversation.Participants
            .Where(p => p.Id != Account?.Id && p.Name.Length > 0)
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new MentionCandidate(p.Id, p.Name, p.AvatarUrl))
            .ToList();
        return chat.Conversation.SupportsEveryoneMention ? [MentionCandidate.Everyone(), .. people] : people;
    }

    // MARK: - Group members (MembersViewController on macOS)

    /// <summary>The open chat is a group (not a request): the members button by its name shows.</summary>
    public bool OpenChatIsGroup => _open?.Conversation.IsGroup == true && !OpenChatIsRequest;

    /// <summary>The open group's members: everyone else by name, then you.</summary>
    public List<Participant> Members() =>
        (_open?.Conversation.Participants ?? [])
            .OrderBy(p => p.Id == Account?.Id)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public bool IsYou(Participant person) => person.Id == Account?.Id;

    /// <summary>Adds people to the open group; its new members arrive with the chat's next update.</summary>
    public Task<bool> AddMembers(IReadOnlyList<string> userIds)
    {
        if (_open is not { } chat || !OpenChatIsGroup || userIds.Count == 0)
        {
            return Task.FromResult(false);
        }
        return ChatAction(CoreMethod.ThreadsAddParticipants, new { threadID = chat.Id, userIDs = userIds },
            $"adding {userIds.Count} members to {chat.Id}");
    }

    // MARK: - Polls (PollViews on macOS)

    /// <summary>Chats this session has asked for their active polls (threads.fetchExtras).</summary>
    private readonly HashSet<string> _fetchedExtras = [];

    /// <summary>Polls can be made in group chats that aren't encrypted, like on Messenger's web app.</summary>
    public bool CanCreatePoll => _open?.Conversation is { IsGroup: true, IsEncrypted: false } && !OpenChatIsRequest;

    /// <summary>You, as the chat's members have you (with your picture), to show among a poll option's voters.</summary>
    private Participant? Me => Account is not { } account ? null :
        _open?.Conversation.Participants.FirstOrDefault(p => p.Id == account.Id) ??
        new Participant { Id = account.Id, Name = account.Name, AvatarUrl = account.AvatarUrl };

    /// <summary>Starts a poll in the open chat; it arrives as a message ("… created a poll").</summary>
    public async Task<bool> CreatePoll(string question, IReadOnlyList<string> options)
    {
        if (_open is not { } chat || !CanCreatePoll)
        {
            return false;
        }
        try
        {
            await _core.Call(CoreMethod.PollsCreate, new { threadID = chat.Id, text = question, options });
            _core.Log($"Windows: created a poll with {options.Count} options in {chat.Id}");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: creating a poll in {chat.Id} failed: {e.Message}");
            Error = "The poll couldn't be created: " + e.Message;
            return false;
        }
    }

    /// <summary>Your click on an option: it shows at once, then every option you vote for is sent (the last click wins).</summary>
    public async Task VotePoll(PollItem poll, PollOptionItem option)
    {
        if (_open is not { } chat || poll.Toggle(option, Me) is not { } selected)
        {
            return;
        }
        try
        {
            await _core.Call(CoreMethod.PollsVote, new { threadID = chat.Id, pollID = poll.Id, selected, added = Array.Empty<NewPollOption>() });
            _core.Log($"Windows: voted in poll {poll.Id} for {selected.Count} options");
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: voting in poll {poll.Id} failed: {e.Message}");
            Error = "Your vote couldn't be sent: " + e.Message;
        }
        finally
        {
            poll.VoteFinished();
        }
    }

    /// <summary>Adds choices to a poll (your votes stay as they are).</summary>
    public async Task<bool> AddPollChoices(PollItem poll, IReadOnlyList<string> choices)
    {
        if (_open is not { } chat || choices.Count == 0)
        {
            return false;
        }
        try
        {
            var added = choices.Select(c => new NewPollOption { Text = c, Voted = false }).ToList();
            await _core.Call(CoreMethod.PollsVote, new { threadID = chat.Id, pollID = poll.Id, selected = poll.Selected, added });
            _core.Log($"Windows: added {choices.Count} choices to poll {poll.Id}");
            return true;
        }
        catch (CoreException e)
        {
            _core.Log($"Windows: adding choices to poll {poll.Id} failed: {e.Message}");
            Error = "The choices couldn't be added: " + e.Message;
            return false;
        }
    }
}
