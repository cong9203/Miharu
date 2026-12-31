using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Downloads;
using Miharu.Core.MangaDex;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Downloads;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Status filter options displayed in the <see cref="DownloaderViewModel"/> filter bar.
/// </summary>
public enum DownloadQueueFilter
{
    All = 0,
    Active = 1,
    Completed = 2,
    Failed = 3
}

/// <summary>
/// Source filter options displayed in the <see cref="DownloaderViewModel"/> filter bar.
/// </summary>
public enum DownloadSourceFilter
{
    All = 0,
    Pixiv = 1,
    MangaDex = 2,
    Hitomi = 3,
    Other = 4
}

/// <summary>
/// ViewModel for the full-frame <c>DownloaderView</c> managing URL submission, virtualized job cards,
/// queue filters, batch actions, <c>gallery-dl.exe</c> missing prompts, Windows Explorer selection,
/// and mandatory <c>ConfirmDialog</c> modals before canceling or removing items.
/// </summary>
public sealed partial class DownloaderViewModel : SectionViewModelBase, IDisposable
{
    private readonly DownloadQueueService _queueService;
    private readonly IGalleryDlToolManager _galleryDlManager;
    private readonly IMangaDexApiClient _mangaDexApiClient;
    private readonly MangaDexDownloadBridge _mangaDexDownloadBridge;
    private readonly AppSettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly Action _openDownloaderSettings;

    private readonly Dictionary<Guid, DownloadJobItemViewModel> _itemById = new();
    private readonly List<DownloadJobItemViewModel> _allItems = [];
    private Func<bool, Task>? _pendingConfirmationAction;
    private bool _disposed;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    [ObservableProperty]
    private string _urlInput = string.Empty;

    [ObservableProperty]
    private DownloadQueueFilter _activeFilter = DownloadQueueFilter.All;

    [ObservableProperty]
    private DownloadSourceFilter _activeSourceFilter = DownloadSourceFilter.All;

    [ObservableProperty]
    private int _selectedStatusFilterIndex;

    [ObservableProperty]
    private int _selectedSourceFilterIndex;

    [ObservableProperty]
    private string _statusSummaryText = "Queue is empty";

    [ObservableProperty]
    private bool _showGalleryDlMissingBanner;

    [ObservableProperty]
    private string _galleryDlBannerMessage = "gallery-dl.exe is required for Hitomi.la and other supported sites. Install it in Settings -> Downloader.";

    [ObservableProperty]
    private string? _inputFeedbackText;

    [ObservableProperty]
    private bool _isInputFeedbackError;

    // Mandatory ConfirmDialog state
    [ObservableProperty]
    private bool _isConfirmationOpen;

    [ObservableProperty]
    private bool _isConfirmationDestructive;

    [ObservableProperty]
    private string _confirmationTitle = string.Empty;

    [ObservableProperty]
    private string _confirmationMessage = string.Empty;

    [ObservableProperty]
    private string _confirmationConfirmLabel = "Confirm";

    [ObservableProperty]
    private bool _showDeleteCompletedFilesOption;

    [ObservableProperty]
    private bool _deleteCompletedFilesFromDisk;

    public DownloaderViewModel(
        DownloadQueueService queueService,
        IGalleryDlToolManager galleryDlManager,
        IMangaDexApiClient mangaDexApiClient,
        MangaDexDownloadBridge mangaDexDownloadBridge,
        AppSettingsService settingsService,
        ThemeService themeService,
        Action openDownloaderSettings)
        : base(
            NavSection.Downloader,
            "Downloader",
            "Download manga and artworks from Pixiv, MangaDex, Hitomi.la, and gallery-dl.")
    {
        ArgumentNullException.ThrowIfNull(queueService);
        ArgumentNullException.ThrowIfNull(galleryDlManager);
        ArgumentNullException.ThrowIfNull(mangaDexApiClient);
        ArgumentNullException.ThrowIfNull(mangaDexDownloadBridge);
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(openDownloaderSettings);

        _queueService = queueService;
        _galleryDlManager = galleryDlManager;
        _mangaDexApiClient = mangaDexApiClient;
        _mangaDexDownloadBridge = mangaDexDownloadBridge;
        _settingsService = settingsService;
        _themeService = themeService;
        _openDownloaderSettings = openDownloaderSettings;

        _isGlassTransparencyEnabled = themeService.IsGlassTransparencyEnabled;

        _themeService.ThemeChanged += OnThemeChanged;
        _queueService.JobUpdated += OnQueueJobUpdated;
        _queueService.JobsChanged += OnQueueJobsChanged;
    }

    public ObservableCollection<DownloadJobItemViewModel> VisibleJobs { get; } = [];

    public IReadOnlyList<string> StatusFilterOptions { get; } =
        ["All Statuses", "Active", "Completed", "Failed"];

    public IReadOnlyList<string> SourceFilterOptions { get; } =
        ["All Sources", "Pixiv", "MangaDex", "Hitomi.la", "Other"];

    public bool HasUrlInput => !string.IsNullOrWhiteSpace(UrlInput);
    public bool HasInputFeedback => !string.IsNullOrWhiteSpace(InputFeedbackText);
    public bool HasActiveFilters => ActiveFilter != DownloadQueueFilter.All || ActiveSourceFilter != DownloadSourceFilter.All;
    public bool HasAnyJobs => _allItems.Count > 0;
    public bool HasVisibleJobs => VisibleJobs.Count > 0;
    public bool ShowEmptyQueueState => !HasAnyJobs;
    public bool ShowEmptyFilterState => HasAnyJobs && !HasVisibleJobs;

    public bool IsFilterAllSelected => ActiveFilter == DownloadQueueFilter.All;
    public bool IsFilterActiveSelected => ActiveFilter == DownloadQueueFilter.Active;
    public bool IsFilterCompletedSelected => ActiveFilter == DownloadQueueFilter.Completed;
    public bool IsFilterFailedSelected => ActiveFilter == DownloadQueueFilter.Failed;

    public bool CanPauseAll => _allItems.Any(static i => i.CanPause);
    public bool CanResumeAll => _allItems.Any(static i => i.CanResume);
    public bool CanClearCompleted => _allItems.Any(static i => i.IsCompleted);

    public int ActiveCount => _allItems.Count(static i => i.IsQueued || i.IsDownloading || i.IsPackaging);

    public void RefreshFromQueue()
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlyList<DownloadJob> snapshot = _queueService.GetJobsSnapshot();
        var liveIds = new HashSet<Guid>(snapshot.Count);

        foreach (DownloadJob job in snapshot)
        {
            liveIds.Add(job.Id);
            double speed = _queueService.GetLiveSpeed(job.Id);

            if (_itemById.TryGetValue(job.Id, out DownloadJobItemViewModel? existing))
            {
                existing.ApplyUpdate(job, speed);
            }
            else
            {
                var item = new DownloadJobItemViewModel(
                    job: job,
                    initialSpeedBytesPerSecond: speed,
                    pauseAction: PauseItemAsync,
                    resumeAction: ResumeItemAsync,
                    retryAction: RetryItemAsync,
                    moveToTopAction: MoveItemToTopAsync,
                    openFolderAction: OpenItemFolder,
                    requestCancelOrRemoveAction: RequestCancelOrRemoveItem);

                _itemById[job.Id] = item;
                _allItems.Add(item);
            }
        }

        // Remove deleted items and dispose their cached Bitmaps cleanly.
        for (int i = _allItems.Count - 1; i >= 0; i--)
        {
            DownloadJobItemViewModel item = _allItems[i];
            if (!liveIds.Contains(item.JobId))
            {
                _allItems.RemoveAt(i);
                _itemById.Remove(item.JobId);
                item.Dispose();
            }
        }

        // Order: active (Downloading/Packaging) -> pending (Queued/Paused by QueuePriority DESC, CreatedAtUtc ASC) -> finished (newest first).
        _allItems.Sort(static (a, b) =>
        {
            int groupCmp = GetDisplaySortGroup(a.Status).CompareTo(GetDisplaySortGroup(b.Status));
            if (groupCmp != 0)
            {
                return groupCmp;
            }

            if (GetDisplaySortGroup(a.Status) < 2)
            {
                int priorityCmp = b.QueuePriority.CompareTo(a.QueuePriority);
                if (priorityCmp != 0)
                {
                    return priorityCmp;
                }

                return a.CreatedAtUtc.CompareTo(b.CreatedAtUtc);
            }

            return b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
        });

        if (_galleryDlManager.IsInstalled && ShowGalleryDlMissingBanner)
        {
            ShowGalleryDlMissingBanner = false;
        }

        RebuildVisibleJobs();
        UpdateSummaryAndFlags();
    }

    partial void OnUrlInputChanged(string value)
    {
        OnPropertyChanged(nameof(HasUrlInput));
        if (!string.IsNullOrWhiteSpace(value) && HasInputFeedback)
        {
            InputFeedbackText = null;
            IsInputFeedbackError = false;
        }
    }

    partial void OnInputFeedbackTextChanged(string? value) => OnPropertyChanged(nameof(HasInputFeedback));

    partial void OnActiveFilterChanged(DownloadQueueFilter value)
    {
        int expectedIndex = (int)value;
        if (SelectedStatusFilterIndex != expectedIndex)
        {
            SelectedStatusFilterIndex = expectedIndex;
        }

        OnPropertyChanged(nameof(IsFilterAllSelected));
        OnPropertyChanged(nameof(IsFilterActiveSelected));
        OnPropertyChanged(nameof(IsFilterCompletedSelected));
        OnPropertyChanged(nameof(IsFilterFailedSelected));
        OnPropertyChanged(nameof(HasActiveFilters));
        RebuildVisibleJobs();
        UpdateSummaryAndFlags();
    }

    partial void OnActiveSourceFilterChanged(DownloadSourceFilter value)
    {
        int expectedIndex = (int)value;
        if (SelectedSourceFilterIndex != expectedIndex)
        {
            SelectedSourceFilterIndex = expectedIndex;
        }

        OnPropertyChanged(nameof(HasActiveFilters));
        RebuildVisibleJobs();
        UpdateSummaryAndFlags();
    }

    partial void OnSelectedStatusFilterIndexChanged(int value)
    {
        if (value >= 0 && value <= (int)DownloadQueueFilter.Failed)
        {
            ActiveFilter = (DownloadQueueFilter)value;
        }
    }

    partial void OnSelectedSourceFilterIndexChanged(int value)
    {
        if (value >= 0 && value <= (int)DownloadSourceFilter.Other)
        {
            ActiveSourceFilter = (DownloadSourceFilter)value;
        }
    }

    [RelayCommand]
    private void ResetFilters()
    {
        ActiveFilter = DownloadQueueFilter.All;
        ActiveSourceFilter = DownloadSourceFilter.All;
    }

    [RelayCommand]
    private void SelectFilterAll() => ActiveFilter = DownloadQueueFilter.All;

    [RelayCommand]
    private void SelectFilterActive() => ActiveFilter = DownloadQueueFilter.Active;

    [RelayCommand]
    private void SelectFilterCompleted() => ActiveFilter = DownloadQueueFilter.Completed;

    [RelayCommand]
    private void SelectFilterFailed() => ActiveFilter = DownloadQueueFilter.Failed;

    [RelayCommand]
    private void ClearUrlInput() => UrlInput = string.Empty;

    [RelayCommand]
    private void OpenDownloaderSettings() => _openDownloaderSettings();

    [RelayCommand]
    private void DismissGalleryDlBanner() => ShowGalleryDlMissingBanner = false;

    /// <summary>
    /// Enqueues external HTTP/HTTPS URLs submitted via drag-and-drop or CLI/IPC activation.
    /// </summary>
    public Task EnqueueExternalUrlsAsync(IReadOnlyList<string> rawUrls)
    {
        if (rawUrls is null || rawUrls.Count == 0)
        {
            return Task.CompletedTask;
        }

        return EnqueueCandidatesAsync(rawUrls, clearInputOnSuccess: false);
    }

    [RelayCommand]
    private Task AddUrlsAsync()
    {
        IReadOnlyList<string> candidates = DownloadUrlClassifier.ExtractCandidateUrls(UrlInput);
        if (candidates.Count == 0)
        {
            SetFeedback("Paste one or more Pixiv, MangaDex, Hitomi.la, or gallery-dl URLs first.", isError: true);
            return Task.CompletedTask;
        }

        return EnqueueCandidatesAsync(candidates, clearInputOnSuccess: true);
    }

    private async Task EnqueueCandidatesAsync(IReadOnlyList<string> candidates, bool clearInputOnSuccess)
    {
        int addedCount = 0;
        int duplicateCount = 0;
        int invalidCount = 0;
        int blockedMissingGalleryDlCount = 0;
        int emptyMangaDexTitleCount = 0;

        foreach (string candidate in candidates)
        {
            if (!DownloadUrlClassifier.TryClassify(candidate, out ClassifiedDownloadUrl? classified) || classified is null)
            {
                invalidCount++;
                continue;
            }

            if (classified.SourceKind is DownloadSourceKind.Hitomi or DownloadSourceKind.GalleryDl &&
                !_galleryDlManager.IsInstalled)
            {
                ShowGalleryDlMissingBanner = true;
                blockedMissingGalleryDlCount++;
                continue;
            }

            // Expand MangaDex /title/{uuid} URLs into individual readable chapter jobs matching user settings.
            if (classified.SourceKind == DownloadSourceKind.MangaDex &&
                MangaDexUrlParser.TryParse(candidate, out MangaDexUrlTarget? mdTarget) &&
                mdTarget is { Kind: MangaDexUrlKind.Manga })
            {
                try
                {
                    SetFeedback("Resolving MangaDex chapters...", isError: false);
                    AppSettings settings = _settingsService.Current;
                    MangaDexManga manga = await _mangaDexApiClient.GetMangaDetailAsync(mdTarget.Id).ConfigureAwait(true);
                    IReadOnlyList<MangaDexChapter> readableChapters = await _mangaDexApiClient
                        .GetAllReadableChaptersAsync(mdTarget.Id, settings.MangaDexChapterLanguages, settings.MangaDexContentRatings)
                        .ConfigureAwait(true);

                    if (readableChapters.Count == 0)
                    {
                        emptyMangaDexTitleCount++;
                        continue;
                    }

                    (int mdAdded, int mdDuplicates) = await _mangaDexDownloadBridge
                        .EnqueueChaptersBatchAsync(manga, readableChapters)
                        .ConfigureAwait(true);

                    addedCount += mdAdded;
                    duplicateCount += mdDuplicates;
                }
                catch (Exception ex)
                {
                    CrashLogger.LogException("DownloaderViewModel.AddUrlsAsync.MangaDexTitle", ex, $"Url={candidate}");
                    invalidCount++;
                }

                continue;
            }

            try
            {
                (_, bool wasAlreadyActive) = await _queueService.EnqueueAsync(classified).ConfigureAwait(true);
                if (wasAlreadyActive)
                {
                    duplicateCount++;
                }
                else
                {
                    addedCount++;
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogException("DownloaderViewModel.AddUrlsAsync", ex, $"Url={candidate}");
                invalidCount++;
            }
        }

        if (clearInputOnSuccess && (addedCount > 0 || (duplicateCount > 0 && blockedMissingGalleryDlCount == 0 && invalidCount == 0 && emptyMangaDexTitleCount == 0)))
        {
            UrlInput = string.Empty;
        }

        if (blockedMissingGalleryDlCount > 0 && addedCount == 0)
        {
            SetFeedback("Install gallery-dl.exe in Settings -> Downloader to download from Hitomi.la or other sites.", isError: true);
        }
        else if (addedCount > 0)
        {
            string message = addedCount == 1
                ? "Added 1 download to the queue."
                : string.Create(CultureInfo.InvariantCulture, $"Added {addedCount} downloads to the queue.");

            if (duplicateCount > 0)
            {
                message += string.Create(CultureInfo.InvariantCulture, $" ({duplicateCount} already active.)");
            }

            if (blockedMissingGalleryDlCount > 0)
            {
                message += string.Create(CultureInfo.InvariantCulture, $" ({blockedMissingGalleryDlCount} skipped — gallery-dl.exe not installed.)");
            }

            if (emptyMangaDexTitleCount > 0)
            {
                message += string.Create(CultureInfo.InvariantCulture, $" ({emptyMangaDexTitleCount} MangaDex title had no matching readable chapters.)");
            }

            SetFeedback(message, isError: false);
        }
        else if (emptyMangaDexTitleCount > 0)
        {
            SetFeedback("No readable MangaDex chapters matched your configured Chapter Languages and Content Rating.", isError: true);
        }
        else if (duplicateCount > 0)
        {
            SetFeedback("URL is already active in the download queue.", isError: false);
        }
        else if (invalidCount > 0)
        {
            SetFeedback("No valid HTTP/HTTPS URLs were recognized.", isError: true);
        }
    }

    [RelayCommand]
    private async Task PauseAllAsync()
    {
        try
        {
            await _queueService.PauseAllAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.PauseAllAsync", ex);
        }
    }

    [RelayCommand]
    private async Task ResumeAllAsync()
    {
        try
        {
            await _queueService.ResumeAllAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.ResumeAllAsync", ex);
        }
    }

    [RelayCommand]
    private void RequestClearCompleted()
    {
        int completedCount = _allItems.Count(static i => i.IsCompleted);
        if (completedCount == 0)
        {
            return;
        }

        string noun = completedCount == 1 ? "item" : "items";
        OpenConfirmation(
            title: "Clear Completed Downloads",
            message: string.Create(
                CultureInfo.InvariantCulture,
                $"Remove all {completedCount} completed {noun} from the download list? Your downloaded files on disk will not be deleted."),
            confirmLabel: "Clear Completed",
            isDestructive: false,
            showDeleteCompletedFilesOption: false,
            onConfirm: async _ =>
            {
                try
                {
                    await _queueService.ClearCompletedAsync().ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    CrashLogger.LogException("DownloaderViewModel.ClearCompletedAsync", ex);
                }
            });
    }

    [RelayCommand]
    private async Task ConfirmDialogAsync()
    {
        Func<bool, Task>? action = _pendingConfirmationAction;
        bool deleteFiles = ShowDeleteCompletedFilesOption && DeleteCompletedFilesFromDisk;
        CloseConfirmation();

        if (action is not null)
        {
            await action(deleteFiles).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void CancelDialog() => CloseConfirmation();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _themeService.ThemeChanged -= OnThemeChanged;
        _queueService.JobUpdated -= OnQueueJobUpdated;
        _queueService.JobsChanged -= OnQueueJobsChanged;

        foreach (DownloadJobItemViewModel item in _allItems)
        {
            item.Dispose();
        }

        _allItems.Clear();
        _itemById.Clear();
        VisibleJobs.Clear();
    }

    private async Task PauseItemAsync(DownloadJobItemViewModel item)
    {
        try
        {
            await _queueService.PauseAsync(item.JobId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.PauseItemAsync", ex, $"JobId={item.JobId}");
        }
    }

    private async Task ResumeItemAsync(DownloadJobItemViewModel item)
    {
        if (item.SourceKind is DownloadSourceKind.Hitomi or DownloadSourceKind.GalleryDl &&
            !_galleryDlManager.IsInstalled)
        {
            ShowGalleryDlMissingBanner = true;
            SetFeedback("Install gallery-dl.exe in Settings -> Downloader before resuming this job.", isError: true);
            return;
        }

        try
        {
            await _queueService.ResumeAsync(item.JobId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.ResumeItemAsync", ex, $"JobId={item.JobId}");
        }
    }

    private async Task RetryItemAsync(DownloadJobItemViewModel item)
    {
        if (item.SourceKind is DownloadSourceKind.Hitomi or DownloadSourceKind.GalleryDl &&
            !_galleryDlManager.IsInstalled)
        {
            ShowGalleryDlMissingBanner = true;
            SetFeedback("Install gallery-dl.exe in Settings -> Downloader before retrying this job.", isError: true);
            return;
        }

        try
        {
            await _queueService.RetryAsync(item.JobId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.RetryItemAsync", ex, $"JobId={item.JobId}");
        }
    }

    private async Task MoveItemToTopAsync(DownloadJobItemViewModel item)
    {
        try
        {
            await _queueService.MoveToTopAsync(item.JobId).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("DownloaderViewModel.MoveItemToTopAsync", ex, $"JobId={item.JobId}");
        }
    }

    /// <summary>
    /// Opens the completed download location in Windows Explorer.
    /// Uses properly formatted <c>/select,"&lt;fullPath&gt;"</c> via <c>Arguments</c> (never <c>ArgumentList</c>)
    /// for <c>.zip</c>/<c>.cbz</c> files so Windows Explorer highlights the exact archive reliably.
    /// </summary>
    private void OpenItemFolder(DownloadJobItemViewModel item)
    {
        string? rawPath = item.OutputPath;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return;
        }

        string fullPath = Path.GetFullPath(rawPath);
        bool existsDirectly = File.Exists(fullPath) || Directory.Exists(fullPath);
        if (!AppToastService.TryOpenInExplorer(rawPath))
        {
            SetFeedback("Downloaded output path no longer exists on disk.", isError: true);
        }
        else if (!existsDirectly)
        {
            SetFeedback("Original file or folder was moved; opened its parent folder instead.", isError: false);
        }
    }

    private void RequestCancelOrRemoveItem(DownloadJobItemViewModel item)
    {
        Guid capturedId = item.JobId;
        if (item.IsCompleted)
        {
            OpenConfirmation(
                title: "Remove from Download List",
                message: $"Remove \"{item.Title}\" from download history? By default, your saved files on disk are kept.",
                confirmLabel: "Remove",
                isDestructive: false,
                showDeleteCompletedFilesOption: !string.IsNullOrWhiteSpace(item.OutputPath),
                onConfirm: async deleteOutputFiles =>
                {
                    try
                    {
                        await _queueService.CancelOrRemoveAsync(capturedId, deleteCompletedOutputFiles: deleteOutputFiles).ConfigureAwait(true);
                    }
                    catch (Exception ex)
                    {
                        CrashLogger.LogException("DownloaderViewModel.RemoveCompletedItem", ex, $"JobId={capturedId}");
                    }
                });
        }
        else
        {
            OpenConfirmation(
                title: "Cancel Download",
                message: $"Cancel \"{item.Title}\" and delete its temporary staging files?",
                confirmLabel: "Cancel Download",
                isDestructive: true,
                showDeleteCompletedFilesOption: false,
                onConfirm: async _ =>
                {
                    try
                    {
                        await _queueService.CancelOrRemoveAsync(capturedId, deleteCompletedOutputFiles: false).ConfigureAwait(true);
                    }
                    catch (Exception ex)
                    {
                        CrashLogger.LogException("DownloaderViewModel.CancelActiveItem", ex, $"JobId={capturedId}");
                    }
                });
        }
    }

    private void OpenConfirmation(
        string title,
        string message,
        string confirmLabel,
        bool isDestructive,
        bool showDeleteCompletedFilesOption,
        Func<bool, Task> onConfirm)
    {
        ConfirmationTitle = title;
        ConfirmationMessage = message;
        ConfirmationConfirmLabel = confirmLabel;
        IsConfirmationDestructive = isDestructive;
        ShowDeleteCompletedFilesOption = showDeleteCompletedFilesOption;
        DeleteCompletedFilesFromDisk = false;
        _pendingConfirmationAction = onConfirm;
        IsConfirmationOpen = true;
    }

    private void CloseConfirmation()
    {
        IsConfirmationOpen = false;
        ShowDeleteCompletedFilesOption = false;
        DeleteCompletedFilesFromDisk = false;
        _pendingConfirmationAction = null;
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        IsGlassTransparencyEnabled = _themeService.IsGlassTransparencyEnabled;

    private void OnQueueJobUpdated(object? sender, DownloadJobUpdateEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (_itemById.TryGetValue(e.Job.Id, out DownloadJobItemViewModel? item))
            {
                DownloadJobStatus previousStatus = item.Status;
                item.ApplyUpdate(e.Job, e.BytesPerSecond);

                if (previousStatus != e.Job.Status)
                {
                    RebuildVisibleJobs();
                    UpdateSummaryAndFlags();
                }
            }
            else
            {
                RefreshFromQueue();
            }
        });
    }

    private void OnQueueJobsChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                RefreshFromQueue();
            }
        });
    }

    private void RebuildVisibleJobs()
    {
        var desired = new List<DownloadJobItemViewModel>(_allItems.Count);
        foreach (DownloadJobItemViewModel item in _allItems)
        {
            if (MatchesFilter(item, ActiveFilter, ActiveSourceFilter))
            {
                desired.Add(item);
            }
        }

        // Reconcile ObservableCollection minimally to avoid tearing down realized virtualized containers.
        if (VisibleJobs.Count == desired.Count)
        {
            bool identical = true;
            for (int i = 0; i < desired.Count; i++)
            {
                if (!ReferenceEquals(VisibleJobs[i], desired[i]))
                {
                    identical = false;
                    break;
                }
            }

            if (identical)
            {
                return;
            }
        }

        VisibleJobs.Clear();
        foreach (DownloadJobItemViewModel item in desired)
        {
            VisibleJobs.Add(item);
        }
    }

    private static int GetDisplaySortGroup(DownloadJobStatus status) => status switch
    {
        DownloadJobStatus.Downloading or DownloadJobStatus.Packaging => 0,
        DownloadJobStatus.Queued or DownloadJobStatus.Paused => 1,
        _ => 2
    };

    private static bool MatchesFilter(
        DownloadJobItemViewModel item,
        DownloadQueueFilter statusFilter,
        DownloadSourceFilter sourceFilter)
    {
        bool statusMatches = statusFilter switch
        {
            DownloadQueueFilter.Active => item.Status is DownloadJobStatus.Queued or DownloadJobStatus.Downloading or DownloadJobStatus.Paused or DownloadJobStatus.Packaging,
            DownloadQueueFilter.Completed => item.Status == DownloadJobStatus.Completed,
            DownloadQueueFilter.Failed => item.Status == DownloadJobStatus.Failed,
            _ => true
        };

        if (!statusMatches)
        {
            return false;
        }

        return sourceFilter switch
        {
            DownloadSourceFilter.Pixiv => item.SourceKind == DownloadSourceKind.Pixiv,
            DownloadSourceFilter.MangaDex => item.SourceKind == DownloadSourceKind.MangaDex,
            DownloadSourceFilter.Hitomi => item.SourceKind == DownloadSourceKind.Hitomi,
            DownloadSourceFilter.Other => item.SourceKind == DownloadSourceKind.GalleryDl,
            _ => true
        };
    }

    private void UpdateSummaryAndFlags()
    {
        int downloading = 0;
        int queued = 0;
        int paused = 0;
        int completed = 0;
        int failed = 0;

        foreach (DownloadJobItemViewModel item in _allItems)
        {
            switch (item.Status)
            {
                case DownloadJobStatus.Downloading:
                case DownloadJobStatus.Packaging:
                    downloading++;
                    break;
                case DownloadJobStatus.Queued:
                    queued++;
                    break;
                case DownloadJobStatus.Paused:
                    paused++;
                    break;
                case DownloadJobStatus.Completed:
                    completed++;
                    break;
                case DownloadJobStatus.Failed:
                    failed++;
                    break;
            }
        }

        if (_allItems.Count == 0)
        {
            StatusSummaryText = "Queue is empty";
        }
        else
        {
            var parts = new List<string>(5);
            if (downloading > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{downloading} downloading"));
            }

            if (queued > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{queued} queued"));
            }

            if (paused > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{paused} paused"));
            }

            if (completed > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{completed} completed"));
            }

            if (failed > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{failed} failed"));
            }

            StatusSummaryText = string.Join(" · ", parts);
        }

        OnPropertyChanged(nameof(HasAnyJobs));
        OnPropertyChanged(nameof(HasVisibleJobs));
        OnPropertyChanged(nameof(ShowEmptyQueueState));
        OnPropertyChanged(nameof(ShowEmptyFilterState));
        OnPropertyChanged(nameof(CanPauseAll));
        OnPropertyChanged(nameof(CanResumeAll));
        OnPropertyChanged(nameof(CanClearCompleted));
        OnPropertyChanged(nameof(ActiveCount));
    }

    private void SetFeedback(string message, bool isError)
    {
        IsInputFeedbackError = isError;
        InputFeedbackText = message;
    }
}
