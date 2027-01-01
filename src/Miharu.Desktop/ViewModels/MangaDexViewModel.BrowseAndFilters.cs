using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MangaDexViewModel : SectionViewModelBase, IDisposable
{
    public void SubmitSearch(string? query)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        ActiveSearchQuery = trimmed;

        if (string.IsNullOrWhiteSpace(trimmed) && ActiveRemoteSortField == MangaDexBrowseSortField.Relevance)
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.LatestUploaded;
        }
        else if (!string.IsNullOrWhiteSpace(trimmed))
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.Relevance;
            ActiveSortDirection = SortDirection.Descending;
        }

        if (IsSavedSelected)
        {
            _hasLoadedOnce = true;
            _ = LoadSavedAsync();
            NotifyFilterStateChanged();
            return;
        }

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
            return;
        }

        _hasLoadedOnce = true;
        NotifyFilterStateChanged();
        _ = LoadBrowsePageAsync(reset: true);
    }

    public void SyncSearchTextCleared()
    {
        bool hadQuery = !string.IsNullOrWhiteSpace(ActiveSearchQuery);
        ActiveSearchQuery = string.Empty;

        if (ActiveRemoteSortField == MangaDexBrowseSortField.Relevance)
        {
            ActiveRemoteSortField = MangaDexBrowseSortField.LatestUploaded;
        }

        if (hadQuery && _hasLoadedOnce && IsBrowseOrSavedTab)
        {
            NotifyFilterStateChanged();
            _ = ReloadCurrentTabAsync();
        }
    }

    public void ApplyRemoteFilters(
        string? status,
        string? demographic,
        IReadOnlyList<string>? contentRatings,
        IReadOnlyList<MangaDexTag> includedTags,
        IReadOnlyList<MangaDexTag> excludedTags)
    {
        _filterStatus = NormalizeOptionalFilter(status);
        _filterDemographic = NormalizeOptionalFilter(demographic);
        _filterContentRatingsOverride = NormalizeContentRatingOverride(contentRatings);

        _includedTags.Clear();
        _includedTags.AddRange(includedTags);
        _excludedTags.Clear();
        _excludedTags.AddRange(excludedTags);

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    public void ApplySavedFilters(string? status, IReadOnlyList<string>? contentRatings)
    {
        _filterStatus = NormalizeOptionalFilter(status);
        _filterContentRatingsOverride = NormalizeContentRatingOverride(contentRatings);

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsSavedSelected)
        {
            _ = LoadSavedAsync();
        }
    }

    public void ApplyTagFilter(MangaDexTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // Mandatory refinement: clear stale TitleQuery so previous search never intersects into 0 results.
        ActiveSearchQuery = string.Empty;
        _filterAuthorId = null;
        _filterAuthorName = null;
        _filterArtistId = null;
        _filterArtistName = null;
        _filterStatus = null;
        _filterDemographic = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _includedTags.Add(tag);

        ActiveRemoteSortField = MangaDexBrowseSortField.MostFollowed;
        ActiveSortDirection = SortDirection.Descending;

        RebuildActiveFilterChips();

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
        }
        else
        {
            _hasLoadedOnce = true;
            _ = LoadBrowsePageAsync(reset: true);
        }

        NotifyFilterStateChanged();
    }

    public void ApplyCreatorFilter(string creatorId, string creatorName, bool isArtist)
    {
        if (string.IsNullOrWhiteSpace(creatorId))
        {
            return;
        }

        // Mandatory refinement: clear stale TitleQuery so previous search never intersects into 0 results.
        ActiveSearchQuery = string.Empty;
        _filterStatus = null;
        _filterDemographic = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _filterAuthorId = isArtist ? null : creatorId.Trim();
        _filterAuthorName = isArtist ? null : creatorName.Trim();
        _filterArtistId = isArtist ? creatorId.Trim() : null;
        _filterArtistName = isArtist ? creatorName.Trim() : null;

        ActiveRemoteSortField = MangaDexBrowseSortField.MostFollowed;
        ActiveSortDirection = SortDirection.Descending;

        RebuildActiveFilterChips();

        if (ActiveTab != MangaDexBrowseTab.Browse)
        {
            _suppressNextTabReset = true;
            ActiveTab = MangaDexBrowseTab.Browse;
        }
        else
        {
            _hasLoadedOnce = true;
            _ = LoadBrowsePageAsync(reset: true);
        }

        NotifyFilterStateChanged();
    }

    public void ResetFilters()
    {
        _filterStatus = null;
        _filterDemographic = null;
        _filterContentRatingsOverride = null;
        _includedTags.Clear();
        _excludedTags.Clear();
        _filterAuthorId = null;
        _filterAuthorName = null;
        _filterArtistId = null;
        _filterArtistName = null;

        RebuildActiveFilterChips();
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    [RelayCommand]
    private void ClearAllFilters() => ResetFilters();

    public void SetRemoteSort(MangaDexBrowseSortField field, SortDirection direction)
    {
        if (field == MangaDexBrowseSortField.Relevance && !HasActiveSearchQuery)
        {
            field = MangaDexBrowseSortField.MostFollowed;
        }

        ActiveRemoteSortField = field;
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsRemoteBrowseTab)
        {
            _ = LoadBrowsePageAsync(reset: true);
        }
    }

    public void SetSavedSort(MangaDexSavedSortField field, SortDirection direction)
    {
        ActiveSavedSortField = field;
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsSavedSelected)
        {
            _ = LoadSavedAsync();
        }
    }

    public void SetSortDirection(SortDirection direction)
    {
        ActiveSortDirection = direction;
        NotifyFilterStateChanged();

        if (_hasLoadedOnce && IsBrowseOrSavedTab)
        {
            _ = ReloadCurrentTabAsync();
        }
    }

    public MangaDexBrowseQuery BuildCurrentQuery()
    {
        AppSettings settings = _settingsService.Current;
        string? titleQuery = string.IsNullOrWhiteSpace(ActiveSearchQuery) ? null : ActiveSearchQuery.Trim();
        MangaDexBrowseSortField effectiveSort = ActiveRemoteSortField == MangaDexBrowseSortField.Relevance && titleQuery is null
            ? MangaDexBrowseSortField.MostFollowed
            : ActiveRemoteSortField;

        return new MangaDexBrowseQuery(
            TitleQuery: titleQuery,
            Status: _filterStatus,
            PublicationDemographic: _filterDemographic,
            ContentRatings: EffectiveContentRatings,
            Languages: settings.MangaDexChapterLanguages,
            IncludedTags: [.. _includedTags],
            ExcludedTags: [.. _excludedTags],
            AuthorId: _filterAuthorId,
            AuthorName: _filterAuthorName,
            ArtistId: _filterArtistId,
            ArtistName: _filterArtistName,
            SortField: effectiveSort,
            SortDirection: ActiveSortDirection,
            RequireAvailableChapters: titleQuery is null && !HasActiveFilters);
    }

    [RelayCommand]
    private async Task OpenRandomMangaAsync()
    {
        if (_disposed || IsLoadingRandom)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _randomCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoadingRandom = true;
        ErrorMessage = null;

        try
        {
            IReadOnlyList<string> ratings = EffectiveContentRatings;
            string[]? includedIds = _includedTags.Count > 0 ? _includedTags.Select(static t => t.Id).ToArray() : null;
            string[]? excludedIds = _excludedTags.Count > 0 ? _excludedTags.Select(static t => t.Id).ToArray() : null;

            MangaDexManga randomManga = await _apiClient
                .GetRandomMangaAsync(ratings, includedIds, excludedIds, ct)
                .ConfigureAwait(true);

            if (!ct.IsCancellationRequested && !_disposed)
            {
                _openMangaDetail(randomManga);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.OpenRandomMangaAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not fetch a random manga: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingRandom = false;
            }
        }
    }

    private async Task LoadBrowsePageAsync(bool reset)
    {
        if (_disposed)
        {
            return;
        }

        CancellationToken ct = ResetLoadCts();

        if (reset)
        {
            _nextOffset = 0;
            Items.Clear();
            CanLoadMore = false;
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowLoadMoreButton));
            OnPropertyChanged(nameof(ShowEmptyState));
            IsLoading = true;
        }
        else
        {
            IsLoadingMore = true;
        }

        ErrorMessage = null;

        try
        {
            MangaDexBrowseQuery query = BuildCurrentQuery();
            int offset = reset ? 0 : _nextOffset;

            MangaDexPagedResult<MangaDexManga> result = await _apiClient
                .BrowseMangaAsync(query, PageSize, offset, ct)
                .ConfigureAwait(true);

            IReadOnlyList<MangaDexSavedMangaRecord> savedRecords = await _storageRepository
                .GetSavedMangaAsync(ct)
                .ConfigureAwait(true);

            var savedLookup = savedRecords.ToDictionary(static r => r.MangaId, StringComparer.OrdinalIgnoreCase);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            bool isSmall = ViewMode == BrowseViewMode.Small;
            foreach (MangaDexManga manga in result.Items)
            {
                bool isSaved = savedLookup.TryGetValue(manga.Id, out MangaDexSavedMangaRecord? savedRec);
                Items.Add(new MangaDexCardViewModel(
                    manga: manga,
                    imageLoader: _imageLoader,
                    openDetail: _openMangaDetail,
                    isSmallViewMode: isSmall,
                    isSaved: isSaved,
                    unreadCount: savedRec?.SafeUnreadCount ?? 0,
                    toggleSaveAsync: ToggleSaveFromCardAsync));
            }

            _nextOffset = result.Offset + result.Items.Count;
            CanLoadMore = result.HasMore && result.Items.Count > 0;

            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ShowLoadMoreButton));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexViewModel.LoadBrowsePageAsync", ex);
            if (!ct.IsCancellationRequested && !_disposed)
            {
                ErrorMessage = $"Could not load MangaDex feed: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                IsLoadingMore = false;
                OnPropertyChanged(nameof(ShowEmptyState));
            }
        }
    }

    private void RebuildActiveFilterChips()
    {
        ActiveFilterChips.Clear();

        if (!string.IsNullOrWhiteSpace(_filterStatus))
        {
            string label = $"Status: {char.ToUpperInvariant(_filterStatus[0])}{_filterStatus[1..]}";
            ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel(label, isExclude: false, () =>
            {
                _filterStatus = null;
                RebuildActiveFilterChips();
                NotifyFilterStateChanged();
                _ = ReloadCurrentTabAsync();
            }));
        }

        if (_filterContentRatingsOverride is { Length: > 0 } &&
            BuildCurrentQuery().HasContentRatingOverride(_settingsService.Current.MangaDexContentRatings))
        {
            string joined = string.Join(", ", _filterContentRatingsOverride.Select(MangaDexContentRating.GetDisplayLabel));
            ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Rating: {joined}", isExclude: false, () =>
            {
                _filterContentRatingsOverride = null;
                RebuildActiveFilterChips();
                NotifyFilterStateChanged();
                _ = ReloadCurrentTabAsync();
            }));
        }

        if (IsRemoteBrowseTab)
        {
            if (!string.IsNullOrWhiteSpace(_filterDemographic))
            {
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel(
                    $"Demographic: {MangaDexPublicationDemographic.GetDisplayLabel(_filterDemographic)}",
                    isExclude: false,
                    () =>
                    {
                        _filterDemographic = null;
                        RebuildActiveFilterChips();
                        NotifyFilterStateChanged();
                        _ = ReloadCurrentTabAsync();
                    }));
            }

            if (!string.IsNullOrWhiteSpace(_filterAuthorId))
            {
                string authorLabel = string.IsNullOrWhiteSpace(_filterAuthorName) ? _filterAuthorId : _filterAuthorName;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Author: {authorLabel}", isExclude: false, () =>
                {
                    _filterAuthorId = null;
                    _filterAuthorName = null;
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            if (!string.IsNullOrWhiteSpace(_filterArtistId))
            {
                string artistLabel = string.IsNullOrWhiteSpace(_filterArtistName) ? _filterArtistId : _filterArtistName;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"Artist: {artistLabel}", isExclude: false, () =>
                {
                    _filterArtistId = null;
                    _filterArtistName = null;
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            foreach (MangaDexTag tag in _includedTags.ToList())
            {
                MangaDexTag captured = tag;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"+ {tag.Name}", isExclude: false, () =>
                {
                    _includedTags.RemoveAll(t => string.Equals(t.Id, captured.Id, StringComparison.OrdinalIgnoreCase));
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }

            foreach (MangaDexTag tag in _excludedTags.ToList())
            {
                MangaDexTag captured = tag;
                ActiveFilterChips.Add(new MangaDexActiveFilterChipViewModel($"− {tag.Name}", isExclude: true, () =>
                {
                    _excludedTags.RemoveAll(t => string.Equals(t.Id, captured.Id, StringComparison.OrdinalIgnoreCase));
                    RebuildActiveFilterChips();
                    NotifyFilterStateChanged();
                    _ = ReloadCurrentTabAsync();
                }));
            }
        }

        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(ShowActiveFilterBanner));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
    }

    private void NotifyFilterStateChanged() => FilterStateChanged?.Invoke(this, EventArgs.Empty);

    private static string? NormalizeOptionalFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant();
    }

    private string[]? NormalizeContentRatingOverride(IReadOnlyList<string>? ratings)
    {
        if (ratings is null || ratings.Count == 0)
        {
            return null;
        }

        string[] sanitized = MangaDexContentRating.SanitizeRatings(ratings);
        string[] defaults = MangaDexContentRating.SanitizeRatings(_settingsService.Current.MangaDexContentRatings);
        if (sanitized.Length == defaults.Length &&
            sanitized.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(defaults))
        {
            return null;
        }

        return sanitized;
    }
}
