using Avalonia;
using Avalonia.Controls;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.DesignSystem.Controls;

/// <summary>
/// Reusable solid opaque Shelf Picker popup card supporting both single-series binary assignment
/// and batch tri-state membership via <see cref="IShelfPickerOption"/>.
/// </summary>
public partial class ShelfPickerPopupContent : UserControl
{
    [GeneratedStyledProperty(DefaultValue = "Add to Shelf")]
    public partial string Title { get; set; }

    [GeneratedStyledProperty(DefaultValue = "No custom shelves yet. Click + Add Shelf in the sidebar to create one.")]
    public partial string EmptyMessage { get; set; }

    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool HasShelves { get; set; }

    [GeneratedStyledProperty]
    public partial IEnumerable<IShelfPickerOption>? Shelves { get; set; }

    [GeneratedStyledProperty]
    public partial Thickness OuterPadding { get; set; }

    [GeneratedStyledProperty(DefaultValue = 204.0)]
    public partial double CardMinWidth { get; set; }

    [GeneratedStyledProperty(DefaultValue = 260.0)]
    public partial double CardMaxWidth { get; set; }

    public ShelfPickerPopupContent()
    {
        OuterPadding = new Thickness(14, 10, 14, 18);
        InitializeComponent();
    }
}
