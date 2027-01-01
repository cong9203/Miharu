using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Core.Sorting;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

public sealed partial class MangaDexDetailViewModel : ObservableObject, IDisposable
{
    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));
    partial void OnAuthorChanged(string? value)
    {
        OnPropertyChanged(nameof(HasAuthor));
        OnPropertyChanged(nameof(HasArtist));
        OnPropertyChanged(nameof(CanFilterByAuthor));
    }
    partial void OnArtistChanged(string? value)
    {
        OnPropertyChanged(nameof(HasArtist));
        OnPropertyChanged(nameof(CanFilterByArtist));
    }
    partial void OnAuthorIdChanged(string? value) => OnPropertyChanged(nameof(CanFilterByAuthor));
    partial void OnArtistIdChanged(string? value) => OnPropertyChanged(nameof(CanFilterByArtist));
    partial void OnRatingTextChanged(string? value) => OnPropertyChanged(nameof(HasRating));
    partial void OnFollowsTextChanged(string? value) => OnPropertyChanged(nameof(HasFollows));
    partial void OnCoversErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasCoversError));
        OnPropertyChanged(nameof(ShowEmptyCoversState));
    }
    partial void OnIsLoadingCoversChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyCoversState));
    partial void OnPreviewCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPreviewCoverBitmap));
    partial void OnYearLabelChanged(string? value) => OnPropertyChanged(nameof(HasYear));
    partial void OnDescriptionChanged(string? value)
    {
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(CanExpandSynopsis));
    }
    partial void OnIsSynopsisExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(SynopsisMaxLines));
        OnPropertyChanged(nameof(SynopsisToggleLabel));
    }
    partial void OnIsSavedChanged(bool value) => OnPropertyChanged(nameof(SaveButtonLabel));

    [RelayCommand]
    private void FilterByTag(MangaDexTag? tag)
    {
        if (tag is not null && !string.IsNullOrWhiteSpace(tag.Id))
        {
            _filterByTag(tag);
        }
    }

    [RelayCommand]
    private void FilterByAuthor()
    {
        if (CanFilterByAuthor && AuthorId is not null && Author is not null)
        {
            _filterByCreator(AuthorId, Author, false);
        }
    }

    [RelayCommand]
    private void FilterByArtist()
    {
        if (CanFilterByArtist && ArtistId is not null && Artist is not null)
        {
            _filterByCreator(ArtistId, Artist, true);
        }
    }

    [RelayCommand]
    private void OpenCoversModal()
    {
        IsCoversModalOpen = true;
        if (!_coversLoaded && !IsLoadingCovers)
        {
            _ = LoadCoversAsync();
        }
    }

    [RelayCommand]
    private void CloseCoversModal()
    {
        CloseCoverPreview();
        IsCoversModalOpen = false;
    }

    [RelayCommand]
    private Task RetryLoadCoversAsync() => LoadCoversAsync();

    [RelayCommand]
    private void CloseCoverPreview()
    {
        CancellationTokenSource? prev = Interlocked.Exchange(ref _previewCts, null);
        prev?.Cancel();
        prev?.Dispose();

        IsCoverPreviewOpen = false;
        IsLoadingPreviewCover = false;
        PreviewCoverTitle = string.Empty;
        ReplacePreviewBitmap(null);
    }

    [RelayCommand]
    private void ToggleSynopsis() => IsSynopsisExpanded = !IsSynopsisExpanded;

    [RelayCommand]
    private async Task ToggleSaveAsync()
    {
        if (_disposed || IsSaving)
        {
            return;
        }

        IsSaving = true;
        try
        {
            if (IsSaved)
            {
                await _storageRepository.UnsaveMangaAsync(_manga.Id).ConfigureAwait(true);
                IsSaved = false;
                IsAutoDownloadEnabled = false;
            }
            else
            {
                int unreadCount = _allLoadedChapters.Count > 0
                    ? MangaDexChapterDeduplicator.CountUnreadDeduplicatedChapters(
                        _allLoadedChapters,
                        _progressByChapterId,
                        _settingsService.Current.MangaDexChapterLanguages)
                    : 0;

                var record = MangaDexSavedMangaRecord.FromManga(
                    _manga,
                    savedAtUtc: DateTimeOffset.UtcNow,
                    unreadCount: unreadCount,
                    autoDownloadUpdates: false);
                await _storageRepository.SaveMangaAsync(record).ConfigureAwait(true);
                IsSaved = true;
                IsAutoDownloadEnabled = false;
            }

            _syncBus.NotifySavedMangaChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleSaveAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not update saved state: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task ToggleAutoDownloadAsync()
    {
        if (_disposed || !IsSaved || IsUpdatingAutoDownload)
        {
            return;
        }

        IsUpdatingAutoDownload = true;
        bool nextState = !IsAutoDownloadEnabled;
        try
        {
            await _storageRepository.SetMangaAutoDownloadAsync(_manga.Id, nextState).ConfigureAwait(true);
            IsAutoDownloadEnabled = nextState;
            _syncBus.NotifySavedMangaChanged(_manga.Id);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.ToggleAutoDownloadAsync", ex, $"MangaId={_manga.Id}");
            IsBatchFeedbackError = true;
            BatchFeedbackText = $"Could not update auto-download state: {ex.Message}";
        }
        finally
        {
            IsUpdatingAutoDownload = false;
        }
    }

    private async Task HydrateMangaDetailAsync()
    {
        try
        {
            MangaDexManga refreshed = await _apiClient.GetMangaDetailAsync(_manga.Id).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            _manga = refreshed;
            Title = refreshed.Title;
            Author = refreshed.Author;
            Artist = refreshed.Artist;
            AuthorId = refreshed.AuthorId;
            ArtistId = refreshed.ArtistId;
            StatusLabel = refreshed.StatusDisplayLabel;
            RatingLabel = refreshed.RatingDisplayLabel;
            IsAdultRating = refreshed.IsAdultRating;
            YearLabel = refreshed.Year?.ToString(CultureInfo.InvariantCulture);
            Description = refreshed.Description;
            SyncTags(refreshed.Tags);

            if (IsSaved)
            {
                await _storageRepository.SaveMangaAsync(
                    MangaDexSavedMangaRecord.FromManga(refreshed, DateTimeOffset.UtcNow)).ConfigureAwait(true);
            }
        }
        catch
        {
            // Cached/initial metadata remains visible cleanly offline.
        }
    }

    private async Task LoadStatisticsAsync()
    {
        try
        {
            MangaDexMangaStatistics? stats = await _apiClient.GetMangaStatisticsAsync(_manga.Id).ConfigureAwait(true);
            if (_disposed || stats is null)
            {
                return;
            }

            RatingText = stats.HasRating ? stats.FormatRating() : null;
            FollowsText = stats.Follows > 0 ? stats.FormatFollows() : null;
        }
        catch
        {
            // Offline or unavailable statistics degrade silently.
        }
    }

    private async Task LoadRelatedMangaAsync(IReadOnlyList<MangaDexRelatedMangaLink> links)
    {
        if (links.Count == 0 || _disposed)
        {
            return;
        }

        IsLoadingRelatedManga = true;
        try
        {
            var limitedLinks = links.Take(20).ToList();
            string[] ids = limitedLinks.Select(static l => l.MangaId).ToArray();
            var relTypeById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (MangaDexRelatedMangaLink link in limitedLinks)
            {
                relTypeById.TryAdd(link.MangaId, link.RelationshipType);
            }

            IReadOnlyList<MangaDexManga> fetched = await _apiClient
                .GetMangaByIdsAsync(ids, _settingsService.Current.MangaDexContentRatings)
                .ConfigureAwait(true);

            if (_disposed)
            {
                return;
            }

            RelatedMangaItems.Clear();
            foreach (MangaDexManga relManga in fetched)
            {
                string relType = relTypeById.TryGetValue(relManga.Id, out string? t) ? t : "related";
                var card = new MangaDexRelatedCardViewModel(
                    new MangaDexRelatedMangaItem(relManga, relType),
                    _imageLoader,
                    _openRelatedManga);
                RelatedMangaItems.Add(card);
            }

            OnPropertyChanged(nameof(HasRelatedManga));
            OnPropertyChanged(nameof(ShowRelatedTabToggle));
            OnPropertyChanged(nameof(RelatedTabLabel));
        }
        catch
        {
            // Offline or rate-limited related fetch degrades silently.
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingRelatedManga = false;
            }
        }
    }

    private async Task LoadCoversAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _coversCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        IsLoadingCovers = true;
        CoversErrorMessage = null;
        CoverItems.Clear();
        OnPropertyChanged(nameof(HasCoverItems));
        OnPropertyChanged(nameof(ShowEmptyCoversState));

        try
        {
            IReadOnlyList<MangaDexCoverArt> covers = await _apiClient
                .GetMangaCoversAsync(_manga.Id, limit: 100, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                return;
            }

            // Ensure natural sort order on Volume (Vol. 2 before Vol. 10) preserving locale.
            var sorted = covers
                .OrderBy(static c => string.IsNullOrWhiteSpace(c.Volume))
                .ThenBy(static c => c.Volume ?? string.Empty, NaturalStringComparer.OrdinalIgnoreCase)
                .ThenBy(static c => c.Locale ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (MangaDexCoverArt cover in sorted)
            {
                CoverItems.Add(new MangaDexCoverGalleryItemViewModel(
                    cover,
                    _imageLoader,
                    selected => _ = OpenCoverPreviewAsync(selected)));
            }

            _coversLoaded = true;
            OnPropertyChanged(nameof(HasCoverItems));
            OnPropertyChanged(nameof(ShowEmptyCoversState));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("MangaDexDetailViewModel.LoadCoversAsync", ex, $"MangaId={_manga.Id}");
            if (!ct.IsCancellationRequested && !_disposed)
            {
                CoversErrorMessage = $"Could not load volume covers: {ex.Message}";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLoadingCovers = false;
            }
        }
    }

    private async Task OpenCoverPreviewAsync(MangaDexCoverArt cover)
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prevCts = Interlocked.Exchange(ref _previewCts, nextCts);
        prevCts?.Cancel();
        prevCts?.Dispose();
        CancellationToken ct = nextCts.Token;

        ReplacePreviewBitmap(null);
        PreviewCoverTitle = cover.HasLocaleLabel()
            ? $"{cover.VolumeLabel} ({cover.LocaleDisplayLabel})"
            : cover.VolumeLabel;
        IsCoverPreviewOpen = true;
        IsLoadingPreviewCover = true;

        try
        {
            string? url = cover.OriginalUrl ?? cover.MediumUrl ?? cover.ThumbnailUrl;
            Bitmap? decoded = await _imageLoader
                .LoadPreviewBitmapAsync(url, maxDimension: 1600, ct)
                .ConfigureAwait(true);

            if (ct.IsCancellationRequested || _disposed)
            {
                decoded?.Dispose();
                return;
            }

            ReplacePreviewBitmap(decoded);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoadingPreviewCover = false;
            }
        }
    }

    private void ReplacePreviewBitmap(Bitmap? next)
    {
        Bitmap? previous = PreviewCoverBitmap;
        PreviewCoverBitmap = next;
        if (previous is not null && !ReferenceEquals(previous, next))
        {
            previous.Dispose();
        }
    }

    private async Task LoadCoverWithAdaptiveTintAsync(string? coverUrl)
    {
        if (string.IsNullOrWhiteSpace(coverUrl) || _disposed)
        {
            return;
        }

        (Bitmap? bitmap, string? dominantHex) = await _imageLoader
            .LoadWithDominantColorAsync(coverUrl)
            .ConfigureAwait(false);

        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (bitmap is not null)
            {
                CoverBitmap = bitmap;
            }

            if (!string.IsNullOrWhiteSpace(dominantHex))
            {
                _themeService.SetDynamicOverride(dominantHex);
            }
        });
    }

    private void SyncTags(IReadOnlyList<MangaDexTag> tags)
    {
        Tags.Clear();
        foreach (MangaDexTag tag in tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.Name))
            {
                Tags.Add(tag);
            }
        }

        OnPropertyChanged(nameof(HasTags));
    }
}

file static class MangaDexCoverArtExtensions
{
    public static bool HasLocaleLabel(this MangaDexCoverArt cover) =>
        !string.IsNullOrWhiteSpace(cover.Locale);
}
