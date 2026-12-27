using Avalonia.Controls;

namespace Miharu.Desktop.Views;

public partial class ContinueReadingView : UserControl
{
    public ContinueReadingView()
    {
        InitializeComponent();
    }

    private void OnGridScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (PART_HeaderBlur is not null && PART_ScrollViewer is not null)
        {
            PART_HeaderBlur.IsScrolled = PART_ScrollViewer.Offset.Y > 0.5;
        }
    }
}
