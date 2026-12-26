using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Data-driven ViewModel for the Continue Reading shelf, displaying recently read chapters
/// with page-level progress and direct resume into the Immersive Reader.
/// </summary>
public sealed partial class ContinueReadingViewModel : SectionViewModelBase, IDisposable
{
    private readonly AsyncCoverImageLoader _coverLoader;
    private readonly ThemeService _themeService;
    private readonly Action _navigateToLibrary;
    private CancellationTokenSource? _coverLoadCts;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _itemCountLabel = "No reading history yet";

    public ContinueReadingViewModel(
        AsyncCoverImageLoader coverLoader,
        ThemeService themeService,
        Action navigateToLibrary)
        : base(
            NavSection.ContinueReading,
            "Continue Reading",
            "Pick up right where you left off.")
    {
        ArgumentNullException.ThrowIfNull(coverLoader);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(navigateToLibrary);

        _coverLoader = coverLoader;
        _themeService = themeService;
        _navigateToLibrary = navigateToLibrary;

        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;
        _themeService.ThemeChanged += OnThemeChanged;
    }

    /// <summary>
    /// Raised when the user clicks a Continue Reading card to resume in the Immersive Reader.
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

    public void Dispose()
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        CancelCoverLoads();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
            IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled);
    }

    private void CancelCoverLoads()
    {
        _coverLoadCts?.Cancel();
        _coverLoadCts?.Dispose();
        _coverLoadCts = null;
    }
}
