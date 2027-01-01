using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Persistence contract for library roots, series, chapters, and reading progress.
/// </summary>
public interface ILibraryRepository
{
    Task<LibraryRoot> UpsertLibraryRootAsync(LibraryRoot root, CancellationToken cancellationToken = default);
    Task<LibraryRoot?> GetLibraryRootByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LibraryRoot>> GetLibraryRootsAsync(CancellationToken cancellationToken = default);
    Task DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken = default);
    Task UpdateLibraryRootLastScannedAsync(Guid id, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default);

    Task<Series> UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default);
    Task<Series?> GetSeriesByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Series?> GetSeriesByExternalIdAsync(Guid libraryRootId, string externalId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> GetSeriesByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> GetFavoriteSeriesAsync(CancellationToken cancellationToken = default);
    Task SetSeriesFavoriteAsync(Guid seriesId, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
    Task UpdateSeriesCoverAsync(Guid seriesId, string? coverPath, string? dominantColorHex, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
    Task<Series?> UpdateSeriesMetadataAsync(Guid seriesId, SeriesMetadataUpdate metadata, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
    Task DeleteSeriesAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Chapter> UpsertChapterAsync(Chapter chapter, CancellationToken cancellationToken = default);
    Task<Chapter?> GetChapterByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Chapter?> GetChapterByExternalIdAsync(Guid seriesId, string externalId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Chapter>> GetChaptersBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<Chapter>>> GetChaptersByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default);
    Task ApplyScanBatchAsync(LibraryScanBatch batch, CancellationToken cancellationToken = default);
    Task DeleteChapterAsync(Guid id, CancellationToken cancellationToken = default);

    Task UpsertReadingProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default);
    Task<ReadingProgress?> GetReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReadingProgress>> GetReadingProgressBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task DeleteReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContinueReadingItem>> GetContinueReadingAsync(int limit = 20, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SeriesProgressSummary>> GetSeriesProgressSummariesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Shelf>> GetShelvesAsync(CancellationToken cancellationToken = default);
    Task<Shelf> CreateShelfAsync(string name, string? iconKey = null, CancellationToken cancellationToken = default);
    Task<Shelf?> RenameShelfAsync(Guid shelfId, string newName, string? iconKey = null, CancellationToken cancellationToken = default);
    Task ReorderShelvesAsync(IReadOnlyList<Guid> orderedShelfIds, CancellationToken cancellationToken = default);
    Task DeleteShelfAsync(Guid shelfId, CancellationToken cancellationToken = default);
    Task AddSeriesToShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default);
    Task RemoveSeriesFromShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GetSeriesIdsInShelfAsync(Guid shelfId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GetShelfIdsForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> GetAllShelfSeriesMapAsync(CancellationToken cancellationToken = default);

    Task SetSeriesFavoriteBatchAsync(IReadOnlyList<Guid> seriesIds, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
    Task SetSeriesShelfMembershipBatchAsync(Guid shelfId, IReadOnlyList<Guid> seriesIds, bool isMember, CancellationToken cancellationToken = default);
    Task SetSeriesCompletedBatchAsync(IReadOnlyList<Guid> seriesIds, bool isCompleted, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> UpdateSeriesMetadataBatchAsync(IReadOnlyList<Guid> seriesIds, BatchSeriesMetadataUpdate update, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default);
}
