using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Continue Reading shelf, displaying recently read chapters
/// with page-level progress and a resume hook ready for the Reader (Brief #7).
/// </summary>
public sealed partial class ContinueReadingViewModel : SectionViewModelBase, IDisposable
{
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly Action _navigateToLibrary;
    private CancellationTokenSource? _coverLoadCts;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private string _itemCountLabel = "No reading history yet";

    public ContinueReadingViewModel(
        AsyncCoverImageLoader coverLoader,
        Action navigateToLibrary)
        : base(
            NavSection.ContinueReading,
            "Continue Reading",
            "Pick up right where you left off.")
    {
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(navigateToLibrary);

        _coverLoader = coverLoader;
        _navigateToLibrary = navigateToLibrary;
    }

    /// <summary>
    /// Raised when the user clicks a Continue Reading card (hook ready for Brief #7 Reader).
    /// </summary>
    public event EventHandler<ContinueReadingItem>? ResumeRequested;

    public ObservableCollection<ContinueReadingCardViewModel> Items { get; } = [];

    public bool IsEmpty => !HasItems;

    partial void OnHasItemsChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        CancelCoverLoads();
        _coverLoadCts = new CancellationTokenSource();
        CancellationToken coverCt = _coverLoadCts.Token;

        Items.Clear();
        foreach (ContinueReadingItem entry in snapshot.ContinueReading)
        {
            var card = new ContinueReadingCardViewModel(entry, ResumeChapter);
            Items.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
        }

        HasItems = Items.Count > 0;
        ItemCountLabel = Items.Count switch
        {
            0 => "No reading history yet",
            1 => "1 chapter in progress",
            _ => $"{Items.Count} chapters in progress"
        };
    }

    [RelayCommand]
    private void ResumeChapter(ContinueReadingCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        ResumeRequested?.Invoke(this, card.Item);
    }

    [RelayCommand]
    private void GoToLibrary() => _navigateToLibrary();

    public void Dispose() => CancelCoverLoads();

    private void CancelCoverLoads()
    {
        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;
    }
}
