using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - Group members (MembersViewController on macOS)

    /// <summary>The members flyout's content (MembersFlyout in ChatsView.xaml).</summary>
    public MembersFlyoutModel Members { get; } = new();

    /// <summary>
    /// The group's members (you last). Clicking someone opens your chat with them; right-click:
    /// Message, View Profile. Add Members… adds people from a search.
    /// </summary>
    private void Members_Click(object sender, RoutedEventArgs e)
    {
        if (Store.OpenChat is not { } chat)
        {
            return;
        }
        Members.Show(chat.Name, Store.Members(), Store.IsYou);
        FlyoutBase.ShowAttachedFlyout(MembersButton);
    }

    private void Member_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MemberItem { IsYou: false } member)
        {
            FlyoutBase.GetAttachedFlyout(MembersButton)?.Hide();
            MessagePerson(member.Person).Forget();
        }
    }

    /// <summary>You have no menu on your own row.</summary>
    private void Member_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is MemberItem { IsYou: true })
        {
            args.Handled = true;
        }
    }

    private void MemberMessage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is MemberItem member)
        {
            FlyoutBase.GetAttachedFlyout(MembersButton)?.Hide();
            MessagePerson(member.Person).Forget();
        }
    }

    private void MemberProfile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is MemberItem member)
        {
            MediaService.OpenLink("https://www.facebook.com/" + Uri.EscapeDataString(member.Person.Id)).Forget();
        }
    }

    private void AddMembers_Click(object sender, RoutedEventArgs e)
    {
        FlyoutBase.GetAttachedFlyout(MembersButton)?.Hide();
        DispatcherQueue.TryEnqueue(() => AddMembers().Forget());
    }
    /// <summary>Your 1:1 chat with them (created if there's none yet).</summary>
    private async Task MessagePerson(Participant person)
    {
        if (await Store.OpenDirectChat(person.Id) is { } chat)
        {
            Show(chat);
        }
    }

    /// <summary>Finds people (as New Chat does) and adds the chosen ones to the open group.</summary>
    private async Task AddMembers()
    {
        if (Store.OpenChat is not { } group)
        {
            return;
        }
        var already = Store.Members().Select(m => m.Id).ToHashSet();
        var chosen = await PickPeople("Add Members", $"Find people to add to {group.Name}.", "Add", already);
        if (chosen is { Count: > 0 })
        {
            await Store.AddMembers(chosen.Select(p => p.Id).ToList());
        }
    }

    private bool _peoplePickerOpen;

    /// <summary>
    /// Asks for people on Messenger (see <see cref="PeoplePickerDialog"/>). Returns null when
    /// canceled, or when a picker is open already.
    /// </summary>
    private async Task<List<PersonItem>?> PickPeople(string title, string note, string action, IReadOnlySet<string> excluded)
    {
        if (_peoplePickerOpen)
        {
            return null;
        }
        _peoplePickerOpen = true;
        try
        {
            var dialog = new PeoplePickerDialog(Store, XamlRoot, (DataTemplate)Resources["PersonTemplate"], title, note, action, excluded);
            return await dialog.ShowAsync();
        }
        finally
        {
            _peoplePickerOpen = false;
        }
    }
}
