using Hermes.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hermes.ViewModels;

/// <summary>Someone found by New Chat's search.</summary>
public sealed class PersonItem(Participant person)
{
    public string Id { get; } = person.Id;
    public string Name { get; } = person.Name;
    public string Detail { get; } = person.Detail ?? "";
    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Avatar { get; } =
        Uri.TryCreate(person.AvatarUrl, UriKind.Absolute, out var uri) ? new BitmapImage(uri) : null;

    public override string ToString() => Name;
}
