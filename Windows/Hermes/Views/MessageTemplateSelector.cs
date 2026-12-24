using Hermes.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Hermes.Views;

/// <summary>Yours on the right in blue, theirs on the left in gray, system messages centered.</summary>
public sealed partial class MessageTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Outgoing { get; set; }
    public DataTemplate? Incoming { get; set; }
    public DataTemplate? System { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        MessageItem { IsSystem: true } => System,
        MessageItem { IsFromMe: true } => Outgoing,
        _ => Incoming,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
