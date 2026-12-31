using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Controls;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Selectable icon option rendered in the 12-icon picker inside the New / Rename Shelf modal.
/// </summary>
public sealed partial class ShelfIconOptionViewModel : ObservableObject
{
    private readonly Action<string> _select;

    [ObservableProperty]
    private bool _isSelected;

    public ShelfIconOptionViewModel(string key, MiharuIconKind iconKind, string label, bool isSelected, Action<string> select)
    {
        Key = key;
        IconKind = iconKind;
        Label = label;
        _isSelected = isSelected;
        _select = select;
    }

    public string Key { get; }

    public MiharuIconKind IconKind { get; }

    public string Label { get; }

    [RelayCommand]
    private void Select() => _select(Key);
}
