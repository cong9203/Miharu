using System.Windows.Input;
using Miharu.Desktop.DesignSystem.Controls;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Compiled-binding contract shared by <see cref="SeriesShelfOptionViewModel"/> (binary)
/// and <see cref="BatchShelfOptionViewModel"/> (tri-state) inside <see cref="ShelfPickerPopupContent"/>.
/// </summary>
public interface IShelfPickerOption
{
    string Name { get; }
    MiharuIconKind IconKind { get; }
    bool IsHighlighted { get; }
    bool IsIconFilled { get; }
    bool ShowCheckMark { get; }
    bool ShowPartialMark { get; }
    ICommand ToggleCommand { get; }
}
