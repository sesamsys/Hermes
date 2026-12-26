using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - Group members (MembersViewController on macOS)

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
        var members = Store.Members();
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Width = 320, Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = chat.Name,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = members.Count == 1 ? "1 person" : $"{members.Count} people",
            Style = AppResources.Caption,
            Foreground = AppResources.SecondaryText,
        });
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 420 };
        foreach (var person in members)
        {
            var you = Store.IsYou(person);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(0, 4, 0, 4), Tag = person };
            row.Children.Add(new PersonPicture
            {
                Width = 32,
                Height = 32,
                DisplayName = person.Name,
                ProfilePicture = Uri.TryCreate(person.AvatarUrl, UriKind.Absolute, out var picture)
                    ? new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(picture) { DecodePixelWidth = 64 }
                    : null,
            });
            row.Children.Add(new TextBlock
            {
                Text = you ? $"{person.Name} (you)" : person.Name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!you)
            {
                var menu = new MenuFlyout();
                var message = new MenuFlyoutItem { Text = "Message", Icon = new FontIcon { Glyph = Glyphs.Message } };
                message.Click += (_, _) =>
                {
                    flyout.Hide();
                    MessagePerson(person).Forget();
                };
                var profile = new MenuFlyoutItem { Text = "View Profile", Icon = new FontIcon { Glyph = Glyphs.Contact } };
                profile.Click += (_, _) => MediaService.OpenLink("https://www.facebook.com/" + Uri.EscapeDataString(person.Id)).Forget();
                menu.Items.Add(message);
                menu.Items.Add(profile);
                row.ContextFlyout = menu;
                ToolTipService.SetToolTip(row, "Message " + person.Name);
            }
            list.Items.Add(row);
        }
        list.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is FrameworkElement { Tag: Participant person } && !Store.IsYou(person))
            {
                flyout.Hide();
                MessagePerson(person).Forget();
            }
        };
        panel.Children.Add(list);
        var add = new Button { Content = "Add Members…", HorizontalAlignment = HorizontalAlignment.Stretch };
        add.Click += (_, _) =>
        {
            flyout.Hide();
            DispatcherQueue.TryEnqueue(() => AddMembers().Forget());
        };
        panel.Children.Add(add);
        flyout.Content = panel;
        flyout.ShowAt(MembersButton);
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
