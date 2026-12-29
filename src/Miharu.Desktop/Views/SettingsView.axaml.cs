using Avalonia;
using Avalonia.Controls;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FocusDismissHelper.Attach(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        FocusDismissHelper.Detach(this);
        base.OnDetachedFromVisualTree(e);
    }
}
