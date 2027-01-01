using Avalonia.Controls;

namespace Miharu.Desktop.Views;

public partial class SeriesDetailsView : UserControl
{
    private const double MinHeroMaxHeight = 160.0;
    private const double MaxHeroMaxHeight = 260.0;
    private const double HeroHeightRatio = 0.34;

    public SeriesDetailsView()
    {
        InitializeComponent();
        SizeChanged += OnViewSizeChanged;
    }

    private void OnViewSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (PART_HeroScrollViewer is not null && e.NewSize.Height > 0)
        {
            PART_HeroScrollViewer.MaxHeight = Math.Clamp(e.NewSize.Height * HeroHeightRatio, MinHeroMaxHeight, MaxHeroMaxHeight);
        }
    }
}
