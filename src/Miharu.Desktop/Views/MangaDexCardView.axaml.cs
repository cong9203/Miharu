using Avalonia.Controls;
using Avalonia.Input;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class MangaDexCardView : UserControl
{
    public MangaDexCardView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MangaDexCardViewModel vm)
        {
            vm.EnsureCoverLoaded();
        }
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (DataContext is MangaDexCardViewModel vm && vm.OpenDetailCommand.CanExecute(null))
        {
            vm.OpenDetailCommand.Execute(null);
            e.Handled = true;
        }
    }
}
