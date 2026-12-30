using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Tri-state tag chip rendered inside the MangaDex Filter popup (<c>Neutral</c> → <c>Include</c> → <c>Exclude</c>).
/// </summary>
public sealed partial class MangaDexTagChipViewModel : ObservableObject
{
    private readonly Action<MangaDexTagChipViewModel>? _onChanged;

    [ObservableProperty]
    private MangaDexTagFilterState _state;

    public MangaDexTagChipViewModel(MangaDexTag tag, MangaDexTagFilterState initialState = MangaDexTagFilterState.Neutral, Action<MangaDexTagChipViewModel>? onChanged = null)
    {
        ArgumentNullException.ThrowIfNull(tag);
        Tag = tag;
        _state = initialState;
        _onChanged = onChanged;
    }

    public MangaDexTag Tag { get; }
    public string Name => Tag.Name;
    public bool IsIncluded => State == MangaDexTagFilterState.Include;
    public bool IsExcluded => State == MangaDexTagFilterState.Exclude;
    public bool IsNeutral => State == MangaDexTagFilterState.Neutral;

    public string DisplayLabel => State switch
    {
        MangaDexTagFilterState.Include => $"+ {Tag.Name}",
        MangaDexTagFilterState.Exclude => $"− {Tag.Name}",
        _ => Tag.Name
    };

    public string ToolTipText => State switch
    {
        MangaDexTagFilterState.Include => "Included (click to exclude)",
        MangaDexTagFilterState.Exclude => "Excluded (click to clear)",
        _ => "Click to include, click again to exclude"
    };

    partial void OnStateChanged(MangaDexTagFilterState value)
    {
        OnPropertyChanged(nameof(IsIncluded));
        OnPropertyChanged(nameof(IsExcluded));
        OnPropertyChanged(nameof(IsNeutral));
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(ToolTipText));
        _onChanged?.Invoke(this);
    }

    [RelayCommand]
    private void CycleState()
    {
        State = State switch
        {
            MangaDexTagFilterState.Neutral => MangaDexTagFilterState.Include,
            MangaDexTagFilterState.Include => MangaDexTagFilterState.Exclude,
            _ => MangaDexTagFilterState.Neutral
        };
    }
}

/// <summary>
/// Removable pill chip displayed in <c>MangaDexView</c>'s active filters banner.
/// </summary>
public sealed class MangaDexActiveFilterChipViewModel
{
    public MangaDexActiveFilterChipViewModel(string label, bool isExclude, Action removeAction)
    {
        ArgumentNullException.ThrowIfNull(removeAction);
        Label = label;
        IsExclude = isExclude;
        RemoveCommand = new RelayCommand(removeAction);
    }

    public string Label { get; }
    public bool IsExclude { get; }
    public IRelayCommand RemoveCommand { get; }
}

/// <summary>
/// Toggle option for Content Rating selection inside the MangaDex Filter popup.
/// </summary>
public sealed partial class MangaDexContentRatingToggleViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public MangaDexContentRatingToggleViewModel(string value, string label, bool isSelected)
    {
        Value = value;
        Label = label;
        _isSelected = isSelected;
    }

    public string Value { get; }
    public string Label { get; }
}
