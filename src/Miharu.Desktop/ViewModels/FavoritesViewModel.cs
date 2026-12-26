using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Favorites shelf, reusing <see cref="SeriesCardViewModel"/>
/// and staying synchronized with SQLite favorite toggles across all views.
/// </summary>
public sealed partial class FavoritesViewModel : SectionViewModelBase, IDisposable
{
    private readonly LibraryOrchestrator _orchestrator;
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly Action _navigateToLibrary;
    private readonly Dictionary<Guid, Series> _seriesLookup = [];
    private readonly Dictionary<Guid, SeriesProgressSummary> _progressLookup = [];
    private CancellationTokenSource? _coverLoadCts;

    [ObservableProperty]
    private bool _hasFavorites;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _favoritesCountLabel = "No favorites yet";

    public FavoritesViewModel(
        LibraryOrchestrator orchestrator,
        AsyncCoverImageLoader coverLoader,
        ThemeService themeService,
        Action navigateToLibrary)
        : base(
            NavSection.Favorites,
            "Favorites",
            "Quick access to your bookmarked series.")
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(navigateToLibrary);

        _orchestrator = orchestrator;
        _coverLoader = coverLoader;
        _themeService = themeService;
        _navigateToLibrary = navigateToLibrary;

        _orchestrator.SeriesFavoriteChanged += OnSeriesFavoriteChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
    }

    /// <summary>
    /// Raised when the user opens a favorited series card to view Series Details.
    /// </summary>
    public event EventHandler<Series>? SeriesOpenRequested;

    public ObservableCollection<SeriesCardViewModel> FavoriteCards { get; } = [];

    public bool IsEmpty => !HasFavorites;

    partial void OnHasFavoritesChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    public void ApplySnapshot(LibrarySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        CancelCoverLoads();
        _coverLoadCts = new CancellationTokenSource();
        CancellationToken coverCt = _coverLoadCts.Token;

        _seriesLookup.Clear();
        _progressLookup.Clear();
        foreach (Series series in snapshot.Series)
        {
            _seriesLookup[series.Id] = series;
        }

        foreach (KeyValuePair<Guid, SeriesProgressSummary> kvp in snapshot.ProgressBySeries)
        {
            _progressLookup[kvp.Key] = kvp.Value;
        }

        FavoriteCards.Clear();
        foreach (Series series in snapshot.Series
                     .Where(static s => s.IsFavorite)
                     .OrderBy(static s => s.SortTitle, NaturalStringComparer.OrdinalIgnoreCase)
                     .ThenBy(static s => s.Title, NaturalStringComparer.OrdinalIgnoreCase))
        {
            _progressLookup.TryGetValue(series.Id, out SeriesProgressSummary? progress);
            var card = new SeriesCardViewModel(
                series,
                progress,
                _orchestrator,
                OpenSeries,
                isGlassTransparencyEnabled: _themeService.IsGlassTransparencyEnabled);
            FavoriteCards.Add(card);
            _ = card.LoadCoverAsync(_coverLoader, coverCt);
        }

        UpdateCountState();
    }

    [RelayCommand]
    private void OpenSeries(SeriesCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        SeriesOpenRequested?.Invoke(this, card.Series);
    }

    [RelayCommand]
    private void GoToLibrary() => _navigateToLibrary();

    public void Dispose()
    {
        _orchestrator.SeriesFavoriteChanged -= OnSeriesFavoriteChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        CancelCoverLoads();
    }

    private void OnSeriesFavoriteChanged(object? sender, SeriesFavoriteChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_seriesLookup.TryGetValue(e.SeriesId, out Series? existingSeries))
            {
                _seriesLookup[e.SeriesId] = existingSeries with { IsFavorite = e.IsFavorite };
            }

            SeriesCardViewModel? existingCard = FavoriteCards.FirstOrDefault(c => c.SeriesId == e.SeriesId);
            if (!e.IsFavorite)
            {
                if (existingCard is not null)
                {
                    FavoriteCards.Remove(existingCard);
                    UpdateCountState();
                }

                return;
            }

            if (existingCard is not null)
            {
                existingCard.SyncFavoriteState(true);
                return;
            }

            if (_seriesLookup.TryGetValue(e.SeriesId, out Series? addedSeries))
            {
                _progressLookup.TryGetValue(e.SeriesId, out SeriesProgressSummary? progress);
                var card = new SeriesCardViewModel(
                    addedSeries,
                    progress,
                    _orchestrator,
                    OpenSeries,
                    isGlassTransparencyEnabled: _themeService.IsGlassTransparencyEnabled);

                int insertIndex = 0;
                while (insertIndex < FavoriteCards.Count &&
                       NaturalStringComparer.OrdinalIgnoreCase.Compare(FavoriteCards[insertIndex].SortTitle, card.SortTitle) <= 0)
                {
                    insertIndex++;
                }

                FavoriteCards.Insert(insertIndex, card);
                CancellationToken coverCt = _coverLoadCts?.Token ?? CancellationToken.None;
                _ = card.LoadCoverAsync(_coverLoader, coverCt);
                UpdateCountState();
            }
        });
    }

    private void UpdateCountState()
    {
        HasFavorites = FavoriteCards.Count > 0;
        FavoritesCountLabel = FavoriteCards.Count switch
        {
            0 => "No favorites yet",
            1 => "1 favorited series",
            _ => $"{FavoriteCards.Count} favorited series"
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            bool enabled = _themeService.IsGlassTransparencyEnabled;
            IsGlassTransparencyEnabled = enabled;
            foreach (SeriesCardViewModel card in FavoriteCards)
            {
                card.IsGlassTransparencyEnabled = enabled;
            }
        });
    }

    private void CancelCoverLoads()
    {
        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;
    }
}
