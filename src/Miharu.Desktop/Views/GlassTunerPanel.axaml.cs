// TODO: Temporary glass & ambient tuner — remove once values are finalized.
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

public partial class GlassTunerPanel : UserControl
{
    public GlassTunerPanel()
    {
        InitializeComponent();
    }

    private async void OnCopyValuesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GlassTunerViewModel vm)
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard is null)
        {
            return;
        }

        await topLevel.Clipboard.SetTextAsync(vm.BuildSnippet()).ConfigureAwait(true);
        vm.NotifyCopied();
    }
}
