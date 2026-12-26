using Hermes.Core;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hermes.ViewModels;

/// <summary>A row in a group's members list.</summary>
public sealed class MemberItem(Participant person, bool isYou)
{
    public Participant Person { get; } = person;
    public bool IsYou { get; } = isYou;
    public string DisplayName => Person.Name;
    public string Label => IsYou ? $"{Person.Name} (you)" : Person.Name;

    /// <summary>What hovering says; you can't message yourself.</summary>
    public string? Tooltip => IsYou ? null : "Message " + Person.Name;

    public ImageSource? Avatar { get; } =
        Uri.TryCreate(person.AvatarUrl, UriKind.Absolute, out var uri) ? new BitmapImage(uri) { DecodePixelWidth = 64 } : null;
}
