using Miharu.Desktop.DesignSystem.Controls;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Clean placeholder ViewModel for sections populated in upcoming briefs (Library, Continue Reading, Favorites).
/// </summary>
public sealed class SectionPlaceholderViewModel : SectionViewModelBase
{
    public SectionPlaceholderViewModel(
        NavSection section,
        string title,
        string subtitle,
        string description,
        string upcomingMilestone,
        MiharuIconKind icon)
        : base(section, title, subtitle)
    {
        Description = description;
        UpcomingMilestone = upcomingMilestone;
        Icon = icon;
    }

    public string Description { get; }

    public string UpcomingMilestone { get; }

    public MiharuIconKind Icon { get; }
}
