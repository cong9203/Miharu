using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Persists per-item Reader settings (Local Library series and Saved Pixiv artworks)
/// and the single most recently opened item for startup resumption.
/// </summary>
public interface IReaderSettingsRepository
{
    Task<ReaderItemSettings?> GetReaderItemSettingsAsync(
        ReaderItemSourceKind sourceKind,
        string itemKey,
        CancellationToken cancellationToken = default);

    Task UpsertReaderItemSettingsAsync(
        ReaderItemSettings settings,
        CancellationToken cancellationToken = default);

    Task DeleteReaderItemSettingsAsync(
        ReaderItemSourceKind sourceKind,
        string itemKey,
        CancellationToken cancellationToken = default);

    Task<LastReadState?> GetLastReadStateAsync(CancellationToken cancellationToken = default);

    Task UpsertLastReadStateAsync(LastReadState state, CancellationToken cancellationToken = default);
}
