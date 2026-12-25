using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hermes.ViewModels;

/// <summary>Someone who can be tagged with "@" in the open group, or @everyone (MentionCandidate on macOS).</summary>
public sealed class MentionCandidate
{
    public MentionCandidate(string? userId, string name, string? avatarUrl)
    {
        UserId = userId;
        Name = name;
        Avatar = Uri.TryCreate(avatarUrl, UriKind.Absolute, out var uri) ? new BitmapImage(uri) { DecodePixelWidth = 56 } : null;
    }

    public static MentionCandidate Everyone() => new(null, "everyone", null);

    /// <summary>Null for @everyone.</summary>
    public string? UserId { get; }
    public string Name { get; }
    public ImageSource? Avatar { get; }
    public bool IsEveryone => UserId is null;
    public string Detail => IsEveryone ? "Notify everyone in the chat" : "";
    public Visibility DetailVisibility => IsEveryone ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Its name, or one of the name's words, starts with what's typed (ignoring case and accents).</summary>
    public bool Matches(string typed)
    {
        if (typed.Length == 0)
        {
            return true;
        }
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        if (compare.IsPrefix(Name, typed, options))
        {
            return true;
        }
        for (var i = 1; i < Name.Length; i++)
        {
            if (Name[i - 1] == ' ' && compare.IsPrefix(Name[i..], typed, options))
            {
                return true;
            }
        }
        return false;
    }
}
