using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Sidebar navigation item for a user-created custom shelf with right-click management commands.
/// </summary>
public sealed partial class ShelfNavItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private int _sortOrder;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;

    public ShelfNavItemViewModel(
        Shelf shelf,
        bool isSelected,
        bool isExpanded,
        bool canMoveUp,
        bool canMoveDown,
        IRelayCommand selectCommand,
        IRelayCommand renameCommand,
        IRelayCommand moveUpCommand,
        IRelayCommand moveDownCommand,
        IRelayCommand deleteCommand)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        Shelf = shelf;
        ShelfId = shelf.Id;
        _name = shelf.Name;
        _sortOrder = shelf.SortOrder;
        _isSelected = isSelected;
        _isExpanded = isExpanded;
        _canMoveUp = canMoveUp;
        _canMoveDown = canMoveDown;
        SelectCommand = selectCommand;
        RenameCommand = renameCommand;
        MoveUpCommand = moveUpCommand;
        MoveDownCommand = moveDownCommand;
        DeleteCommand = deleteCommand;
    }

    public Shelf Shelf { get; private set; }

    public Guid ShelfId { get; }

    public IRelayCommand SelectCommand { get; }

    public IRelayCommand RenameCommand { get; }

    public IRelayCommand MoveUpCommand { get; }

    public IRelayCommand MoveDownCommand { get; }

    public IRelayCommand DeleteCommand { get; }

    public void Update(Shelf shelf, bool isSelected, bool isExpanded, bool canMoveUp, bool canMoveDown)
    {
        Shelf = shelf;
        Name = shelf.Name;
        SortOrder = shelf.SortOrder;
        IsSelected = isSelected;
        IsExpanded = isExpanded;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
    }
}
