namespace Miharu.ReadingEngine.Caching;

/// <summary>
/// Configuration options governing bounded LRU caching and lookahead preloading.
/// </summary>
public sealed record PageCacheOptions
{
    /// <summary>
    /// Gets the default page cache options instance.
    /// </summary>
    public static PageCacheOptions Default { get; } = new();

    /// <summary>
    /// Gets the maximum number of pages retained in the cache before LRU eviction occurs.
    /// </summary>
    public int MaxCachedPages { get; init; } = 9;

    /// <summary>
    /// Gets an optional soft memory budget in bytes for cached pages. <c>null</c> disables byte-budget eviction.
    /// </summary>
    public long? MaxMemoryBytes { get; init; }

    /// <summary>
    /// Gets the number of neighboring pages before and after the current page to preload.
    /// </summary>
    public int PreloadRadius { get; init; } = 2;

    /// <summary>
    /// Gets the maximum number of concurrent background page load operations.
    /// </summary>
    public int MaxConcurrentLoads { get; init; } = 2;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCachedPages);

        if (MaxMemoryBytes.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMemoryBytes.Value, nameof(MaxMemoryBytes));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(PreloadRadius);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConcurrentLoads);
    }
}
