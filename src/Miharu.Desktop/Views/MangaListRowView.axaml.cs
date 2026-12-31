using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class MangaListRowView : UserControl
{
    public MangaListRowView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnRowPointerPressed, RoutingStrategies.Tunnel);
    }

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not SeriesCardViewModel vm || !vm.SupportsSelection)
        {
            return;
        }

        PointerPointProperties props = e.GetCurrentPoint(this).Properties;
        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        bool isCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool isShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (vm.IsSelectionMode || isCtrl || isShift)
        {
            vm.HandleSelectionClick(isCtrl, isShift);
            e.Handled = true;
        }
    }
}
