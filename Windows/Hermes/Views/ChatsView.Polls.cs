using Hermes.Core;
using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Hermes.Views;

/// <summary>
/// Group chat polls (PollViews on macOS). The Mac makes a poll in the message field; here it's
/// a dialog with the question and the choices ("Choice 3" waits under the last one), which
/// also adds choices to a sent poll. Voting is a click on an option (PollItem).
/// </summary>
public sealed partial class ChatsView
{
    private bool _pollDialogOpen;

    private async void PollOption_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PollOptionItem option)
        {
            if (option.Owner.CanVote)
            {
                Animations.Pop((UIElement)sender);
            }
            await Store.VotePoll(option.Owner, option);
        }
    }

    /// <summary>A choice someone added fades in, the first time it shows.</summary>
    private void PollOption_Loaded(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PollOptionItem { IsNew: true } option)
        {
            option.IsNew = false;
            Animations.FadeIn((UIElement)sender);
        }
    }

    private async void PollAddChoice_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MessageItem { Poll: { } poll } &&
            await AskPollChoices(poll) is { } result)
        {
            await Store.AddPollChoices(poll, result.Choices);
        }
    }

    private async Task CreatePoll()
    {
        if (await AskPollChoices(null) is { } result)
        {
            await Store.CreatePoll(result.Question, result.Choices);
        }
    }

    /// <summary>
    /// Asks for a new poll's question and choices, or (with <paramref name="poll"/>) for choices
    /// to add to it. A new poll needs two different choices, a sent one one more; none may be
    /// the same as another (ignoring case). Null when canceled.
    /// </summary>
    private async Task<(string Question, List<string> Choices)?> AskPollChoices(PollItem? poll)
    {
        if (_pollDialogOpen)
        {
            return null;
        }
        _pollDialogOpen = true;
        var existing = poll?.Options.Select(o => o.Text).ToList() ?? [];
        var minChoices = poll is null ? PollLimits.MinOptions : 1;
        var question = new TextBox
        {
            PlaceholderText = "Question",
            MaxLength = PollLimits.QuestionLength,
            Visibility = poll is null ? Visibility.Visible : Visibility.Collapsed,
        };
        var choicesPanel = new StackPanel { Spacing = 6 };
        var fields = new List<TextBox>();
        var note = new TextBlock
        {
            Style = AppResources.Caption,
            Foreground = AppResources.SecondaryText,
            TextWrapping = TextWrapping.Wrap,
        };
        var content = new StackPanel { Spacing = 10, Width = 380 };
        if (poll is not null)
        {
            content.Children.Add(new TextBlock { Text = poll.Question, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            foreach (var text in existing)
            {
                choicesPanel.Children.Add(new TextBlock
                {
                    Text = text,
                    Margin = new Thickness(12, 0, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = AppResources.SecondaryText,
                });
            }
        }
        content.Children.Add(question);
        content.Children.Add(choicesPanel);
        content.Children.Add(note);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = poll is null ? "Create Poll" : "Add Choices",
            PrimaryButtonText = poll is null ? "Create" : "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            Content = new ScrollViewer { Content = content, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };

        List<string> Choices() => fields.Select(f => f.Text.Trim()).Where(t => t.Length > 0).ToList();
        void Validate()
        {
            var choices = Choices();
            var all = existing.Concat(choices).ToList();
            var duplicate = all.Select(PollLimits.Key).Distinct().Count() != all.Count;
            note.Text = duplicate ? "Each choice has to be different." : "";
            dialog.IsPrimaryButtonEnabled = !duplicate && choices.Count >= minChoices &&
                                            (poll is not null || question.Text.Trim().Length > 0);
        }
        void Renumber()
        {
            for (var i = 0; i < fields.Count; i++)
            {
                fields[i].PlaceholderText = $"Choice {existing.Count + i + 1}";
            }
        }
        TextBox AddField()
        {
            var field = new TextBox { MaxLength = PollLimits.OptionLength };
            field.TextChanged += (_, _) =>
            {
                // Typing in the last choice puts an empty one under it.
                if (field == fields[^1] && field.Text.Length > 0 && fields.Count < PollLimits.Options)
                {
                    AddField();
                    Renumber();
                }
                Validate();
            };
            // Leaving a choice: an emptied one goes (an empty one stays last).
            field.LostFocus += (_, _) =>
            {
                if (field != fields[^1] && fields.Count > minChoices && field.Text.Trim().Length == 0)
                {
                    fields.Remove(field);
                    choicesPanel.Children.Remove(field);
                    Renumber();
                    Validate();
                }
            };
            // Enter goes on to the next choice; in the last (empty) one it's the dialog's button.
            field.KeyDown += (_, args) =>
            {
                var index = fields.IndexOf(field);
                if (args.Key == VirtualKey.Enter && field.Text.Trim().Length > 0 && index + 1 < fields.Count)
                {
                    args.Handled = true;
                    fields[index + 1].Focus(FocusState.Keyboard);
                }
            };
            fields.Add(field);
            choicesPanel.Children.Add(field);
            return field;
        }

        question.TextChanged += (_, _) => Validate();
        question.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter && fields.FirstOrDefault(f => f.Text.Length == 0) is { } empty)
            {
                args.Handled = true;
                empty.Focus(FocusState.Keyboard);
            }
        };
        for (var i = 0; i < minChoices; i++)
        {
            AddField();
        }
        Renumber();
        dialog.Opened += (_, _) => (poll is null ? question : fields[0]).Focus(FocusState.Programmatic);
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return null;
            }
        }
        finally
        {
            _pollDialogOpen = false;
        }
        return (question.Text.Trim(), Choices());
    }
}
