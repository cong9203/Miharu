using System.Globalization;
using Miharu.Core.Abstractions;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.MangaDex;

/// <summary>
/// Online <see cref="IPageProvider"/> fetching fresh <c>/at-home/server/{chapterId}</c> page URLs
/// on each chapter open (never caching stale &gt;15m tokens) and streaming pages directly into
/// Miharu's GPU <c>ReaderCanvas</c>.
/// </summary>
public sealed class MangaDexOnlinePageProvider : IPageProvider
{
    private readonly string _chapterId;
    private readonly IMangaDexApiClient _apiClient;
    private readonly IMangaDexImageClient _imageClient;
    private readonly Func<MangaDexReadingQuality> _qualityProvider;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private IReadOnlyList<PageEntry>? _pages;

    public MangaDexOnlinePageProvider(
        string chapterId,
        IMangaDexApiClient apiClient,
        IMangaDexImageClient imageClient,
        Func<MangaDexReadingQuality> qualityProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chapterId);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageClient);
        ArgumentNullException.ThrowIfNull(qualityProvider);

        _chapterId = chapterId.Trim();
        _apiClient = apiClient;
        _imageClient = imageClient;
        _qualityProvider = qualityProvider;
    }

    public async Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default)
    {
        if (_pages is not null)
        {
            return _pages;
        }

        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pages is not null)
            {
                return _pages;
            }

            MangaDexAtHomeServer atHome = await _apiClient
                .GetAtHomeServerAsync(_chapterId, cancellationToken)
                .ConfigureAwait(false);

            MangaDexReadingQuality quality = _qualityProvider();
            IReadOnlyList<string> urls = atHome.ResolvePageUrls(quality);

            var entries = new List<PageEntry>(urls.Count);
            for (int i = 0; i < urls.Count; i++)
            {
                entries.Add(new PageEntry(
                    Index: i,
                    Name: $"Page {(i + 1).ToString(CultureInfo.InvariantCulture)}",
                    RelativePath: urls[i]));
            }

            _pages = entries;
            return entries;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(page.RelativePath))
        {
            throw new InvalidOperationException($"MangaDex chapter '{_chapterId}' page {page.Index + 1} has no image URL.");
        }

        return _imageClient.OpenImageStreamAsync(page.RelativePath, cancellationToken);
    }
}

/// <summary>
/// Ephemeral online <see cref="IMangaSource"/> adapter for streaming MangaDex chapters inside
/// Miharu's Reader, creating a fresh <see cref="MangaDexOnlinePageProvider"/> per chapter for
/// seamless Next/Previous Chapter navigation.
/// </summary>
public sealed class MangaDexOnlineMangaSource : IMangaSource
{
    private readonly IMangaDexApiClient _apiClient;
    private readonly IMangaDexImageClient _imageClient;
    private readonly Func<MangaDexReadingQuality> _qualityProvider;

    public MangaDexOnlineMangaSource(
        IMangaDexApiClient apiClient,
        IMangaDexImageClient imageClient,
        Func<MangaDexReadingQuality> qualityProvider)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(imageClient);
        ArgumentNullException.ThrowIfNull(qualityProvider);

        _apiClient = apiClient;
        _imageClient = imageClient;
        _qualityProvider = qualityProvider;
    }

    public SourceType SourceType => SourceType.Online;

    public string Name => "MangaDex Online";

    public IPageProvider CreatePageProvider(Chapter chapter)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        string chapterId = !string.IsNullOrWhiteSpace(chapter.ExternalId)
            ? chapter.ExternalId
            : throw new InvalidOperationException("MangaDex chapter is missing its external chapter ID.");

        return new MangaDexOnlinePageProvider(chapterId, _apiClient, _imageClient, _qualityProvider);
    }
}
