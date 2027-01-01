using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Pixiv;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Selectable app-local Favorite Tag pill with remove action.
/// </summary>
public sealed partial class PixivFavoriteTagChipViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public PixivFavoriteTagChipViewModel(
        string tagName,
        string? translatedName,
        IRelayCommand selectCommand,
        IRelayCommand removeCommand)
    {
        TagName = tagName;
        TranslatedName = translatedName;
        SelectCommand = selectCommand;
        RemoveCommand = removeCommand;
    }

    public string TagName { get; }
    public string? TranslatedName { get; }
    public string DisplayLabel => !string.IsNullOrWhiteSpace(TranslatedName) && !string.Equals(TranslatedName, TagName, StringComparison.OrdinalIgnoreCase)
        ? $"{TagName} · {TranslatedName}"
        : TagName;

    public IRelayCommand SelectCommand { get; }
    public IRelayCommand RemoveCommand { get; }
}

/// <summary>
/// ViewModel for Pixiv -> Favorite Tag (app-local SQLite tag list + Pixiv public AJAX Tag Info Card + All/R-18 artwork grid/list).
/// </summary>
public sealed partial class PixivFavoriteTagsViewModel : PixivBrowseViewModelBase
{
    private readonly List<PixivArtworkCardViewModel> _rawArtworks = [];

    [ObservableProperty]
    private string _newTagInput = string.Empty;

    [ObservableProperty]
    private string? _selectedTagName;

    [ObservableProperty]
    private PixivAgeFilter? _selectedAgeFilter;

    [ObservableProperty]
    private bool _isLoadingTagInfo;

    [ObservableProperty]
    private string? _tagTranslatedName;

    [ObservableProperty]
    private string? _tagDescription;

    [ObservableProperty]
    private string? _tagArtworkCountText;

    [ObservableProperty]
    private Bitmap? _tagCoverBitmap;

    public PixivFavoriteTagsViewModel(
        IPixivStorageRepository storage,
        IPixivApiClient apiClient,
        IPixivAuthService authService,
        PixivRemoteImageLoader imageLoader,
        ThemeService themeService,
        PixivDataSyncBus syncBus,
        Action<PixivArtwork?, long> openArtwork,
        Action<PixivArtwork?, long> readArtwork,
        Action openPixivSettings,
        BrowseViewMode initialViewMode = BrowseViewMode.Large)
        : base(
            "Favorite Tag",
            "Manage app-local favorite tags and browse matching Pixiv artworks.",
            apiClient,
            authService,
            storage,
            imageLoader,
            themeService,
            syncBus,
            openArtwork,
            readArtwork,
            openPixivSettings,
            initialViewMode)
    {
        SyncBus.FavoriteTagsChanged += OnFavoriteTagsChanged;
    }

    public event EventHandler? ToolbarFiltersChanged;

    public ObservableCollection<PixivFavoriteTagChipViewModel> FavoriteTags { get; } = [];
    public ObservableCollection<PixivArtworkCardViewModel> Artworks { get; } = [];

    public string SelectedRatingLabel => SelectedAgeFilter == PixivAgeFilter.R18 ? "R-18" : "All";

    public void SetRatingFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        PixivAgeFilter? next = string.Equals(label, "R-18", StringComparison.OrdinalIgnoreCase)
            ? PixivAgeFilter.R18
            : null;
        if (SelectedAgeFilter != next)
        {
            SelectedAgeFilter = next;
        }
    }

    public bool HasFavoriteTags => FavoriteTags.Count > 0;
    public bool HasSelectedTag => !string.IsNullOrWhiteSpace(SelectedTagName);
    public bool HasTagCover => TagCoverBitmap is not null;
    public bool HasTagTranslatedName => !string.IsNullOrWhiteSpace(TagTranslatedName);
    public bool HasTagDescription => !string.IsNullOrWhiteSpace(TagDescription);
    public bool HasTagArtworkCount => !string.IsNullOrWhiteSpace(TagArtworkCountText);
    public bool HasArtworks => Artworks.Count > 0;

    public bool IsAllSelected => SelectedAgeFilter is null;
    public bool IsR18Selected => SelectedAgeFilter == PixivAgeFilter.R18;

    public bool ShowEmptyTagsState => !HasFavoriteTags;
    public bool ShowFilteredEmptyState => HasSelectedTag && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count > 0 && !HasArtworks && HasActiveToolbarFilter;
    public bool ShowEmptyResultsState => HasSelectedTag && !IsLoading && !RequiresAuth && !HasError && _rawArtworks.Count == 0;

    public bool ShowGridSkeleton => IsLoading && !HasArtworks && IsGridView;
    public bool ShowListSkeleton => IsLoading && !HasArtworks && IsListView;

    partial void OnSelectedTagNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasSelectedTag));
        NotifyVisibilityProperties();
    }

    partial void OnSelectedAgeFilterChanged(PixivAgeFilter? value)
    {
        OnPropertyChanged(nameof(IsAllSelected));
        OnPropertyChanged(nameof(IsR18Selected));
        OnPropertyChanged(nameof(SelectedRatingLabel));
        ToolbarFiltersChanged?.Invoke(this, EventArgs.Empty);

        if (HasActivated && HasSelectedTag)
        {
            _ = LoadSelectedTagAsync();
        }
    }

    partial void OnTagCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasTagCover));
    partial void OnTagTranslatedNameChanged(string? value) => OnPropertyChanged(nameof(HasTagTranslatedName));
    partial void OnTagDescriptionChanged(string? value) => OnPropertyChanged(nameof(HasTagDescription));
    partial void OnTagArtworkCountTextChanged(string? value) => OnPropertyChanged(nameof(HasTagArtworkCount));

    public void OnActivated()
    {
        if (!HasActivated)
        {
            HasActivated = true;
            _ = ReloadTagsAsync();
        }
    }

    [RelayCommand]
    private void SelectAll() => SelectedAgeFilter = null;

    [RelayCommand]
    public async Task AddTagAsync()
    {
        string? normalized = PixivUrlParser.NormalizeTagInput(NewTagInput);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        NewTagInput = string.Empty;
        await Storage.AddFavoriteTagAsync(new PixivFavoriteTagRecord(normalized, null, DateTimeOffset.UtcNow)).ConfigureAwait(true);
        SelectedTagName = normalized;
        SyncBus.NotifyFavoriteTagsChanged();
    }

    [RelayCommand]
    private async Task RemoveTagAsync(string tagName)
    {
        await Storage.RemoveFavoriteTagAsync(tagName).ConfigureAwait(true);
        if (string.Equals(SelectedTagName, tagName, StringComparison.OrdinalIgnoreCase))
        {
            SelectedTagName = null;
        }

        SyncBus.NotifyFavoriteTagsChanged();
    }

    [RelayCommand]
    public Task RefreshAsync() => HasSelectedTag ? LoadSelectedTagAsync() : ReloadTagsAsync();

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (IsDisposed || IsLoading || IsLoadingMore || !CanLoadMore || string.IsNullOrWhiteSpace(NextUrl) || string.IsNullOrWhiteSpace(SelectedTagName))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            PixivArtworkPageResult page = await ApiClient
                .SearchArtworksAsync(SelectedTagName, PixivSearchScope.Tags, SelectedAgeFilter, NextUrl)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync().ConfigureAwait(true);
            var existingIds = _rawArtworks.Select(static a => a.ArtworkId).ToHashSet();
            int nextIndex = _rawArtworks.Count;
            bool directAppend = PixivBrowseCollectionHelper.CanTailAppendDirectly(ActiveToolbarFilter, ActiveSortField, ActiveSortDirection);

            foreach (PixivArtwork artwork in page.Artworks)
            {
                if (existingIds.Add(artwork.Id))
                {
                    PixivArtworkCardViewModel card = CreateArtworkCard(artwork, savedIds.Contains(artwork.Id), nextIndex++);
                    _rawArtworks.Add(card);
                    if (directAppend)
                    {
                        Artworks.Add(card);
                    }
                }
            }

            NextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);

            if (!directAppend)
            {
                ReprojectArtworks();
            }
            else
            {
                NotifyVisibilityProperties();
            }

            RaiseFilterOptionsChanged();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private async Task ReloadTagsAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        IReadOnlyList<PixivFavoriteTagRecord> records = await Storage.GetFavoriteTagsAsync().ConfigureAwait(true);
        if (IsDisposed)
        {
            return;
        }

        if (records.Count == 0)
        {
            FavoriteTags.Clear();
            SelectedTagName = null;
            _rawArtworks.Clear();
            Artworks.Clear();
            ClearTagInfo();
            OnPropertyChanged(nameof(HasFavoriteTags));
            OnPropertyChanged(nameof(ShowEmptyTagsState));
            NotifyVisibilityProperties();
            RaiseFilterOptionsChanged();
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedTagName) || !records.Any(r => string.Equals(r.TagName, SelectedTagName, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedTagName = records[0].TagName;
        }

        FavoriteTags.Clear();
        foreach (PixivFavoriteTagRecord record in records)
        {
            string tag = record.TagName;
            FavoriteTags.Add(new PixivFavoriteTagChipViewModel(
                tag,
                record.TranslatedName,
                new RelayCommand(() => SelectTag(tag)),
                new AsyncRelayCommand(() => RemoveTagAsync(tag)))
            {
                IsSelected = string.Equals(tag, SelectedTagName, StringComparison.OrdinalIgnoreCase)
            });
        }

        OnPropertyChanged(nameof(HasFavoriteTags));
        OnPropertyChanged(nameof(ShowEmptyTagsState));

        await LoadSelectedTagAsync().ConfigureAwait(true);
    }

    private void SelectTag(string tagName)
    {
        if (string.Equals(SelectedTagName, tagName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectedTagName = tagName;
        foreach (PixivFavoriteTagChipViewModel chip in FavoriteTags)
        {
            chip.IsSelected = string.Equals(chip.TagName, tagName, StringComparison.OrdinalIgnoreCase);
        }

        _ = LoadSelectedTagAsync();
    }

    private async Task LoadSelectedTagAsync()
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(SelectedTagName))
        {
            return;
        }

        string tagName = SelectedTagName;
        PixivAgeFilter? ageFilter = SelectedAgeFilter;

        CancellationTokenSource nextCts = ResetLoadCts();
        CancellationToken ct = nextCts.Token;

        IsLoading = true;
        IsLoadingTagInfo = true;
        ErrorMessage = null;
        RequiresAuth = false;
        NextUrl = null;
        CanLoadMore = false;
        ClearTagInfo();

        Task tagInfoTask = LoadTagInfoCoreAsync(tagName, ageFilter, ct);

        if (!AuthService.HasRefreshToken)
        {
            _rawArtworks.Clear();
            Artworks.Clear();
            NotifyVisibilityProperties();
            RaiseFilterOptionsChanged();
            RequiresAuth = true;
            IsLoading = false;
            await tagInfoTask.ConfigureAwait(true);
            return;
        }

        try
        {
            PixivArtworkPageResult page = await ApiClient
                .SearchArtworksAsync(tagName, PixivSearchScope.Tags, ageFilter, cancellationToken: ct)
                .ConfigureAwait(true);

            IReadOnlySet<long> savedIds = await Storage.GetSavedArtworkIdsAsync(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _rawArtworks.Clear();
            int orderIndex = 0;
            foreach (PixivArtwork artwork in page.Artworks)
            {
                _rawArtworks.Add(CreateArtworkCard(artwork, savedIds.Contains(artwork.Id), orderIndex++));
            }

            NextUrl = page.NextUrl;
            CanLoadMore = !string.IsNullOrWhiteSpace(NextUrl);
            ReprojectArtworks();
            RaiseFilterOptionsChanged();
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
        catch (PixivApiException ex)
        {
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                RequiresAuth = ex.IsAuthenticationRequired;
                ErrorMessage = ex.IsAuthenticationRequired ? null : ex.Message;
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("PixivFavoriteTagsViewModel.LoadSelectedTagAsync", ex);
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                ErrorMessage = $"Could not load tag artworks: {ex.Message}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                IsLoading = false;
                NotifyVisibilityProperties();
            }
        }

        await tagInfoTask.ConfigureAwait(true);
    }

    private async Task LoadTagInfoCoreAsync(string tagName, PixivAgeFilter? ageFilter, CancellationToken ct)
    {
        try
        {
            PixivTagInfo info = await ApiClient.GetTagInfoAsync(tagName, ageFilter, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            TagTranslatedName = !string.IsNullOrWhiteSpace(info.TranslatedName)
                && !string.Equals(info.TranslatedName, info.TagName, StringComparison.OrdinalIgnoreCase)
                ? info.TranslatedName
                : null;
            TagDescription = info.Description;
            TagArtworkCountText = info.TotalArtworkCount.HasValue
                ? $"{info.TotalArtworkCount.Value.ToString("N0", CultureInfo.InvariantCulture)} artworks"
                : null;

            if (!string.IsNullOrWhiteSpace(info.CoverImageUrl))
            {
                Bitmap? cover = await ImageLoader.LoadAsync(info.CoverImageUrl, ct).ConfigureAwait(true);
                if (!ct.IsCancellationRequested && !IsDisposed)
                {
                    TagCoverBitmap = cover;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Resilient fallback.
        }
        finally
        {
            if (!ct.IsCancellationRequested && !IsDisposed)
            {
                IsLoadingTagInfo = false;
            }
        }
    }

    protected override IEnumerable<PixivArtworkCardViewModel> EnumerateAllRawArtworks() => _rawArtworks;

    protected override IReadOnlyList<PixivArtworkCardViewModel> GetFilterSourceArtworks() => _rawArtworks;

    protected override void OnToolbarProjectionChanged() => ReprojectArtworks();

    private void ReprojectArtworks()
    {
        ProjectArtworks(_rawArtworks, Artworks);
        NotifyVisibilityProperties();
    }

    protected override void NotifyVisibilityProperties()
    {
        OnPropertyChanged(nameof(HasArtworks));
        OnPropertyChanged(nameof(ShowEmptyResultsState));
        OnPropertyChanged(nameof(ShowFilteredEmptyState));
        OnPropertyChanged(nameof(ShowGridSkeleton));
        OnPropertyChanged(nameof(ShowListSkeleton));
    }

    private void ClearTagInfo()
    {
        TagTranslatedName = null;
        TagDescription = null;
        TagArtworkCountText = null;
        TagCoverBitmap = null;
    }

    private void OnFavoriteTagsChanged(object? sender, EventArgs e)
    {
        if (HasActivated)
        {
            Dispatcher.UIThread.Post(() => _ = ReloadTagsAsync());
        }
    }

    protected override void OnAuthStateChangedCore()
    {
        if (HasActivated && HasSelectedTag)
        {
            Dispatcher.UIThread.Post(() => _ = LoadSelectedTagAsync());
        }
    }

    protected override void DisposeCore()
    {
        SyncBus.FavoriteTagsChanged -= OnFavoriteTagsChanged;
    }
}
