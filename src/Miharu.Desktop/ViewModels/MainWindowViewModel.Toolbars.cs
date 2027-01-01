using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;
using Miharu.Infrastructure.Imaging;
using Miharu.Infrastructure.MangaDex;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    partial void OnIsFilterPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsViewPopupOpen = false;
            IsSortPopupOpen = false;
            RefreshFilterPopupDraftFromActiveSection();
        }
    }

    partial void OnIsViewPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsFilterPopupOpen = false;
            IsSortPopupOpen = false;
        }
    }

    partial void OnIsSortPopupOpenChanged(bool value)
    {
        if (value)
        {
            IsFilterPopupOpen = false;
            IsViewPopupOpen = false;
        }
    }

    partial void OnCurrentViewModeChanged(BrowseViewMode value)
    {
        LibrarySection.SetViewMode(value);
        FavoritesSection.SetViewMode(value);
        PixivSavedSection.SetViewMode(value);
        PixivFollowingSection.SetViewMode(value);
        PixivFavoriteTagsSection.SetViewMode(value);
        PixivRankingsSection.SetViewMode(value);
        PixivSearchSection.SetViewMode(value);
        MangaDexSection.SetViewMode(value);

        OnPropertyChanged(nameof(ActiveViewModeLabel));
        OnPropertyChanged(nameof(ActiveViewModeIcon));
        OnPropertyChanged(nameof(IsLargeViewSelected));
        OnPropertyChanged(nameof(IsSmallViewSelected));
        OnPropertyChanged(nameof(IsListViewSelected));
    }

    partial void OnPixivSearchQueryChanged(string value) => OnPropertyChanged(nameof(HasPixivSearchQuery));

    partial void OnSelectedPixivBrowseFeedOptionChanged(string? value)
    {
        if (_isSyncingToolbarDropdowns || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        PixivRankingsSection.SetFeedFromLabel(value);
        SyncPixivToolbarDropdowns();
    }

    partial void OnSelectedPixivRatingOptionChanged(string? value)
    {
        if (_isSyncingToolbarDropdowns || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (PixivSection.IsBrowseVisible)
        {
            PixivRankingsSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsSearchVisible)
        {
            PixivSearchSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsFollowingVisible)
        {
            PixivFollowingSection.SetRatingFromLabel(value);
        }
        else if (PixivSection.IsFavoriteTagsVisible)
        {
            PixivFavoriteTagsSection.SetRatingFromLabel(value);
        }

        SyncPixivToolbarDropdowns();
    }

    private void OnPixivToolbarFiltersChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                SyncPixivToolbarDropdowns();
            }
        });
    }

    private void SyncPixivToolbarDropdowns()
    {
        if (_isSyncingToolbarDropdowns)
        {
            return;
        }

        _isSyncingToolbarDropdowns = true;
        try
        {
            IReadOnlyList<string> nextRatingOptions = PixivSection.IsBrowseVisible
                ? PixivRankingsSection.BrowseRatingOptions
                : PixivRankingsViewModel.RecommendedRatingOptions;

            if (!ReferenceEquals(PixivRatingOptions, nextRatingOptions))
            {
                PixivRatingOptions = nextRatingOptions;
            }

            SelectedPixivBrowseFeedOption = PixivRankingsSection.SelectedFeedLabel;

            SelectedPixivRatingOption = PixivSection.IsBrowseVisible
                ? PixivRankingsSection.SelectedRatingLabel
                : PixivSection.IsSearchVisible
                    ? PixivSearchSection.SelectedRatingLabel
                    : PixivSection.IsFollowingVisible
                        ? PixivFollowingSection.SelectedRatingLabel
                        : PixivSection.IsFavoriteTagsVisible
                            ? PixivFavoriteTagsSection.SelectedRatingLabel
                            : "All";
        }
        finally
        {
            _isSyncingToolbarDropdowns = false;
        }
    }

    private void OnPixivActiveContextChanged(object? sender, EventArgs e)
    {
        CloseAllToolbarPopups();
        SyncPixivToolbarDropdowns();
        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnMangaDexSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasMangaDexSearchQuery));
        if (string.IsNullOrWhiteSpace(value))
        {
            MangaDexSection.SyncSearchTextCleared();
        }
    }

    partial void OnMangaDexTagSearchQueryChanged(string value) => RebuildFilteredMangaDexTagChips();

    partial void OnMangaDexTagsErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasMangaDexTagsError));

    private void NotifyToolbarStateProperties()
    {
        OnPropertyChanged(nameof(ActiveLocalSearchQuery));
        OnPropertyChanged(nameof(HasActiveLocalSearchQuery));
        OnPropertyChanged(nameof(HasActiveToolbarFilters));
        OnPropertyChanged(nameof(ActiveSortLabel));
        OnPropertyChanged(nameof(IsLibrarySortTitleSelected));
        OnPropertyChanged(nameof(IsLibrarySortRecentlyAddedSelected));
        OnPropertyChanged(nameof(IsLibrarySortRecentlyReadSelected));
        OnPropertyChanged(nameof(IsPixivSortDefaultSelected));
        OnPropertyChanged(nameof(IsPixivSortTitleSelected));
        OnPropertyChanged(nameof(IsPixivSortRecentlyAddedSelected));
        OnPropertyChanged(nameof(IsMangaDexSortLatestSelected));
        OnPropertyChanged(nameof(IsMangaDexSortPopularSelected));
        OnPropertyChanged(nameof(IsMangaDexSortRatingSelected));
        OnPropertyChanged(nameof(IsMangaDexSortRelevanceSelected));
        OnPropertyChanged(nameof(IsMangaDexSortAddedSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortDateSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortTitleSelected));
        OnPropertyChanged(nameof(IsMangaDexSavedSortUnreadSelected));
        OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
        OnPropertyChanged(nameof(IsSortAscendingSelected));
        OnPropertyChanged(nameof(IsSortDescendingSelected));
    }

    public void CloseAllToolbarPopups()
    {
        IsFilterPopupOpen = false;
        IsViewPopupOpen = false;
        IsSortPopupOpen = false;
    }

    [RelayCommand]
    private void ClearActiveLocalSearch() => ActiveLocalSearchQuery = string.Empty;

    [RelayCommand]
    private void ToggleFilterPopup() => IsFilterPopupOpen = !IsFilterPopupOpen;

    [RelayCommand]
    private void ToggleViewPopup() => IsViewPopupOpen = !IsViewPopupOpen;

    [RelayCommand]
    private void ToggleSortPopup() => IsSortPopupOpen = !IsSortPopupOpen;

    [RelayCommand]
    private void SelectLargeView() => ApplyViewModeSelection(BrowseViewMode.Large);

    [RelayCommand]
    private void SelectSmallView() => ApplyViewModeSelection(BrowseViewMode.Small);

    [RelayCommand]
    private void SelectListView() => ApplyViewModeSelection(BrowseViewMode.List);

    private void ApplyViewModeSelection(BrowseViewMode mode)
    {
        IsViewPopupOpen = false;
        if (CurrentViewMode != mode)
        {
            CurrentViewMode = mode;
            _settingsService.Update(s => s with { BrowseViewMode = mode });
        }
    }

    [RelayCommand]
    private void SelectLibrarySortTitle() => ApplyLibrarySort(LibrarySortField.Title, GetActiveSortDirection());

    [RelayCommand]
    private void SelectLibrarySortRecentlyAdded() => ApplyLibrarySort(LibrarySortField.RecentlyAdded, GetActiveSortDirection());

    [RelayCommand]
    private void SelectLibrarySortRecentlyRead() => ApplyLibrarySort(LibrarySortField.RecentlyRead, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortDefault() => ApplyPixivSort(PixivSortField.Default, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortTitle() => ApplyPixivSort(PixivSortField.Title, GetActiveSortDirection());

    [RelayCommand]
    private void SelectPixivSortRecentlyAdded() => ApplyPixivSort(PixivSortField.RecentlyAdded, GetActiveSortDirection());

    [RelayCommand]
    private void SelectSortAscending() => ApplySortDirection(SortDirection.Ascending);

    [RelayCommand]
    private void SelectSortDescending() => ApplySortDirection(SortDirection.Descending);

    [RelayCommand]
    private void SelectMangaDexSortLatest() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.LatestUploaded);

    [RelayCommand]
    private void SelectMangaDexSortPopular() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.MostFollowed);

    [RelayCommand]
    private void SelectMangaDexSortRating() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.HighestRated);

    [RelayCommand]
    private void SelectMangaDexSortRelevance() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.Relevance);

    [RelayCommand]
    private void SelectMangaDexSortAdded() => ApplyMangaDexRemoteSort(MangaDexBrowseSortField.RecentlyAdded);

    [RelayCommand]
    private void SelectMangaDexSavedSortDate() => ApplyMangaDexSavedSort(MangaDexSavedSortField.SavedDate);

    [RelayCommand]
    private void SelectMangaDexSavedSortTitle() => ApplyMangaDexSavedSort(MangaDexSavedSortField.Title);

    [RelayCommand]
    private void SelectMangaDexSavedSortUnread() => ApplyMangaDexSavedSort(MangaDexSavedSortField.UnreadCount);

    private void ApplyMangaDexRemoteSort(MangaDexBrowseSortField field)
    {
        MangaDexSection.SetRemoteSort(field, MangaDexSection.ActiveSortDirection);
        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyMangaDexSavedSort(MangaDexSavedSortField field)
    {
        MangaDexSection.SetSavedSort(field, MangaDexSection.ActiveSortDirection);
        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyLibrarySort(LibrarySortField field, SortDirection direction)
    {
        if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.SetSort(field, direction);
        }
        else
        {
            LibrarySection.SetSort(field, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplyPixivSort(PixivSortField field, SortDirection direction)
    {
        if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.SetSort(field, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    private void ApplySortDirection(SortDirection direction)
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            mangaDex.SetSortDirection(direction);
        }
        else if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.SetSort(pixiv.ActiveSortField, direction);
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.SetSort(favorites.ActiveSortField, direction);
        }
        else
        {
            LibrarySection.SetSort(LibrarySection.ActiveSortField, direction);
        }

        NotifyToolbarStateProperties();
        IsSortPopupOpen = false;
    }

    [RelayCommand]
    private void ApplyToolbarFilters()
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            string? status = DraftMangaDexStatus?.Value;
            IReadOnlyList<string> ratings = MangaDexContentRatingToggles
                .Where(static t => t.IsSelected)
                .Select(static t => t.Value)
                .ToArray();

            if (ratings.Count == 0)
            {
                ratings = _settingsService.Current.MangaDexContentRatings;
            }

            if (mangaDex.IsSavedSelected)
            {
                mangaDex.ApplySavedFilters(status, ratings);
            }
            else
            {
                string? demographic = DraftMangaDexDemographic?.Value;
                MangaDexTag[] included = _allMangaDexTagChips
                    .Where(static c => c.IsIncluded)
                    .Select(static c => c.Tag)
                    .ToArray();
                MangaDexTag[] excluded = _allMangaDexTagChips
                    .Where(static c => c.IsExcluded)
                    .Select(static c => c.Tag)
                    .ToArray();
                mangaDex.ApplyRemoteFilters(status, demographic, ratings, included, excluded);
            }
        }
        else if (ActivePixivBrowseTarget is { } pixiv)
        {
            string? author = string.Equals(DraftFilterAuthor, AllPixivArtistsLabel, StringComparison.OrdinalIgnoreCase)
                ? null
                : DraftFilterAuthor;
            string? tag = string.Equals(DraftFilterTag, AllTagsLabel, StringComparison.OrdinalIgnoreCase)
                ? null
                : DraftFilterTag;

            pixiv.ApplyToolbarFilter(new PixivFilterCriteria(author, tag));
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.ApplyToolbarFilter(BuildLibraryFilterFromDraft());
        }
        else if (CurrentContent is LibraryViewModel library)
        {
            library.ApplyToolbarFilter(BuildLibraryFilterFromDraft());
        }

        NotifyToolbarStateProperties();
        IsFilterPopupOpen = false;
    }

    [RelayCommand]
    private void ResetToolbarFilters()
    {
        if (CurrentContent is MangaDexViewModel mangaDex)
        {
            mangaDex.ResetFilters();
            SyncMangaDexFilterDraftFromSection();
            NotifyToolbarStateProperties();
            return;
        }

        if (ActivePixivBrowseTarget is { } pixiv)
        {
            pixiv.ResetToolbarFilter();
            DraftFilterAuthor = AllPixivArtistsLabel;
            DraftFilterTag = AllTagsLabel;
        }
        else if (CurrentContent is FavoritesViewModel favorites)
        {
            favorites.ResetToolbarFilter();
            DraftFilterAuthor = AllLibraryAuthorsLabel;
            DraftFilterTag = AllTagsLabel;
            DraftFilterReadingStatus = ReadingStatusFilterOptions[0];
        }
        else if (CurrentContent is LibraryViewModel library)
        {
            library.ResetToolbarFilter();
            DraftFilterAuthor = AllLibraryAuthorsLabel;
            DraftFilterTag = AllTagsLabel;
            DraftFilterReadingStatus = ReadingStatusFilterOptions[0];
        }

        NotifyToolbarStateProperties();
    }

    private LibraryFilterCriteria BuildLibraryFilterFromDraft()
    {
        string? author = string.Equals(DraftFilterAuthor, AllLibraryAuthorsLabel, StringComparison.OrdinalIgnoreCase)
            ? null
            : DraftFilterAuthor;
        string? tag = string.Equals(DraftFilterTag, AllTagsLabel, StringComparison.OrdinalIgnoreCase)
            ? null
            : DraftFilterTag;
        ReadingStatusFilter status = DraftFilterReadingStatus?.Value ?? ReadingStatusFilter.All;
        return new LibraryFilterCriteria(author, tag, status);
    }

    private void RefreshFilterPopupDraftFromActiveSection()
    {
        if (CurrentContent is MangaDexViewModel)
        {
            SyncMangaDexFilterDraftFromSection();
            if (MangaDexSection.IsRemoteBrowseTab)
            {
                _ = EnsureMangaDexTagsLoadedAsync();
            }

            return;
        }

        if (ActivePixivBrowseTarget is { } pixiv)
        {
            IReadOnlyList<string> authors = pixiv.GetFilterAuthorOptions();
            IReadOnlyList<string> tags = pixiv.GetFilterTagOptions();
            PopulateFilterOptions(FilterAuthorOptions, AllPixivArtistsLabel, authors);
            PopulateFilterOptions(FilterTagOptions, AllTagsLabel, tags);

            PixivFilterCriteria applied = pixiv.ActiveToolbarFilter;
            DraftFilterAuthor = ResolveOption(FilterAuthorOptions, applied.Author, AllPixivArtistsLabel);
            DraftFilterTag = ResolveOption(FilterTagOptions, applied.Tag, AllTagsLabel);
            return;
        }

        IReadOnlyList<string> libAuthors = CurrentContent is FavoritesViewModel fav
            ? fav.GetFilterAuthorOptions()
            : LibrarySection.GetFilterAuthorOptions();
        IReadOnlyList<string> libTags = CurrentContent is FavoritesViewModel fav2
            ? fav2.GetFilterTagOptions()
            : LibrarySection.GetFilterTagOptions();
        LibraryFilterCriteria libApplied = CurrentContent is FavoritesViewModel fav3
            ? fav3.ActiveToolbarFilter
            : LibrarySection.ActiveToolbarFilter;

        PopulateFilterOptions(FilterAuthorOptions, AllLibraryAuthorsLabel, libAuthors);
        PopulateFilterOptions(FilterTagOptions, AllTagsLabel, libTags);

        DraftFilterAuthor = ResolveOption(FilterAuthorOptions, libApplied.Author, AllLibraryAuthorsLabel);
        DraftFilterTag = ResolveOption(FilterTagOptions, libApplied.Tag, AllTagsLabel);
        DraftFilterReadingStatus = ReadingStatusFilterOptions.FirstOrDefault(o => o.Value == libApplied.ReadingStatus)
            ?? ReadingStatusFilterOptions[0];
    }

    private static void PopulateFilterOptions(ObservableCollection<string> target, string allLabel, IReadOnlyList<string> values)
    {
        target.Clear();
        target.Add(allLabel);
        foreach (string value in values)
        {
            target.Add(value);
        }
    }

    private static string ResolveOption(ObservableCollection<string> options, string? selected, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(selected))
        {
            foreach (string option in options)
            {
                if (string.Equals(option, selected, StringComparison.OrdinalIgnoreCase))
                {
                    return option;
                }
            }
        }

        return fallback;
    }

    private LibrarySortField GetActiveLibrarySortField() =>
        CurrentContent is FavoritesViewModel favorites
            ? favorites.ActiveSortField
            : LibrarySection.ActiveSortField;

    private PixivSortField GetActivePixivSortField() =>
        ActivePixivBrowseTarget is { } pixiv
            ? pixiv.ActiveSortField
            : PixivSortField.Default;

    private SortDirection GetActiveSortDirection() => CurrentContent switch
    {
        MangaDexViewModel mangaDex => mangaDex.ActiveSortDirection,
        PixivViewModel pixiv => pixiv.ActiveToolbarTarget.ActiveSortDirection,
        FavoritesViewModel favorites => favorites.ActiveSortDirection,
        _ => LibrarySection.ActiveSortDirection
    };

    private void SyncMangaDexFilterDraftFromSection()
    {
        string statusValue = MangaDexSection.FilterStatus ?? "all";
        DraftMangaDexStatus = MangaDexStatusFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, statusValue, StringComparison.OrdinalIgnoreCase)) ?? MangaDexStatusFilterOptions[0];

        string demoValue = MangaDexSection.FilterDemographic ?? "all";
        DraftMangaDexDemographic = MangaDexDemographicFilterOptions.FirstOrDefault(o =>
            string.Equals(o.Value, demoValue, StringComparison.OrdinalIgnoreCase)) ?? MangaDexDemographicFilterOptions[0];

        var activeRatings = new HashSet<string>(MangaDexSection.EffectiveContentRatings, StringComparer.OrdinalIgnoreCase);
        foreach (MangaDexContentRatingToggleViewModel toggle in MangaDexContentRatingToggles)
        {
            toggle.IsSelected = activeRatings.Contains(toggle.Value);
        }

        var includedIds = new HashSet<string>(MangaDexSection.IncludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
        var excludedIds = new HashSet<string>(MangaDexSection.ExcludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
        foreach (MangaDexTagChipViewModel chip in _allMangaDexTagChips)
        {
            chip.State = includedIds.Contains(chip.Tag.Id)
                ? MangaDexTagFilterState.Include
                : excludedIds.Contains(chip.Tag.Id)
                    ? MangaDexTagFilterState.Exclude
                    : MangaDexTagFilterState.Neutral;
        }

        RebuildFilteredMangaDexTagChips();
    }

    private async Task EnsureMangaDexTagsLoadedAsync()
    {
        if (_mangaDexTagsLoaded || _isLoadingMangaDexTags || _disposed)
        {
            return;
        }

        _isLoadingMangaDexTags = true;
        IsLoadingMangaDexTagsUi = true;
        MangaDexTagsErrorMessage = null;

        try
        {
            IReadOnlyList<MangaDexTag> tags = await _mangaDexApiClient.GetTagsAsync().ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _allMangaDexTagChips.Clear();
            var includedIds = new HashSet<string>(MangaDexSection.IncludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);
            var excludedIds = new HashSet<string>(MangaDexSection.ExcludedTags.Select(static t => t.Id), StringComparer.OrdinalIgnoreCase);

            foreach (MangaDexTag tag in tags)
            {
                MangaDexTagFilterState initial = includedIds.Contains(tag.Id)
                    ? MangaDexTagFilterState.Include
                    : excludedIds.Contains(tag.Id)
                        ? MangaDexTagFilterState.Exclude
                        : MangaDexTagFilterState.Neutral;
                _allMangaDexTagChips.Add(new MangaDexTagChipViewModel(tag, initial));
            }

            _mangaDexTagsLoaded = true;
            RebuildFilteredMangaDexTagChips();
        }
        catch (Exception ex)
        {
            MangaDexTagsErrorMessage = $"Could not load tags: {ex.Message}";
        }
        finally
        {
            _isLoadingMangaDexTags = false;
            IsLoadingMangaDexTagsUi = false;
        }
    }

    private void RebuildFilteredMangaDexTagChips()
    {
        string search = MangaDexTagSearchQuery?.Trim() ?? string.Empty;
        FilteredMangaDexTagChips.Clear();

        foreach (MangaDexTagChipViewModel chip in _allMangaDexTagChips)
        {
            if (search.Length == 0 ||
                chip.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                !chip.IsNeutral)
            {
                FilteredMangaDexTagChips.Add(chip);
            }
        }

        OnPropertyChanged(nameof(HasMangaDexTagChips));
    }

    private void OnMangaDexFilterStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            NotifyToolbarStateProperties();
            OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
            if (IsFilterPopupOpen && IsMangaDexFilterContext)
            {
                SyncMangaDexFilterDraftFromSection();
            }
        });
    }

    private void OnActiveFilterOptionsChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (ReferenceEquals(sender, CurrentContent))
            {
                OnPropertyChanged(nameof(HasActiveToolbarFilters));
                if (IsFilterPopupOpen)
                {
                    RefreshFilterPopupDraftFromActiveSection();
                }
            }
        });
    }

    private void OnMangaDexSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MangaDexViewModel.ActiveTab)
            or nameof(MangaDexViewModel.IsUpdatesSelected)
            or nameof(MangaDexViewModel.IsRemoteBrowseTab)
            or nameof(MangaDexViewModel.IsSavedSelected))
        {
            OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
            OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
            OnPropertyChanged(nameof(IsLibraryOrPixivFilterContext));
            OnPropertyChanged(nameof(IsMangaDexFilterContext));
            OnPropertyChanged(nameof(IsMangaDexRemoteFilterContext));
            OnPropertyChanged(nameof(IsMangaDexSavedFilterContext));
            OnPropertyChanged(nameof(FilterPopupWidth));
            OnPropertyChanged(nameof(IsMangaDexRemoteSortContext));
            OnPropertyChanged(nameof(IsMangaDexSavedSortContext));
            NotifyToolbarStateProperties();
            if (!IsShowingBrowseToolbarDivider)
            {
                CloseAllToolbarPopups();
            }
        }
    }

    private void OnLibrarySectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.IsShowingFolderGrid)
            or nameof(LibraryViewModel.ShowEmptyLibraryState)
            or nameof(LibraryViewModel.ShowEmptyRootsState))
        {
            OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
            OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
            OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
            if (!IsShowingBrowseToolbarDivider)
            {
                CloseAllToolbarPopups();
            }
        }
    }

    [RelayCommand]
    public void SubmitPixivSearch()
    {
        string query = PixivSearchQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            return;
        }

        if (PixivUrlParser.TryParse(query, out PixivUrlTarget? parsed) && parsed is not null)
        {
            switch (parsed.Kind)
            {
                case PixivUrlKind.Artwork when parsed.NumericId is > 0:
                    OpenPixivArtworkDetail(null, parsed.NumericId.Value);
                    return;
                case PixivUrlKind.Artist when parsed.NumericId is > 0:
                    OpenPixivArtistProfile(parsed.NumericId.Value, null);
                    return;
                case PixivUrlKind.Tag when !string.IsNullOrWhiteSpace(parsed.TagName):
                    SearchPixivByTag(parsed.TagName);
                    return;
            }
        }

        NavigateToPixivSearch(query, PixivSearchScope.Tags);
    }

    [RelayCommand]
    private void ClearPixivSearch() => PixivSearchQuery = string.Empty;

    private void OpenPixivSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        SettingsSection.OpenCategory(SettingsCategory.OnlineSources);
        IsSettingsOpen = true;
    }

    [RelayCommand]
    public void SubmitMangaDexSearch()
    {
        string query = MangaDexSearchQuery?.Trim() ?? string.Empty;

        if (MangaDexUrlParser.TryParse(query, out MangaDexUrlTarget? target) && target is not null)
        {
            if (target.Kind == MangaDexUrlKind.Manga)
            {
                _ = OpenMangaDexByIdAsync(target.Id);
                return;
            }

            if (target.Kind == MangaDexUrlKind.Chapter)
            {
                _ = OpenMangaDexChapterByIdAsync(target.Id);
                return;
            }
        }

        if (!IsMangaDexTabActive)
        {
            SelectSection(NavSection.MangaDex);
        }

        MangaDexSection.SubmitSearch(query);
    }

    private async Task OpenMangaDexByIdAsync(string mangaId)
    {
        if (_disposed || IsInReaderMode)
        {
            return;
        }

        IsResolvingMangaDexUrl = true;
        try
        {
            MangaDexSection.ClearError();
            MangaDexManga manga = await _mangaDexApiClient.GetMangaDetailAsync(mangaId).ConfigureAwait(true);
            if (!_disposed && !IsInReaderMode)
            {
                ClearMangaDexDetailStack();
                OpenMangaDexDetail(manga, pushCurrentToHistory: false);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexByIdAsync", ex, $"MangaId={mangaId}");
            if (!IsMangaDexTabActive)
            {
                SelectSection(NavSection.MangaDex);
            }

            MangaDexSection.SetUrlError($"Could not open MangaDex title: {ex.Message}");
        }
        finally
        {
            IsResolvingMangaDexUrl = false;
        }
    }

    private async Task OpenMangaDexChapterByIdAsync(string chapterId)
    {
        if (_disposed || IsInReaderMode)
        {
            return;
        }

        IsResolvingMangaDexUrl = true;
        try
        {
            MangaDexSection.ClearError();
            MangaDexChapterMetadataResult result = await _mangaDexApiClient.GetChapterWithMangaAsync(chapterId).ConfigureAwait(true);
            if (_disposed || IsInReaderMode)
            {
                return;
            }

            MangaDexChapter chapter = result.Chapter;
            if (chapter.IsExternalOnly)
            {
                if (!string.IsNullOrWhiteSpace(chapter.ExternalUrl))
                {
                    if (!DesktopShellLauncher.TryOpenExternalUrl(chapter.ExternalUrl, "MainWindowViewModel.ResolveMangaDexChapterAsync"))
                    {
                        if (!IsMangaDexTabActive)
                        {
                            SelectSection(NavSection.MangaDex);
                        }

                        MangaDexSection.SetUrlError("This chapter is hosted externally and could not be opened automatically.");
                    }
                }
                else
                {
                    if (!IsMangaDexTabActive)
                    {
                        SelectSection(NavSection.MangaDex);
                    }

                    MangaDexSection.SetUrlError("This chapter is hosted externally and cannot be streamed in Miharu.");
                }

                return;
            }

            MangaDexManga manga = result.Manga ?? new MangaDexManga(
                Id: chapter.MangaId,
                Title: $"MangaDex #{chapter.MangaId[..Math.Min(8, chapter.MangaId.Length)]}",
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            AppSettings settings = _settingsService.Current;
            IReadOnlyList<MangaDexChapter> readableChapters;
            try
            {
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                string[] langs = [.. settings.MangaDexChapterLanguages];
                if (!string.IsNullOrWhiteSpace(chapter.TranslatedLanguage) &&
                    !langs.Contains(chapter.TranslatedLanguage, StringComparer.OrdinalIgnoreCase))
                {
                    langs = [.. langs, chapter.TranslatedLanguage];
                }

                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: manga.Id,
                        languages: langs,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(true);

                readableChapters = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    langs,
                    ascending: true);
            }
            catch
            {
                readableChapters = [];
            }

            if (readableChapters.Count == 0)
            {
                readableChapters = [chapter];
            }

            if (!readableChapters.Any(c => string.Equals(c.Id, chapter.Id, StringComparison.OrdinalIgnoreCase)))
            {
                readableChapters = [.. readableChapters.Append(chapter).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
            }

            MangaDexChapter target = readableChapters.First(c => string.Equals(c.Id, chapter.Id, StringComparison.OrdinalIgnoreCase));
            MangaDexReadingProgress? progress = await _mangaDexStorageRepository
                .GetChapterProgressAsync(manga.Id, target.Id)
                .ConfigureAwait(true);

            int startPage = progress is { IsCompleted: false, LastPageIndex: > 0 } && target.PageCount > 0
                ? Math.Clamp(progress.LastPageIndex, 0, target.PageCount - 1)
                : 0;

            await OpenMangaDexOnlineReaderInternalAsync(
                manga,
                readableChapters,
                target,
                initialPageIndex: startPage,
                returnToMangaDexDetail: false).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexChapterByIdAsync", ex, $"ChapterId={chapterId}");
            if (!IsMangaDexTabActive)
            {
                SelectSection(NavSection.MangaDex);
            }

            MangaDexSection.SetUrlError($"Could not open MangaDex chapter: {ex.Message}");
        }
        finally
        {
            IsResolvingMangaDexUrl = false;
        }
    }

    [RelayCommand]
    private void ClearMangaDexSearch() => MangaDexSearchQuery = string.Empty;

    private void OpenDownloaderSettings()
    {
        if (IsInReaderMode)
        {
            return;
        }

        CloseAllToolbarPopups();
        SettingsSection.OpenCategory(SettingsCategory.Downloader);
        IsSettingsOpen = true;
    }
}
