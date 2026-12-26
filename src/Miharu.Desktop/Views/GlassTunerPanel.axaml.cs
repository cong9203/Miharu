using Avalonia.Controls;
using Avalonia.Input.Platform;
using Miharu.Desktop.ViewModels;

namespace Miharu.Desktop.Views;

// TODO: Temporary glass tuner — remove once values are finalized.
public partial class GlassTunerPanel : UserControl
{
    public GlassTunerPanel()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is GlassTunerViewModel vm)
        {
            vm.AttachClipboard(CopyTextAsync);
        }
    }

    private async Task CopyTextAsync(string text)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard is not null)
        {
            await topLevel.Clipboard.SetTextAsync(text).ConfigureAwait(true);
        }
    }
}
