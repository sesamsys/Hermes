using Hermes.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Hermes.Views;

/// <summary>
/// A TextBlock's text as runs, tags in bold: <c>views:RichText.Spans="{x:Bind TextSpans, Mode=OneWay}"</c>
/// (x:Bind can't set Inlines).
/// </summary>
public static class RichText
{
    public static readonly DependencyProperty SpansProperty = DependencyProperty.RegisterAttached(
        "Spans", typeof(object), typeof(RichText), new PropertyMetadata(null, SpansChanged));

    public static object? GetSpans(DependencyObject element) => element.GetValue(SpansProperty);
    public static void SetSpans(DependencyObject element, object? value) => element.SetValue(SpansProperty, value);

    private static void SpansChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock block)
        {
            return;
        }
        block.Inlines.Clear();
        if (args.NewValue is not IReadOnlyList<TextSpan> spans)
        {
            return;
        }
        foreach (var span in spans)
        {
            var run = new Run { Text = span.Text };
            if (span.IsTag)
            {
                run.FontWeight = FontWeights.SemiBold;
            }
            if (span.Link is { } url)
            {
                // Underlined; its color follows the bubble (ThemeBubble.ColorLinks).
                var link = new Hyperlink { UnderlineStyle = UnderlineStyle.Single };
                Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(link, url.AbsoluteUri);
                link.Inlines.Add(run);
                link.Click += async (_, _) => await Hermes.Core.MediaService.OpenLink(url.AbsoluteUri);
                block.Inlines.Add(link);
            }
            else
            {
                block.Inlines.Add(run);
            }
        }
        ThemeBubble.ColorLinks(block);
    }
}
