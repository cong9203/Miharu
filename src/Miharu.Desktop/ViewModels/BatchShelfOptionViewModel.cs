using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Controls;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Tri-state custom shelf membership option shown inside the Batch Action Bar's Shelf popup.
/// </summary>
public sealed partial class BatchShelfOptionViewModel : ObservableObject, IShelfPickerOption
{
    [ObservableProperty]
    private bool _isAllAssigned;

    [ObservableProperty]
    private bool _isPartiallyAssigned;

    public BatchShelfOptionViewModel(
        Guid shelfId,
        string name,
        string iconKey,
        bool isAllAssigned,
        bool isPartiallyAssigned,
        IRelayCommand toggleCommand)
    {
        ShelfId = shelfId;
        Name = name;
        IconKind = ShelfIconHelper.ResolveIconKind(iconKey);
        _isAllAssigned = isAllAssigned;
        _isPartiallyAssigned = isPartiallyAssigned;
        ToggleCommand = toggleCommand;
    }

    public Guid ShelfId { get; }

    public string Name { get; }

    public MiharuIconKind IconKind { get; }

    public bool IsAnyAssigned => IsAllAssigned || IsPartiallyAssigned;

    public bool IsHighlighted => IsAnyAssigned;
    public bool IsIconFilled => IsAllAssigned;
    public bool ShowCheckMark => IsAllAssigned;
    public bool ShowPartialMark => IsPartiallyAssigned;

    public IRelayCommand ToggleCommand { get; }

    ICommand IShelfPickerOption.ToggleCommand => ToggleCommand;

    partial void OnIsAllAssignedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyAssigned));
        OnPropertyChanged(nameof(IsHighlighted));
        OnPropertyChanged(nameof(IsIconFilled));
        OnPropertyChanged(nameof(ShowCheckMark));
    }

    partial void OnIsPartiallyAssignedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAnyAssigned));
        OnPropertyChanged(nameof(IsHighlighted));
        OnPropertyChanged(nameof(ShowPartialMark));
    }
}
