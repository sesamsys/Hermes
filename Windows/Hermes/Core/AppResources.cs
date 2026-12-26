using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Hermes.Core;

/// <summary>The app's theme resources (brushes and styles), looked up by key.</summary>
public static class AppResources
{
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>Secondary text: captions, hints, empty states.</summary>
    public static Brush SecondaryText => Brush("TextFillColorSecondaryBrush");

    /// <summary>The small text style for captions.</summary>
    public static Style Caption => Style("CaptionTextBlockStyle");
}