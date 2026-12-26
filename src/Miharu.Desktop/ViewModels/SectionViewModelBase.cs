using CommunityToolkit.Mvvm.ComponentModel;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Base class for top-level section ViewModels hosted inside the Desktop Shell content area.
/// </summary>
public abstract class SectionViewModelBase : ObservableObject
{
    protected SectionViewModelBase(NavSection section, string title, string subtitle)
    {
        Section = section;
        Title = title;
        Subtitle = subtitle;
    }

    public NavSection Section { get; }

    public string Title { get; }

    public string Subtitle { get; }
}
