namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Configurable safety limits enforced when inspecting or reading <c>CBZ</c>/<c>ZIP</c> archives.
/// </summary>
public sealed record ArchiveSecurityOptions
{
    /// <summary>
    /// Gets the default conservative security limits suitable for desktop comic reading.
    /// </summary>
    public static ArchiveSecurityOptions Default { get; } = new();

    /// <summary>
    /// Maximum allowed uncompressed size in bytes for a single page image entry (default: 50 MiB).
    /// </summary>
    public long MaxEntryUncompressedBytes { get; init; } = 50L * 1024 * 1024;

    /// <summary>
    /// Maximum allowed uncompressed size in bytes for <c>ComicInfo.xml</c> (default: 2 MiB).
    /// </summary>
    public long MaxMetadataUncompressedBytes { get; init; } = 2L * 1024 * 1024;

    /// <summary>
    /// Maximum allowed compression ratio (<c>uncompressed / compressed</c>) once uncompressed size exceeds
    /// <see cref="CompressionRatioCheckThresholdBytes"/> (default: 100x).
    /// </summary>
    public double MaxCompressionRatio { get; init; } = 100.0;

    /// <summary>
    /// Minimum uncompressed size in bytes before compression ratio checks are enforced (default: 1 MiB).
    /// Prevents false positives on tiny, highly compressible XML or solid-color PNG entries.
    /// </summary>
    public long CompressionRatioCheckThresholdBytes { get; init; } = 1L * 1024 * 1024;

    /// <summary>
    /// Maximum total number of entries allowed in a single archive (default: 10,000).
    /// </summary>
    public int MaxEntryCount { get; init; } = 10_000;
}
