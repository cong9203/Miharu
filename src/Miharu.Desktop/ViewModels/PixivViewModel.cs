using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Theme;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Primary tabs hosted in the unified <see cref="PixivViewModel"/> shell (parity with <see cref="MangaDexBrowseTab"/>).
/// </summary>
public enum PixivBrowseTab
{
    Saved = 0,
    Following = 1,
    FavoriteTags = 2,
    Rankings = 3
}

/// <summary>
/// Unified Pixiv shell ViewModel composing <c>Saved</c>, <c>Following</c>, <c>Favorite Tags</c>,
/// <c>Rankings</c>, and inline <c>Search</c> under a single Sidebar navigation entry.
/// </summary>
public sealed partial class PixivViewModel : SectionViewModelBase, IDisposable
{
    private readonly ThemeService _themeService;
    private readonly Action _openSettings;
    private bool _disposed;

    [ObservableProperty]
    private PixivBrowseTab _activeTab = PixivBrowseTab.Saved;

    [ObservableProperty]
    private bool _isSearchActive;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public PixivViewModel(
        PixivSavedViewModel savedSection,
        PixivFollowingViewModel followingSection,
        PixivFavoriteTagsViewModel favoriteTagsSection,
        PixivRankingsViewModel rankingsSection,
        PixivSearchViewModel searchSection,
        ThemeService themeService,
        Action openSettings)
        : base(
            NavSection.Pixiv,
            "Pixiv",
            "Browse saved artworks, followed artists, favorite tags, rankings, and search.")
    {
        ArgumentNullException.ThrowIfNull(savedSection);
        ArgumentNullException.ThrowIfNull(followingSection);
        ArgumentNullException.ThrowIfNull(favoriteTagsSection);
        ArgumentNullException.ThrowIfNull(rankingsSection);
        ArgumentNullException.ThrowIfNull(searchSection);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(openSettings);

        SavedSection = savedSection;
        FollowingSection = followingSection;
        FavoriteTagsSection = favoriteTagsSection;
        RankingsSection = rankingsSection;
        SearchSection = searchSection;
        _themeService = themeService;
        _openSettings = openSettings;
        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;

        _themeService.ThemeChanged += OnThemeChanged;
        SavedSection.PropertyChanged += OnChildPropertyChanged;
        FollowingSection.PropertyChanged += OnChildPropertyChanged;
        FavoriteTagsSection.PropertyChanged += OnChildPropertyChanged;
        RankingsSection.PropertyChanged += OnChildPropertyChanged;
        SearchSection.PropertyChanged += OnChildPropertyChanged;
        SearchSection.ExitSearchRequested += OnExitSearchRequested;
    }

    public event EventHandler? ActiveContextChanged;

    public PixivSavedViewModel SavedSection { get; }
    public PixivFollowingViewModel FollowingSection { get; }
    public PixivFavoriteTagsViewModel FavoriteTagsSection { get; }
    public PixivRankingsViewModel RankingsSection { get; }
    public PixivSearchViewModel SearchSection { get; }

    public bool IsSavedSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.Saved;
    public bool IsFollowingSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.Following;
    public bool IsFavoriteTagsSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.FavoriteTags;
    public bool IsRankingsSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.Rankings;

    public bool IsSavedVisible => IsSavedSelected;
    public bool IsFollowingVisible => IsFollowingSelected;
    public bool IsFavoriteTagsVisible => IsFavoriteTagsSelected;
    public bool IsRankingsVisible => IsRankingsSelected;
    public bool IsSearchVisible => IsSearchActive;

    public IPixivBrowseToolbarTarget ActiveToolbarTarget => IsSearchActive
        ? SearchSection
        : ActiveTab switch
        {
            PixivBrowseTab.Following => FollowingSection,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection,
            PixivBrowseTab.Rankings => RankingsSection,
            _ => SavedSection
        };

    public bool ShowRefreshButton => !IsSearchActive || !string.IsNullOrWhiteSpace(SearchSection.ActiveQuery);

    public ICommand ActiveRefreshCommand => IsSearchActive
        ? SearchSection.RefreshCommand
        : ActiveTab switch
        {
            PixivBrowseTab.Following => FollowingSection.RefreshCommand,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.RefreshCommand,
            PixivBrowseTab.Rankings => RankingsSection.RefreshCommand,
            _ => SavedSection.RefreshCommand
        };

    public bool IsActiveTabLoading => IsSearchActive
        ? SearchSection.IsLoading
        : ActiveTab switch
        {
            PixivBrowseTab.Following => FollowingSection.IsLoading,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.IsLoading,
            PixivBrowseTab.Rankings => RankingsSection.IsLoading,
            _ => SavedSection.IsLoading
        };

    public bool HasActiveTabError => IsSearchActive
        ? SearchSection.HasError
        : ActiveTab switch
        {
            PixivBrowseTab.Following => FollowingSection.HasError,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.HasError,
            PixivBrowseTab.Rankings => RankingsSection.HasError,
            _ => SavedSection.HasError
        };

    public string BackLabel => IsSearchActive
        ? "Back to Search"
        : ActiveTab switch
        {
            PixivBrowseTab.Following => "Back to Following",
            PixivBrowseTab.FavoriteTags => "Back to Fav Tags",
            PixivBrowseTab.Rankings => "Back to Rankings",
            _ => "Back to Saved"
        };

    public void EnsureActiveTabLoaded()
    {
        if (IsSearchActive)
        {
            return;
        }

        ActivateCurrentTab();
    }

    public void SubmitSearch(string query, PixivSearchScope scope)
    {
        IsSearchActive = true;
        _ = SearchSection.ExecuteSearchAsync(query, scope);
        NotifyAllTabStates();
    }

    public void OpenTag(string tagName)
    {
        IsSearchActive = true;
        _ = SearchSection.ExecuteSearchAsync(tagName, PixivSearchScope.Tags);
        NotifyAllTabStates();
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);

    // Always exit search even when clicking the already-selected ActiveTab.
    [RelayCommand]
    private void SelectSavedTab() => SwitchToTab(PixivBrowseTab.Saved);

    [RelayCommand]
    private void SelectFollowingTab() => SwitchToTab(PixivBrowseTab.Following);

    [RelayCommand]
    private void SelectFavoriteTagsTab() => SwitchToTab(PixivBrowseTab.FavoriteTags);

    [RelayCommand]
    private void SelectRankingsTab() => SwitchToTab(PixivBrowseTab.Rankings);

    [RelayCommand]
    private void OpenSettings() => _openSettings();

    private void SwitchToTab(PixivBrowseTab tab)
    {
        bool wasSearchActive = IsSearchActive;
        bool tabChanged = ActiveTab != tab;

        IsSearchActive = false;
        ActiveTab = tab;

        if (wasSearchActive || tabChanged)
        {
            ActivateCurrentTab();
            NotifyAllTabStates();
        }
    }

    private void ActivateCurrentTab()
    {
        switch (ActiveTab)
        {
            case PixivBrowseTab.Saved:
                SavedSection.OnActivated();
                break;
            case PixivBrowseTab.Following:
                FollowingSection.OnActivated();
                break;
            case PixivBrowseTab.FavoriteTags:
                FavoriteTagsSection.OnActivated();
                break;
            case PixivBrowseTab.Rankings:
                RankingsSection.OnActivated();
                break;
        }
    }

    partial void OnActiveTabChanged(PixivBrowseTab value) => NotifyAllTabStates();

    partial void OnIsSearchActiveChanged(bool value) => NotifyAllTabStates();

    private void OnExitSearchRequested(object? sender, EventArgs e)
    {
        if (!IsSearchActive)
        {
            return;
        }

        IsSearchActive = false;
        ActivateCurrentTab();
        NotifyAllTabStates();
    }

    private void OnChildPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PixivSavedViewModel.IsLoading)
            or nameof(PixivSavedViewModel.HasError)
            or nameof(PixivSearchViewModel.ActiveQuery))
        {
            OnPropertyChanged(nameof(IsActiveTabLoading));
            OnPropertyChanged(nameof(HasActiveTabError));
            OnPropertyChanged(nameof(ShowRefreshButton));
        }
    }

    private void NotifyAllTabStates()
    {
        OnPropertyChanged(nameof(IsSavedSelected));
        OnPropertyChanged(nameof(IsFollowingSelected));
        OnPropertyChanged(nameof(IsFavoriteTagsSelected));
        OnPropertyChanged(nameof(IsRankingsSelected));
        OnPropertyChanged(nameof(IsSavedVisible));
        OnPropertyChanged(nameof(IsFollowingVisible));
        OnPropertyChanged(nameof(IsFavoriteTagsVisible));
        OnPropertyChanged(nameof(IsRankingsVisible));
        OnPropertyChanged(nameof(IsSearchVisible));
        OnPropertyChanged(nameof(ActiveToolbarTarget));
        OnPropertyChanged(nameof(ActiveRefreshCommand));
        OnPropertyChanged(nameof(IsActiveTabLoading));
        OnPropertyChanged(nameof(HasActiveTabError));
        OnPropertyChanged(nameof(ShowRefreshButton));
        OnPropertyChanged(nameof(BackLabel));
        ActiveContextChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        SavedSection.PropertyChanged -= OnChildPropertyChanged;
        FollowingSection.PropertyChanged -= OnChildPropertyChanged;
        FavoriteTagsSection.PropertyChanged -= OnChildPropertyChanged;
        RankingsSection.PropertyChanged -= OnChildPropertyChanged;
        SearchSection.PropertyChanged -= OnChildPropertyChanged;
        SearchSection.ExitSearchRequested -= OnExitSearchRequested;
    }
}
