using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Desktop.DesignSystem.Controls;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Represents a single navigation destination in the collapsible floating glass sidebar.
/// </summary>
public sealed partial class NavItemViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isExpanded = true;

    public NavItemViewModel(NavSection section, string title, MiharuIconKind icon, IRelayCommand selectCommand)
    {
        Section = section;
        Title = title;
        Icon = icon;
        SelectCommand = selectCommand;
    }

    public NavSection Section { get; }

    public string Title { get; }

    public MiharuIconKind Icon { get; }

    public IRelayCommand SelectCommand { get; }
}
