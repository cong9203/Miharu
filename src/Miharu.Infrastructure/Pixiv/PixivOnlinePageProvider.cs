using System.Globalization;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Online <see cref="IPageProvider"/> streaming Pixiv artwork pages directly from Pixiv CDN URLs
/// according to the configured <see cref="PixivReadingQuality"/> with zero local disk writes.
/// </summary>
public sealed class PixivOnlinePageProvider : IPageProvider
{
    private readonly PixivArtwork _artwork;
    private readonly PixivReadingQuality _quality;
    private readonly IPixivImageClient _imageClient;
    private readonly IReadOnlyList<PageEntry> _pages;

    public PixivOnlinePageProvider(
        PixivArtwork artwork,
        PixivReadingQuality quality,
        IPixivImageClient imageClient)
    {
        ArgumentNullException.ThrowIfNull(artwork);
        ArgumentNullException.ThrowIfNull(imageClient);

        _artwork = artwork;
        _quality = quality;
        _imageClient = imageClient;

        var entries = new List<PageEntry>(Math.Max(1, artwork.Pages.Count));
        for (int i = 0; i < artwork.Pages.Count; i++)
        {
            string url = artwork.Pages[i].ResolveUrl(quality, artwork.IsUgoira);
            if (!string.IsNullOrWhiteSpace(url))
            {
                entries.Add(new PageEntry(
                    Index: entries.Count,
                    Name: $"Page {(entries.Count + 1).ToString(CultureInfo.InvariantCulture)}",
                    RelativePath: url));
            }
        }

        if (entries.Count == 0 && !string.IsNullOrWhiteSpace(artwork.ThumbnailUrl))
        {
            entries.Add(new PageEntry(0, "Page 1", artwork.ThumbnailUrl));
        }

        _pages = entries;
    }

    public Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_pages);
    }

    public Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(page.RelativePath))
        {
            throw new InvalidOperationException($"Pixiv artwork #{_artwork.Id} page {page.Index + 1} has no image URL.");
        }

        return _imageClient.OpenImageStreamAsync(page.RelativePath, cancellationToken);
    }
}

/// <summary>
/// Ephemeral online <see cref="IMangaSource"/> adapter for streaming a single Pixiv artwork inside Miharu's Reader
/// without touching local library folders or local persistence tables.
/// </summary>
public sealed class PixivOnlineMangaSource : IMangaSource
{
    private readonly PixivOnlinePageProvider _provider;

    public PixivOnlineMangaSource(
        PixivArtwork artwork,
        PixivReadingQuality quality,
        IPixivImageClient imageClient)
    {
        _provider = new PixivOnlinePageProvider(artwork, quality, imageClient);
    }

    public SourceType SourceType => SourceType.Online;

    public string Name => "Pixiv Online";

    public IPageProvider CreatePageProvider(Chapter chapter) => _provider;
}
