using System.Collections.ObjectModel;
using Hermes.Core;

namespace Hermes.ViewModels;

public sealed partial class ChatStore
{
    // MARK: - Find in Chat

    /// <summary>How many pages of older history a search may fetch from Messenger (as on macOS).</summary>
    private const int SearchPageLimit = 50;

    private int _search;          // which search is current
    private bool _isSearching;
    private string _searchStatus = "";

    /// <summary>The open chat's messages matching the search, oldest first.</summary>
    public ObservableCollection<MessageItem> SearchResults { get; } = [];

    /// <summary>Results are shown in place of the chat.</summary>
    public bool IsSearching { get => _isSearching; private set => Set(ref _isSearching, value); }

    /// <summary>"3 found · searching older…".</summary>
    public string SearchStatus { get => _searchStatus; private set => Set(ref _searchStatus, value); }

    /// <summary>
    /// Searches the stored messages (ignoring case and accents), then fetches older history page
    /// by page where Messenger has it and searches again after each, until the start, the page
    /// limit, or a new search (searchChanged on macOS).
    /// </summary>
    public async Task Search(string text)
    {
        var search = ++_search;
        text = text.Trim();
        if (_open is not { } item || text.Length == 0)
        {
            ClearSearch();
            return;
        }
        await Task.Delay(250); // Typing on.
        if (search != _search || _open != item)
        {
            return;
        }
        IsSearching = true;
        SearchStatus = "Searching…";
        var pages = 0;
        var canFetch = true;
        try
        {
            while (true)
            {
                var page = await _core.Call<MessagesPage>(CoreMethod.MessagesSearch, new { threadID = item.Id, text, limit = 500 });
                if (search != _search || _open != item || page is null)
                {
                    return;
                }
                ShowResults(page.Messages);
                var fetching = canFetch && page.HasMore && pages < SearchPageLimit;
                var found = SearchResults.Count switch { 0 => "No matches", 1 => "1 found", var n => $"{n} found" };
                SearchStatus = fetching ? found + " · searching older…" : found;
                if (!fetching)
                {
                    _core.Log($"Windows: searched {item.Id}: {SearchResults.Count} found, {pages} older pages fetched");
                    return;
                }
                var older = await _core.Call<FetchOlderResult>(CoreMethod.MessagesFetchOlder, new { threadID = item.Id });
                if (search != _search || _open != item)
                {
                    return;
                }
                pages++;
                // No progress: search once more, then stop.
                canFetch = older is { Fetched: > 0 };
            }
        }
        catch (CoreException e)
        {
            if (search == _search)
            {
                _core.Log($"Windows: searching {item.Id} failed: {e.Message}");
                SearchStatus = "Couldn't search: " + e.Message;
            }
        }
    }

    /// <summary>Back to the chat.</summary>
    public void ClearSearch()
    {
        _search++;
        IsSearching = false;
        SearchResults.Clear();
        SearchStatus = "";
    }

    /// <summary>Adds the new matches in time order; ones already shown stay as they are (no flicker).</summary>
    private void ShowResults(List<ChatMessage> messages)
    {
        var found = messages.Select(m => m.Id).ToHashSet();
        for (var i = SearchResults.Count - 1; i >= 0; i--)
        {
            if (!found.Contains(SearchResults[i].Id))
            {
                SearchResults.RemoveAt(i);
            }
        }
        foreach (var message in messages)
        {
            if (SearchResults.Any(r => r.Id == message.Id))
            {
                continue;
            }
            var index = SearchResults.Count;
            while (index > 0 && SearchResults[index - 1].Timestamp > message.Timestamp)
            {
                index--;
            }
            SearchResults.Insert(index, new MessageItem(message, SenderName(message), Media, NameOf));
        }
    }
}
