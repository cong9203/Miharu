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
    partial void OnCurrentContentChanged(ObservableObject value)
    {
        CloseAllToolbarPopups();
        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnIsInReaderModeChanged(bool value)
    {
        if (value)
        {
            CloseAllToolbarPopups();
        }

        NotifyContentVisibilityProperties();
        NotifyToolbarStateProperties();
    }

    partial void OnShowPixivInSidebarChanged(bool value) => OnPropertyChanged(nameof(IsOnlineSectionVisible));

    partial void OnShowMangaDexInSidebarChanged(bool value) => OnPropertyChanged(nameof(IsOnlineSectionVisible));

    private void NotifyContentVisibilityProperties()
    {
        OnPropertyChanged(nameof(IsShowingLibraryTopControls));
        OnPropertyChanged(nameof(IsShowingPixivTopControls));
        OnPropertyChanged(nameof(IsShowingMangaDexTopControls));
        OnPropertyChanged(nameof(IsShowingBrowseFilterAndSort));
        OnPropertyChanged(nameof(IsShowingBrowseViewSwitcher));
        OnPropertyChanged(nameof(IsShowingBrowseToolbarDivider));
        OnPropertyChanged(nameof(IsShowingBrowseToolbarRightControls));
        OnPropertyChanged(nameof(IsShowingPixivBrowseFeedDropdown));
        OnPropertyChanged(nameof(IsShowingPixivRatingDropdown));
        OnPropertyChanged(nameof(IsShowingReadingStatusFilter));
        OnPropertyChanged(nameof(IsLibraryOrPixivFilterContext));
        OnPropertyChanged(nameof(IsMangaDexFilterContext));
        OnPropertyChanged(nameof(IsMangaDexRemoteFilterContext));
        OnPropertyChanged(nameof(IsMangaDexSavedFilterContext));
        OnPropertyChanged(nameof(FilterPopupWidth));
        OnPropertyChanged(nameof(IsPixivSortContext));
        OnPropertyChanged(nameof(IsLibrarySortContext));
        OnPropertyChanged(nameof(IsMangaDexRemoteSortContext));
        OnPropertyChanged(nameof(IsMangaDexSavedSortContext));
        OnPropertyChanged(nameof(HasActiveMangaDexSearchQuery));
        OnPropertyChanged(nameof(IsViewingSeriesDetails));
        OnPropertyChanged(nameof(ActiveSeriesDetails));
        OnPropertyChanged(nameof(IsViewingPixivDetail));
        OnPropertyChanged(nameof(ActivePixivDetail));
        OnPropertyChanged(nameof(IsViewingMangaDexDetail));
        OnPropertyChanged(nameof(ActiveMangaDexDetail));
        OnPropertyChanged(nameof(IsLibraryTabActive));
        OnPropertyChanged(nameof(IsFavoritesTabActive));
        OnPropertyChanged(nameof(IsContinueReadingTabActive));
        OnPropertyChanged(nameof(IsPixivTabActive));
        OnPropertyChanged(nameof(IsDownloaderTabActive));
        OnPropertyChanged(nameof(IsMangaDexTabActive));
        OnPropertyChanged(nameof(IsMangaDexGroupActive));
        OnPropertyChanged(nameof(IsOnPixivBrowseSection));
        OnPropertyChanged(nameof(IsPixivGroupActive));
        OnPropertyChanged(nameof(IsTopCardVisible));
    }

    [RelayCommand]
    private void SelectPixiv() => SelectSection(NavSection.Pixiv);

    [RelayCommand]
    private void SelectMangaDex() => SelectSection(NavSection.MangaDex);

    [RelayCommand]
    private void SelectDownloader() => SelectSection(NavSection.Downloader);

    [RelayCommand]
    private void SelectSection(NavSection section)
    {
        if (section == NavSection.Settings)
        {
            OpenSettings();
            return;
        }

        if (IsInReaderMode)
        {
            _ = ExitReaderToSectionAsync(section);
            return;
        }

        IsSettingsOpen = false;
        LibrarySection.Batch.ExitSelectionMode();
        FavoritesSection.Batch.ExitSelectionMode();
        ActiveShelfId = null;
        LibrarySection.ClearShelfSelection();
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);

        SelectedSection = section;
        CurrentContent = _sections[section];
        UpdateNavSelection(section);
        if (section == NavSection.Pixiv)
        {
            PixivSection.EnsureActiveTabLoaded();
        }
        else if (section == NavSection.MangaDex)
        {
            MangaDexSection.EnsureLoaded();
        }
    }

    private void SelectCustomShelf(Shelf shelf)
    {
        if (IsInReaderMode)
        {
            _ = ExitReaderToShelfAsync(shelf);
            return;
        }

        IsSettingsOpen = false;
        _metadataFilterReturnSeries = null;
        LibrarySection.ClearMetadataFilterSilent();
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        ActiveShelfId = shelf.Id;
        LibrarySection.SelectShelf(shelf);
        SelectedSection = NavSection.Library;
        CurrentContent = LibrarySection;
        UpdateNavSelection(NavSection.Library);
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    private void OpenSeriesDetails(Series series, NavSection returnSection, string? backLabelOverride = null)
    {
        DisposeActiveSeriesDetails();

        _activeSeriesDetails = new SeriesDetailsViewModel(
            series,
            returnSection,
            _orchestrator,
            _coverLoader,
            _themeService,
            CloseSeriesDetails,
            OpenReaderFromSeriesDetails,
            OpenMetadataFilterFromSeriesDetails,
            backLabelOverride,
            () => _settingsService.Current.SyncMetadataToComicInfoXml);

        SelectedSection = returnSection;
        UpdateNavSelection(returnSection);
        _themeService.SetDynamicOverride(series.DominantColorHex);
        CurrentContent = _activeSeriesDetails;
    }

    private void OpenMetadataFilterFromSeriesDetails(MetadataFilter filter)
    {
        Series? originSeries = _activeSeriesDetails?.Series;
        NavSection originSection = _activeSeriesDetails?.ReturnSection ?? NavSection.Library;

        _metadataFilterReturnSeries = originSeries;
        _metadataFilterReturnSection = originSection;

        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        ActiveShelfId = null;
        LibrarySection.ApplyMetadataFilter(filter, ReturnFromMetadataFilter);
        SelectedSection = NavSection.Library;
        UpdateNavSelection(NavSection.Library);
        CurrentContent = LibrarySection;
    }

    private void ReturnFromMetadataFilter()
    {
        Series? originSeries = _metadataFilterReturnSeries;
        NavSection originSection = _metadataFilterReturnSection;
        _metadataFilterReturnSeries = null;

        if (originSeries is not null)
        {
            OpenSeriesDetails(originSeries, originSection);
        }
    }

    private void CloseSeriesDetails()
    {
        NavSection returnSection = _activeSeriesDetails?.ReturnSection ?? SelectedSection;
        DisposeActiveSeriesDetails();
        _themeService.SetDynamicOverride(null);

        SelectedSection = returnSection;
        UpdateNavSelection(returnSection);
        CurrentContent = _sections[returnSection];
    }

    private void NavigateToDownloaderFromToast()
    {
        CloseTransientOverlays();
        if (IsInReaderMode)
        {
            _ = ExitReaderToSectionAsync(NavSection.Downloader);
        }
        else
        {
            SelectSection(NavSection.Downloader);
        }
    }

    private void NavigateToPixivSearch(string query, PixivSearchScope scope)
    {
        IsSettingsOpen = false;
        DisposeActiveSeriesDetails();
        ClearPixivDetailStack();
        _themeService.SetDynamicOverride(null);

        SelectedSection = NavSection.Pixiv;
        CurrentContent = PixivSection;
        UpdateNavSelection(NavSection.Pixiv);
        PixivSection.SubmitSearch(query, scope);
    }

    private void SearchPixivByTag(string tagName)
    {
        PixivSearchQuery = tagName;
        NavigateToPixivSearch(tagName, PixivSearchScope.Tags);
    }

    private void OpenPixivArtworkDetail(PixivArtwork? artwork, long artworkId)
    {
        string backLabel = BuildPixivBackLabel();
        if (_activePixivDetail is not null)
        {
            _pixivDetailStack.Push(_activePixivDetail);
        }

        _themeService.SetDynamicOverride(null);
        var detailVm = new PixivArtworkDetailViewModel(
            initialArtwork: artwork,
            artworkId: artworkId,
            backLabel: backLabel,
            apiClient: _pixivApiClient,
            storage: _pixivStorage,
            imageLoader: _pixivImageLoader,
            themeService: _themeService,
            syncBus: _pixivSyncBus,
            navigateBack: NavigateBackFromPixivDetail,
            readOnline: OpenPixivOnlineReader,
            openArtistProfile: OpenPixivArtistProfile,
            searchByTag: SearchPixivByTag,
            openRelatedArtwork: OpenPixivArtworkDetail,
            openPixivSettings: OpenPixivSettings);

        _activePixivDetail = detailVm;
        CurrentContent = detailVm;
    }

    private void OpenPixivArtistProfile(long artistId, PixivArtistSummary? initialSummary)
    {
        string backLabel = BuildPixivBackLabel();
        if (_activePixivDetail is not null)
        {
            _pixivDetailStack.Push(_activePixivDetail);
        }

        _themeService.SetDynamicOverride(null);
        var profileVm = new PixivArtistProfileViewModel(
            artistId: artistId,
            initialSummary: initialSummary,
            backLabel: backLabel,
            apiClient: _pixivApiClient,
            storage: _pixivStorage,
            imageLoader: _pixivImageLoader,
            syncBus: _pixivSyncBus,
            navigateBack: NavigateBackFromPixivDetail,
            openArtwork: OpenPixivArtworkDetail,
            readArtwork: QuickReadPixivArtwork,
            openPixivSettings: OpenPixivSettings);

        _activePixivDetail = profileVm;
        CurrentContent = profileVm;
    }

    private void NavigateBackFromPixivDetail()
    {
        if (_activePixivDetail is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _activePixivDetail = null;

        if (_pixivDetailStack.Count > 0)
        {
            ObservableObject previous = _pixivDetailStack.Pop();
            _activePixivDetail = previous;
            if (previous is PixivArtworkDetailViewModel prevDetail && !string.IsNullOrWhiteSpace(prevDetail.DominantColorHex))
            {
                _themeService.SetDynamicOverride(prevDetail.DominantColorHex);
            }
            else
            {
                _themeService.SetDynamicOverride(null);
            }

            CurrentContent = previous;
            return;
        }

        _themeService.SetDynamicOverride(null);
        NavSection target = _sections.ContainsKey(SelectedSection) && SelectedSection != NavSection.Settings
            ? SelectedSection
            : NavSection.Pixiv;
        SelectedSection = target;
        UpdateNavSelection(target);
        CurrentContent = _sections[target];
    }

    private string BuildPixivBackLabel()
    {
        if (_activePixivDetail is PixivArtworkDetailViewModel)
        {
            return "Back to Artwork";
        }

        if (_activePixivDetail is PixivArtistProfileViewModel)
        {
            return "Back to Artist";
        }

        return SelectedSection == NavSection.Pixiv
            ? PixivSection.BackLabel
            : "Back";
    }

    private void ClearPixivDetailStack()
    {
        if (_activePixivDetail is IDisposable currentDisposable)
        {
            currentDisposable.Dispose();
        }

        _activePixivDetail = null;

        while (_pixivDetailStack.Count > 0)
        {
            if (_pixivDetailStack.Pop() is IDisposable stacked)
            {
                stacked.Dispose();
            }
        }
    }

    private void UpdateNavSelection(NavSection section)
    {
        foreach (NavItemViewModel item in PrimaryNavItems)
        {
            item.IsSelected = item.Section == NavSection.Library
                ? section == NavSection.Library && ActiveShelfId is null
                : item.Section == section;
        }

        foreach (ShelfNavItemViewModel shelf in CustomShelves)
        {
            shelf.IsSelected = section == NavSection.Library && ActiveShelfId == shelf.ShelfId;
        }

        SettingsNavItem.IsSelected = section == NavSection.Settings;
    }

    private void OpenMangaDexDetail(MangaDexManga manga, bool pushCurrentToHistory = false)
    {
        if (IsInReaderMode || _disposed)
        {
            return;
        }

        string backLabel = "MangaDex";
        if (pushCurrentToHistory && _activeMangaDexDetail is not null)
        {
            MangaDexManga previous = _activeMangaDexDetail.CurrentManga;
            _mangaDexDetailHistory.Push(previous);
            backLabel = previous.Title.Length > 28 ? previous.Title[..28] + "…" : previous.Title;
        }
        else if (!pushCurrentToHistory)
        {
            _mangaDexDetailHistory.Clear();
        }
        else if (_mangaDexDetailHistory.Count > 0)
        {
            string prevTitle = _mangaDexDetailHistory.Peek().Title;
            backLabel = prevTitle.Length > 28 ? prevTitle[..28] + "…" : prevTitle;
        }

        DisposeActiveMangaDexDetail();
        _themeService.SetDynamicOverride(null);

        _activeMangaDexDetail = new MangaDexDetailViewModel(
            initialManga: manga,
            backButtonLabel: backLabel,
            apiClient: _mangaDexApiClient,
            imageLoader: _mangaDexImageLoader,
            downloadBridge: _mangaDexDownloadBridge,
            storageRepository: _mangaDexStorageRepository,
            syncBus: _mangaDexSyncBus,
            settingsService: _settingsService,
            themeService: _themeService,
            goBack: NavigateBackFromMangaDexDetail,
            openChapterInReader: (m, chapters, target, startPage) =>
                _ = OpenMangaDexOnlineReaderInternalAsync(m, chapters, target, startPage, returnToMangaDexDetail: true),
            openRelatedManga: related => OpenMangaDexDetail(related, pushCurrentToHistory: true),
            filterByTag: FilterMangaDexByTag,
            filterByCreator: FilterMangaDexByCreator);

        CurrentContent = _activeMangaDexDetail;
    }

    private void FilterMangaDexByTag(MangaDexTag tag)
    {
        if (_disposed)
        {
            return;
        }

        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);
        MangaDexSearchQuery = string.Empty;
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
        MangaDexSection.ApplyTagFilter(tag);
    }

    private void FilterMangaDexByCreator(string creatorId, string creatorName, bool isArtist)
    {
        if (_disposed)
        {
            return;
        }

        ClearMangaDexDetailStack();
        _themeService.SetDynamicOverride(null);
        MangaDexSearchQuery = string.Empty;
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
        MangaDexSection.ApplyCreatorFilter(creatorId, creatorName, isArtist);
    }

    private async Task OpenMangaDexChapterFromUpdateAsync(MangaDexUpdateEntry entry)
    {
        if (IsInReaderMode || _disposed || entry.IsExternalOnly)
        {
            return;
        }

        try
        {
            AppSettings settings = _settingsService.Current;
            MangaDexSavedMangaRecord? saved = await _mangaDexStorageRepository
                .GetSavedMangaByIdAsync(entry.MangaId)
                .ConfigureAwait(true);

            MangaDexManga manga = saved?.ToMangaDexManga() ?? new MangaDexManga(
                Id: entry.MangaId,
                Title: entry.MangaTitle,
                Description: null,
                Author: null,
                Artist: null,
                Status: null,
                ContentRating: null,
                Year: null,
                CoverFileName: null,
                Tags: []);

            IReadOnlyList<MangaDexChapter> readableChapters;
            try
            {
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                MangaDexPagedResult<MangaDexChapter> feed = await _mangaDexApiClient
                    .GetMangaChaptersAsync(
                        mangaId: entry.MangaId,
                        languages: settings.MangaDexChapterLanguages,
                        contentRatings: settings.MangaDexContentRatings,
                        ascending: true,
                        limit: 200,
                        offset: 0,
                        cancellationToken: timeoutCts.Token)
                    .ConfigureAwait(true);

                readableChapters = MangaDexChapterDeduplicator.Deduplicate(
                    feed.Items.Where(static c => !c.IsExternalOnly),
                    settings.MangaDexChapterLanguages,
                    ascending: true);
            }
            catch
            {
                readableChapters = [];
            }

            MangaDexChapter clickedChapter = entry.ToMangaDexChapter();
            if (readableChapters.Count == 0)
            {
                readableChapters = [clickedChapter];
            }

            MangaDexChapter target = readableChapters.FirstOrDefault(
                c => string.Equals(c.Id, clickedChapter.Id, StringComparison.OrdinalIgnoreCase)) ?? clickedChapter;

            if (!readableChapters.Any(c => string.Equals(c.Id, target.Id, StringComparison.OrdinalIgnoreCase)))
            {
                readableChapters = [.. readableChapters.Append(target).OrderBy(static c => c.SortOrderNumber).ThenBy(static c => c.PublishAtUtc)];
            }

            MangaDexReadingProgress? existing = await _mangaDexStorageRepository
                .GetChapterProgressAsync(entry.MangaId, target.Id)
                .ConfigureAwait(true);

            int startPage = existing is { IsCompleted: false, LastPageIndex: > 0 } && target.PageCount > 0
                ? Math.Clamp(existing.LastPageIndex, 0, target.PageCount - 1)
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
            CrashLogger.LogException("MainWindowViewModel.OpenMangaDexChapterFromUpdateAsync", ex, $"ChapterId={entry.ChapterId}");
        }
    }

    private void NavigateBackFromMangaDexDetail()
    {
        if (_mangaDexDetailHistory.Count > 0)
        {
            MangaDexManga previous = _mangaDexDetailHistory.Pop();
            OpenMangaDexDetail(previous, pushCurrentToHistory: false);
            return;
        }

        DisposeActiveMangaDexDetail();
        _themeService.SetDynamicOverride(null);
        SelectedSection = NavSection.MangaDex;
        CurrentContent = MangaDexSection;
        UpdateNavSelection(NavSection.MangaDex);
    }

    private void ClearMangaDexDetailStack()
    {
        _mangaDexDetailHistory.Clear();
        DisposeActiveMangaDexDetail();
    }

    private void DisposeActiveMangaDexDetail()
    {
        _activeMangaDexDetail?.Dispose();
        _activeMangaDexDetail = null;
    }

    private void DisposeActiveSeriesDetails()
    {
        _activeSeriesDetails?.Dispose();
        _activeSeriesDetails = null;
    }
}
