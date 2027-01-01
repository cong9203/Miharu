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
    [RelayCommand]
    private void ToggleThumbnailStrip()
    {
        IsThumbnailStripOpen = !IsThumbnailStripOpen;
        if (IsThumbnailStripOpen)
        {
            IsHudVisible = true;
            SyncThumbnailSelection();
            ThumbnailScrollToPageRequested?.Invoke(this, _session.PageIndex);
            foreach (ReaderThumbnailItemViewModel item in Thumbnails)
            {
                if (item.IsRealized && item.Thumbnail is null)
                {
                    RequestThumbnailLoad(item);
                }
            }
        }
        else
        {
            CancelAllThumbnailLoads();
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void CloseThumbnailStrip()
    {
        if (!IsThumbnailStripOpen)
        {
            return;
        }

        IsThumbnailStripOpen = false;
        CancelAllThumbnailLoads();
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void JumpToThumbnailPage(ReaderThumbnailItemViewModel? item)
    {
        if (item is null || _closed || _session.CurrentChapterPageCount == 0)
        {
            return;
        }

        int targetIndex = Math.Clamp(item.PageIndex, 0, Math.Max(0, _session.CurrentChapterPageCount - 1));
        if (targetIndex == _session.PageIndex)
        {
            HudActivityDetected?.Invoke(this, EventArgs.Empty);
            return;
        }

        int previousPageIndex = _session.PageIndex;
        NavigationResult result = _session.GoToPage(targetIndex);
        HandleNavigationResult(result, scrollWebtoon: true, previousPageIndex);
        HudActivityDetected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Marks a thumbnail tile container as realized by the virtualized strip and starts lazy decoding
    /// only when <see cref="IsThumbnailStripOpen"/> is <see langword="true"/>.
    /// </summary>
    public void NotifyThumbnailContainerPrepared(ReaderThumbnailItemViewModel item)
    {
        item.IsRealized = true;
        if (IsThumbnailStripOpen && !_closed && item.ChapterId == _session.CurrentChapter.Id)
        {
            RequestThumbnailLoad(item);
        }
    }

    /// <summary>
    /// Cancels in-flight decoding and safely detaches/unpins the thumbnail bitmap when a container is recycled.
    /// </summary>
    public void NotifyThumbnailContainerClearing(ReaderThumbnailItemViewModel item)
    {
        item.IsRealized = false;
        CancelThumbnailLoad(item);
        DetachThumbnailBitmap(item);
    }

    private void RebuildThumbnailsForChapter(Guid chapterId, int pageCount)
    {
        if (_thumbnailChapterId != chapterId)
        {
            CancelAllThumbnailLoads();
            DetachAllThumbnailBitmaps();
            if (_thumbnailChapterId != Guid.Empty)
            {
                _thumbnailCache.ClearChapter(_thumbnailChapterId);
            }

            _thumbnailChapterId = chapterId;
        }

        Thumbnails.Clear();
        for (int i = 0; i < pageCount; i++)
        {
            Thumbnails.Add(new ReaderThumbnailItemViewModel(chapterId, i));
        }

        SyncThumbnailSelection();
    }

    private void SyncThumbnailSelection()
    {
        if (Thumbnails.Count == 0)
        {
            return;
        }

        SpreadSlot? spread = _session.CurrentSpread;
        IReadOnlyList<int> activeIndices = spread is not null && spread.LogicalPageIndices.Count > 0
            ? spread.LogicalPageIndices
            : [_session.PageIndex];

        for (int i = 0; i < Thumbnails.Count; i++)
        {
            ReaderThumbnailItemViewModel tile = Thumbnails[i];
            bool isActive = false;
            for (int j = 0; j < activeIndices.Count; j++)
            {
                if (activeIndices[j] == tile.PageIndex)
                {
                    isActive = true;
                    break;
                }
            }

            tile.IsCurrentPage = isActive;
        }
    }

    private void RequestThumbnailLoad(ReaderThumbnailItemViewModel item)
    {
        if (_closed || !IsThumbnailStripOpen || !item.IsRealized || item.ChapterId != _session.CurrentChapter.Id)
        {
            return;
        }

        if (item.Thumbnail is not null)
        {
            return;
        }

        var key = new ThumbnailCacheKey(item.ChapterId, item.PageIndex);
        if (_thumbnailCache.TryAcquire(key, out IDisposable? cached) && cached is Bitmap cachedBitmap)
        {
            item.HasPinnedCacheRef = true;
            item.IsLoading = false;
            item.Thumbnail = cachedBitmap;
            return;
        }

        if (item.LoadCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        item.LoadCts = cts;
        item.IsLoading = true;
        CancellationToken ct = cts.Token;

        _ = LoadThumbnailOffThreadAsync(item, key, ct);
    }

    private async Task LoadThumbnailOffThreadAsync(
        ReaderThumbnailItemViewModel item,
        ThumbnailCacheKey key,
        CancellationToken ct)
    {
        bool acquiredGate = false;
        SemaphoreSlim? gate = null;

        try
        {
            if (!_chaptersById.TryGetValue(key.ChapterId, out Chapter? chapter))
            {
                return;
            }

            // 1. Fast path: reuse already-decoded full-resolution page from PageCacheCoordinator (zero I/O).
            if (_cacheCoordinator.TryGetCachedPage(new PageCacheKey(key.ChapterId, key.PageIndex), out PageLease<DecodedPage>? lease))
            {
                using (lease)
                {
                    using SKBitmap scaled = DownscaleSkImageToBgra(lease.Page.Image, MaxThumbnailWidth, MaxThumbnailHeight);
                    await StoreAndAssignThumbnailAsync(item, key, scaled, ct).ConfigureAwait(false);
                    return;
                }
            }

            ChapterPageContext context = await GetOrCreateChapterContextAsync(chapter, ct).ConfigureAwait(false);
            if (key.PageIndex < 0 || key.PageIndex >= context.Pages.Count)
            {
                return;
            }

            PageEntry entry = context.Pages[key.PageIndex];

            // 2. Solid .cb7/.cbr safety: never advance or reset the sequential IReader from the thumbnail strip.
            if (context.Provider is ISolidArchiveCacheProbe { IsSequentialSolidArchive: true } solidProbe)
            {
                if (solidProbe.TryOpenCachedPageStream(entry, out Stream? cachedStream) && cachedStream is not null)
                {
                    await using (cachedStream.ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        using SKBitmap decoded = _pageDecoder.DecodeScaledBitmap(cachedStream, MaxThumbnailWidth, MaxThumbnailHeight);
                        await StoreAndAssignThumbnailAsync(item, key, decoded, ct).ConfigureAwait(false);
                    }
                }

                return;
            }

            // 3. Online sources (Pixiv / MangaDex): polite scroll-settle debounce + single-flight gate.
            if (_isOnlinePixivStream)
            {
                await Task.Delay(OnlineThumbnailDebounceMs, ct).ConfigureAwait(false);
                gate = _onlineThumbnailGate;
            }
            else
            {
                gate = _localThumbnailGate;
            }

            await gate.WaitAsync(ct).ConfigureAwait(false);
            acquiredGate = true;
            ct.ThrowIfCancellationRequested();

            SKBitmap bitmap;
            if (context.Provider is IDirectSkiaPageProvider directProvider)
            {
                bitmap = await directProvider
                    .RenderPageBitmapAsync(entry, MaxThumbnailWidth, MaxThumbnailHeight, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                await using Stream stream = await context.Provider.OpenPageStreamAsync(entry, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                bitmap = _pageDecoder.DecodeScaledBitmap(stream, MaxThumbnailWidth, MaxThumbnailHeight);
            }

            using (bitmap)
            {
                await StoreAndAssignThumbnailAsync(item, key, bitmap, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception)
        {
            // Keep placeholder tile cleanly on transient decode/network errors.
        }
        finally
        {
            if (acquiredGate && gate is not null)
            {
                try
                {
                    gate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (item.LoadCts is not null && item.LoadCts.Token == ct)
                {
                    item.LoadCts.Dispose();
                    item.LoadCts = null;
                }

                item.IsLoading = false;
            });
        }
    }

    private void TryPopulateThumbnailFromFullResImage(Guid chapterId, int pageIndex, SKImage image)
    {
        if (_closed || !IsThumbnailStripOpen || chapterId != _session.CurrentChapter.Id)
        {
            return;
        }

        var key = new ThumbnailCacheKey(chapterId, pageIndex);
        if (_thumbnailCache.TryAcquire(key, out _))
        {
            _thumbnailCache.Release(key);
            return;
        }

        try
        {
            using SKBitmap scaled = DownscaleSkImageToBgra(image, MaxThumbnailWidth, MaxThumbnailHeight);
            (WriteableBitmap wb, long sizeBytes) = ReaderThumbnailCache.CreateWriteableBitmapFromSkia(scaled);
            _ = _thumbnailCache.Store(key, wb, sizeBytes, acquirePin: false);

            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || !IsThumbnailStripOpen || chapterId != _session.CurrentChapter.Id)
                {
                    return;
                }

                if (pageIndex >= 0 && pageIndex < Thumbnails.Count)
                {
                    ReaderThumbnailItemViewModel tile = Thumbnails[pageIndex];
                    if (tile.ChapterId == chapterId && tile.IsRealized && tile.Thumbnail is null &&
                        _thumbnailCache.TryAcquire(key, out IDisposable? cached) && cached is Bitmap cachedBitmap)
                    {
                        tile.HasPinnedCacheRef = true;
                        tile.Thumbnail = cachedBitmap;
                    }
                }
            });
        }
        catch
        {
            // Non-critical progressive enhancement.
        }
    }

    private async Task StoreAndAssignThumbnailAsync(
        ReaderThumbnailItemViewModel item,
        ThumbnailCacheKey key,
        SKBitmap source,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        (WriteableBitmap wb, long sizeBytes) = ReaderThumbnailCache.CreateWriteableBitmapFromSkia(source);
        IDisposable stored = _thumbnailCache.Store(key, wb, sizeBytes, acquirePin: true);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested || _closed || !IsThumbnailStripOpen || !item.IsRealized || item.ChapterId != _session.CurrentChapter.Id)
            {
                _thumbnailCache.Release(key);
                return;
            }

            if (item.HasPinnedCacheRef)
            {
                item.Thumbnail = null;
                _thumbnailCache.Release(key);
                item.HasPinnedCacheRef = false;
            }

            item.HasPinnedCacheRef = true;
            item.Thumbnail = stored as Bitmap;
            item.IsLoading = false;
        });
    }

    private static SKBitmap DownscaleSkImageToBgra(SKImage source, int maxWidth, int maxHeight)
    {
        float scale = 1f;
        if (source.Width > maxWidth)
        {
            scale = MathF.Min(scale, (float)maxWidth / source.Width);
        }

        if (source.Height > maxHeight)
        {
            scale = MathF.Min(scale, (float)maxHeight / source.Height);
        }

        int targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
        int targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
        var info = new SKImageInfo(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawImage(source, new SKRect(0, 0, targetWidth, targetHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            canvas.Flush();
        }

        return bitmap;
    }

    private static void CancelThumbnailLoad(ReaderThumbnailItemViewModel item)
    {
        CancellationTokenSource? cts = item.LoadCts;
        item.LoadCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }

            cts.Dispose();
        }

        item.IsLoading = false;
    }

    private void CancelAllThumbnailLoads()
    {
        for (int i = 0; i < Thumbnails.Count; i++)
        {
            CancelThumbnailLoad(Thumbnails[i]);
        }
    }

    private void DetachThumbnailBitmap(ReaderThumbnailItemViewModel item)
    {
        item.Thumbnail = null;
        if (item.HasPinnedCacheRef)
        {
            item.HasPinnedCacheRef = false;
            _thumbnailCache.Release(new ThumbnailCacheKey(item.ChapterId, item.PageIndex));
        }
    }

    private void DetachAllThumbnailBitmaps()
    {
        for (int i = 0; i < Thumbnails.Count; i++)
        {
            DetachThumbnailBitmap(Thumbnails[i]);
        }
    }
}
