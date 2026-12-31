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
    Browse = 0,
    Saved = 1,
    Following = 2,
    FavoriteTags = 3
}

/// <summary>
/// Unified Pixiv shell ViewModel composing <c>Browse</c> (Recommended / Rankings + unified Search),
/// <c>Saved</c>, <c>Following</c>, and <c>Favorite Tags</c> under a single Sidebar navigation entry.
/// </summary>
public sealed partial class PixivViewModel : SectionViewModelBase, IDisposable
{
    private readonly ThemeService _themeService;
    private readonly Action _openSettings;
    private bool _disposed;

    [ObservableProperty]
    private PixivBrowseTab _activeTab = PixivBrowseTab.Browse;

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

    public bool IsBrowseSelected => ActiveTab == PixivBrowseTab.Browse;
    public bool IsSavedSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.Saved;
    public bool IsFollowingSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.Following;
    public bool IsFavoriteTagsSelected => !IsSearchActive && ActiveTab == PixivBrowseTab.FavoriteTags;

    public bool IsBrowseVisible => !IsSearchActive && ActiveTab == PixivBrowseTab.Browse;
    public bool IsSavedVisible => IsSavedSelected;
    public bool IsFollowingVisible => IsFollowingSelected;
    public bool IsFavoriteTagsVisible => IsFavoriteTagsSelected;
    public bool IsSearchVisible => IsSearchActive && ActiveTab == PixivBrowseTab.Browse;

    public IPixivBrowseToolbarTarget ActiveToolbarTarget => IsSearchActive
        ? SearchSection
        : ActiveTab switch
        {
            PixivBrowseTab.Saved => SavedSection,
            PixivBrowseTab.Following => FollowingSection,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection,
            _ => RankingsSection
        };

    public bool ShowRefreshButton => !IsSearchActive || !string.IsNullOrWhiteSpace(SearchSection.ActiveQuery);

    public ICommand ActiveRefreshCommand => IsSearchActive
        ? SearchSection.RefreshCommand
        : ActiveTab switch
        {
            PixivBrowseTab.Saved => SavedSection.RefreshCommand,
            PixivBrowseTab.Following => FollowingSection.RefreshCommand,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.RefreshCommand,
            _ => RankingsSection.RefreshCommand
        };

    public bool IsActiveTabLoading => IsSearchActive
        ? SearchSection.IsLoading
        : ActiveTab switch
        {
            PixivBrowseTab.Saved => SavedSection.IsLoading,
            PixivBrowseTab.Following => FollowingSection.IsLoading,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.IsLoading,
            _ => RankingsSection.IsLoading
        };

    public bool HasActiveTabError => IsSearchActive
        ? SearchSection.HasError
        : ActiveTab switch
        {
            PixivBrowseTab.Saved => SavedSection.HasError,
            PixivBrowseTab.Following => FollowingSection.HasError,
            PixivBrowseTab.FavoriteTags => FavoriteTagsSection.HasError,
            _ => RankingsSection.HasError
        };

    public string BackLabel => IsSearchActive
        ? "Back to Search"
        : ActiveTab switch
        {
            PixivBrowseTab.Saved => "Back to Saved",
            PixivBrowseTab.Following => "Back to Following",
            PixivBrowseTab.FavoriteTags => "Back to Fav Tags",
            _ => "Back to Browse"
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
        ActiveTab = PixivBrowseTab.Browse;
        IsSearchActive = true;
        _ = SearchSection.ExecuteSearchAsync(query, scope);
        NotifyAllTabStates();
    }

    public void OpenTag(string tagName)
    {
        ActiveTab = PixivBrowseTab.Browse;
        IsSearchActive = true;
        _ = SearchSection.ExecuteSearchAsync(tagName, PixivSearchScope.Tags);
        NotifyAllTabStates();
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);

    // Always exit search even when clicking the already-selected ActiveTab.
    [RelayCommand]
    private void SelectBrowseTab() => SwitchToTab(PixivBrowseTab.Browse);

    [RelayCommand]
    private void SelectSavedTab() => SwitchToTab(PixivBrowseTab.Saved);

    [RelayCommand]
    private void SelectFollowingTab() => SwitchToTab(PixivBrowseTab.Following);

    [RelayCommand]
    private void SelectFavoriteTagsTab() => SwitchToTab(PixivBrowseTab.FavoriteTags);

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
            case PixivBrowseTab.Browse:
                RankingsSection.OnActivated();
                break;
            case PixivBrowseTab.Saved:
                SavedSection.OnActivated();
                break;
            case PixivBrowseTab.Following:
                FollowingSection.OnActivated();
                break;
            case PixivBrowseTab.FavoriteTags:
                FavoriteTagsSection.OnActivated();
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
        OnPropertyChanged(nameof(IsBrowseSelected));
        OnPropertyChanged(nameof(IsSavedSelected));
        OnPropertyChanged(nameof(IsFollowingSelected));
        OnPropertyChanged(nameof(IsFavoriteTagsSelected));
        OnPropertyChanged(nameof(IsBrowseVisible));
        OnPropertyChanged(nameof(IsSavedVisible));
        OnPropertyChanged(nameof(IsFollowingVisible));
        OnPropertyChanged(nameof(IsFavoriteTagsVisible));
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
