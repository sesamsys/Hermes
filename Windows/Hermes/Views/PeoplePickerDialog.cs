using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Hermes.Views;

/// <summary>
/// Asks for people on Messenger (NewChatViewController on macOS, which serves New Chat and Add
/// Members too). Each person picked from the suggestions (a click, or Enter) becomes a row
/// with a remove button; Enter on a typed name takes the first match. With people chosen and
/// the box empty, Enter confirms.
/// </summary>
public sealed class PeoplePickerDialog
{
    private readonly ChatStore _store;
    private readonly IReadOnlySet<string> _excluded;
    private readonly List<PersonItem> _chosen = [];
    private readonly AutoSuggestBox _box;
    private readonly StackPanel _chips = new() { Spacing = 4 };
    private readonly TextBlock _status;
    private readonly ContentDialog _dialog;
    private int _searches; // the latest search; an older one that finishes later is dropped
    private bool _confirmed;

    /// <param name="personTemplate">How a suggestion looks.</param>
    /// <param name="excluded">IDs of people who can't be picked (already in the group).</param>
    public PeoplePickerDialog(ChatStore store, XamlRoot xamlRoot, DataTemplate personTemplate,
        string title, string note, string action, IReadOnlySet<string> excluded)
    {
        _store = store;
        _excluded = excluded;
        _box = new AutoSuggestBox
        {
            PlaceholderText = "To: name",
            QueryIcon = new SymbolIcon(Symbol.Find),
            UpdateTextOnSelect = false,
            ItemTemplate = personTemplate,
        };
        _status = new TextBlock { Style = AppResources.Caption, Foreground = AppResources.SecondaryText };
        _dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = title,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Content = new StackPanel
            {
                Spacing = 8,
                Width = 380,
                Children =
                {
                    new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap },
                    _box,
                    _chips,
                    _status,
                },
            },
        };
        _box.TextChanged += BoxTextChanged;
        _box.QuerySubmitted += BoxQuerySubmitted;
        _dialog.Opened += (_, _) => _box.Focus(FocusState.Programmatic);
    }

    /// <summary>Shows the dialog; the people chosen, or null when canceled.</summary>
    public async Task<List<PersonItem>?> ShowAsync()
    {
        if (await _dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _confirmed = true;
        }
        return _confirmed && _chosen.Count > 0 ? _chosen : null;
    }

    private List<PersonItem> Available(IEnumerable<Participant> found) =>
        found.Where(p => !_excluded.Contains(p.Id) && _chosen.All(c => c.Id != p.Id))
            .Select(p => new PersonItem(p)).ToList();

    private void ShowChosen()
    {
        _chips.Children.Clear();
        foreach (var person in _chosen)
        {
            var chip = new Grid { ColumnSpacing = 8 };
            chip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chip.Children.Add(new TextBlock { Text = person.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var remove = new Button
            {
                Content = new FontIcon { Glyph = Glyphs.Cancel, FontSize = 10 },
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6, 2, 6, 2),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remove " + person.Name);
            remove.Click += (_, _) =>
            {
                _chosen.Remove(person);
                ShowChosen();
                _box.Focus(FocusState.Programmatic);
            };
            Grid.SetColumn(remove, 1);
            chip.Children.Add(remove);
            _chips.Children.Add(chip);
        }
        _dialog.IsPrimaryButtonEnabled = _chosen.Count > 0;
    }

    private void Choose(PersonItem person)
    {
        if (_chosen.All(c => c.Id != person.Id))
        {
            _chosen.Add(person);
            ShowChosen();
        }
        _box.Text = "";
        _box.ItemsSource = null;
        _status.Text = "";
        _searches++;
    }

    private async void BoxTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }
        var search = ++_searches;
        var query = sender.Text.Trim();
        if (query.Length == 0)
        {
            sender.ItemsSource = null;
            _status.Text = "";
            return;
        }
        // Stored contacts at once; Messenger's search once typing pauses.
        var local = await _store.FindPeople(query, includeMessenger: false);
        if (search != _searches)
        {
            return;
        }
        sender.ItemsSource = Available(local);
        _status.Text = "Searching Messenger…";
        await Task.Delay(350);
        if (search != _searches)
        {
            return;
        }
        var all = Available(await _store.FindPeople(query, includeMessenger: true));
        if (search != _searches)
        {
            return;
        }
        sender.ItemsSource = all;
        _status.Text = all.Count == 0 ? "No one found." : "";
    }

    private void BoxQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is PersonItem person)
        {
            Choose(person);
        }
        else if (sender.Text.Trim().Length > 0)
        {
            if ((sender.ItemsSource as List<PersonItem>)?.FirstOrDefault() is { } first)
            {
                Choose(first);
            }
        }
        else if (_chosen.Count > 0)
        {
            _confirmed = true;
            _dialog.Hide();
        }
    }
}
