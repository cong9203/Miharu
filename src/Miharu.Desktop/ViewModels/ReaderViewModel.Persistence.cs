using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Abstractions;
using Miharu.Core.Imaging;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;
using Miharu.Desktop.DesignSystem.Controls;
using Miharu.Desktop.DesignSystem.Theme;
using Miharu.Desktop.Reader;
using Miharu.Desktop.Services;
using Miharu.Infrastructure.Imaging;
using Miharu.ReadingEngine.Caching;
using Miharu.ReadingEngine.Layout;
using Miharu.ReadingEngine.Session;
using SkiaSharp;

namespace Miharu.Desktop.ViewModels;

public sealed partial class ReaderViewModel : ObservableObject, IAsyncDisposable
{
    private void OnSessionProgressChanged(object? sender, ReadingProgress progress)
    {
        if (_closed || _saveProgressAsync is null || progress.TotalPages <= 0)
        {
            return;
        }

        _pendingProgress = progress;
        ScheduleDebouncedProgressSave();
    }

    private void ScheduleDebouncedProgressSave()
    {
        CancellationTokenSource? previous = Interlocked.Exchange(ref _progressDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _progressDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ProgressDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingProgressAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingProgressAsync()
    {
        CancellationTokenSource? debounceCts = Interlocked.Exchange(ref _progressDebounceCts, null);
        debounceCts?.Cancel();
        debounceCts?.Dispose();

        if (_saveProgressAsync is null)
        {
            Interlocked.Exchange(ref _pendingProgress, null);
            return;
        }

        ReadingProgress? toSave = Interlocked.Exchange(ref _pendingProgress, null);
        if (toSave is null && _session.CurrentChapterPageCount > 0)
        {
            toSave = _session.CreateProgressSnapshot();
        }

        if (toSave is null || toSave.TotalPages <= 0)
        {
            return;
        }

        try
        {
            await _saveProgressAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingProgressAsync", ex);
        }
    }

    private void QueueItemSettingsSave()
    {
        if (_closed || _isInitializingSettings || _saveItemSettingsAsync is null ||
            _persistenceSourceKind is null || string.IsNullOrWhiteSpace(_persistenceItemKey))
        {
            return;
        }

        _pendingItemSettings = new ReaderItemSettings(
            SourceKind: _persistenceSourceKind.Value,
            ItemKey: _persistenceItemKey,
            ReadingMode: _session.ReadingMode,
            ReadingDirection: _lastHorizontalDirection,
            FitMode: FromLayoutFitMode(_session.FitMode),
            OffsetFirstPage: _session.OffsetFirstPage,
            AutoCropWhiteMargins: AutoCropWhiteMargins,
            ColorFilter: BuildColorFilterSettings(),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            PageTransition: PageTransitionMode);

        CancellationTokenSource? previous = Interlocked.Exchange(ref _itemSettingsDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _itemSettingsDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ItemSettingsDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingItemSettingsAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingItemSettingsAsync()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _itemSettingsDebounceCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (_saveItemSettingsAsync is null)
        {
            Interlocked.Exchange(ref _pendingItemSettings, null);
            return;
        }

        ReaderItemSettings? toSave = Interlocked.Exchange(ref _pendingItemSettings, null);
        if (toSave is null)
        {
            return;
        }

        try
        {
            await _saveItemSettingsAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingItemSettingsAsync", ex);
        }
    }

    private void QueueLastReadStateSave()
    {
        if (_closed || _saveLastReadStateAsync is null ||
            _lastReadSourceType is null || string.IsNullOrWhiteSpace(_lastReadItemKey))
        {
            return;
        }

        string? chapterKey = _lastReadSourceType switch
        {
            LastReadSourceType.Library => _session.CurrentChapter.Id.ToString("D"),
            LastReadSourceType.MangaDex => _session.CurrentChapter.ExternalId,
            _ => null
        };

        _pendingLastReadState = new LastReadState(
            SourceType: _lastReadSourceType.Value,
            ItemKey: _lastReadItemKey,
            ChapterKey: chapterKey,
            PageIndex: Math.Max(0, _session.PageIndex),
            UpdatedAtUtc: DateTimeOffset.UtcNow);

        CancellationTokenSource? previous = Interlocked.Exchange(ref _lastReadDebounceCts, new CancellationTokenSource());
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken ct = _lastReadDebounceCts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(ProgressDebounceMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || _closed)
                {
                    return;
                }

                await FlushPendingLastReadStateAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    private async Task FlushPendingLastReadStateAsync()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _lastReadDebounceCts, null);
        cts?.Cancel();
        cts?.Dispose();

        if (_saveLastReadStateAsync is null)
        {
            Interlocked.Exchange(ref _pendingLastReadState, null);
            return;
        }

        LastReadState? toSave = Interlocked.Exchange(ref _pendingLastReadState, null);
        if (toSave is null && _lastReadSourceType is not null && !string.IsNullOrWhiteSpace(_lastReadItemKey))
        {
            toSave = new LastReadState(
                SourceType: _lastReadSourceType.Value,
                ItemKey: _lastReadItemKey,
                ChapterKey: _lastReadSourceType switch
                {
                    LastReadSourceType.Library => _session.CurrentChapter.Id.ToString("D"),
                    LastReadSourceType.MangaDex => _session.CurrentChapter.ExternalId,
                    _ => null
                },
                PageIndex: Math.Max(0, _session.PageIndex),
                UpdatedAtUtc: DateTimeOffset.UtcNow);
        }

        if (toSave is null)
        {
            return;
        }

        try
        {
            await _saveLastReadStateAsync(toSave, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("ReaderViewModel.FlushPendingLastReadStateAsync", ex);
        }
    }

    private async Task DisposeChapterProvidersAsync()
    {
        foreach (Lazy<Task<ChapterPageContext>> lazy in _chapterContexts.Values)
        {
            if (!lazy.IsValueCreated)
            {
                continue;
            }

            try
            {
                ChapterPageContext ctx = await lazy.Value.ConfigureAwait(false);
                if (ctx.Provider is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            catch
            {
                // Ignore failed chapter contexts during teardown.
            }
        }

        _chapterContexts.Clear();
    }
}
