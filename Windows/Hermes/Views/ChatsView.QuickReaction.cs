using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Hermes.Views;

public sealed partial class ChatsView
{
    // MARK: - The chat's quick reaction (ComposeView's action button on macOS)

    /// <summary>Messenger's default quick reaction.</summary>
    private const string DefaultQuickReaction = "👍";

    private bool _sendButtonSends = true;

    /// <summary>There's something to send: the message, files, or an edit being saved.</summary>
    private bool HasSomethingToSend => Compose.Text.Trim().Length > 0 || Staged.Count > 0 || Store.Editing is not null;

    private string? QuickEmoji => Store.OpenChat?.Conversation.QuickEmoji is { Length: > 0 } emoji ? emoji : null;

    /// <summary>
    /// The send arrow while there's something to send; otherwise the chat's quick reaction, or a
    /// like in the theme's color (its last color, as on macOS). After typing, a theme or chat change.
    /// </summary>
    private void UpdateSendButton()
    {
        var sends = HasSomethingToSend;
        var emoji = QuickEmoji;
        _sendButtonSends = sends;
        if (sends)
        {
            SendButton.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            SendButton.Content = new FontIcon { Glyph = "\uE724", FontSize = 16 };
            SetSendButtonName("Send (Enter)");
            return;
        }
        SendButton.Style = (Style)Application.Current.Resources["DefaultButtonStyle"];
        SendButton.Content = emoji is not null
            ? new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 16, Margin = new Thickness(0, -2, 0, -2) }
            : new FontIcon { Glyph = "\uE8E1", FontSize = 16, Foreground = new SolidColorBrush(ChatTheme.Outgoing[^1]) };
        SetSendButtonName(emoji is not null ? $"Send {emoji} (Ctrl+L)" : "Send a Like (Ctrl+L)");
    }

    private void SetSendButtonName(string name)
    {
        ToolTipService.SetToolTip(SendButton, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SendButton, name);
    }

    /// <summary>Sends the chat's quick reaction (a like by default), keeping what's typed.</summary>
    private void SendQuickReaction()
    {
        if (Store.OpenChat is null || !Store.ShowCompose)
        {
            return;
        }
        Store.Send(QuickEmoji ?? DefaultQuickReaction).Forget();
    }

    private void SendQuickReaction_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SendQuickReaction();
    }
}
