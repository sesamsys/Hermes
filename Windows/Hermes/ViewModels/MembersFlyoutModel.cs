using System.Collections.ObjectModel;
using Hermes.Core;

namespace Hermes.ViewModels;

/// <summary>What the members flyout shows: the group's name, how many people, and who.</summary>
public sealed class MembersFlyoutModel : Observable
{
    private string _title = "";
    private string _countText = "";

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string CountText { get => _countText; private set => Set(ref _countText, value); }
    public ObservableCollection<MemberItem> Items { get; } = [];

    public static string CountOf(int people) => people == 1 ? "1 person" : $"{people} people";

    public void Show(string title, IReadOnlyList<Participant> members, Func<Participant, bool> isYou)
    {
        Title = title;
        CountText = CountOf(members.Count);
        Items.Clear();
        foreach (var person in members)
        {
            Items.Add(new MemberItem(person, isYou(person)));
        }
    }
}
