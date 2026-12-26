namespace Miharu.ReadingEngine.Caching;

/// <summary>
/// Uniquely identifies a cached page within a chapter.
/// </summary>
public readonly record struct PageCacheKey(Guid ChapterId, int PageIndex);
