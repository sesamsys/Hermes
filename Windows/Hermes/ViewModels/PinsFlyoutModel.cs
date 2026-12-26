using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;

namespace Hermes.ViewModels;

/// <summary>What the pinned messages flyout shows: the messages, or a line saying there are none.</summary>
public sealed class PinsFlyoutModel : Observable
{
    private bool _hasPins;

    public ObservableCollection<PinnedItem> Items { get; } = [];
    public Visibility ListVisibility => _hasPins ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyVisibility => _hasPins ? Visibility.Collapsed : Visibility.Visible;

    public void Show(IEnumerable<PinnedItem> pins)
    {
        Items.Clear();
        foreach (var pin in pins)
        {
            Items.Add(pin);
        }
        _hasPins = Items.Count > 0;
        Changed(nameof(ListVisibility));
        Changed(nameof(EmptyVisibility));
    }
}
