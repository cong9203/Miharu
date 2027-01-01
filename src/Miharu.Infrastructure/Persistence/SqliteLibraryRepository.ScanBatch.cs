using Microsoft.Data.Sqlite;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

public sealed partial class SqliteLibraryRepository
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Chapter>>> GetChaptersByRootAsync(
        Guid libraryRootId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {QualifiedChapterColumns}
            FROM Chapters c
            INNER JOIN Series s ON s.Id = c.SeriesId
            WHERE s.LibraryRootId = @LibraryRootId
            ORDER BY
                c.SeriesId ASC,
                CASE WHEN c.VolumeNumber IS NULL THEN 1 ELSE 0 END ASC,
                c.VolumeNumber ASC,
                CASE WHEN c.ChapterNumber IS NULL THEN 1 ELSE 0 END ASC,
                c.ChapterNumber ASC,
                c.SortKey COLLATE NOCASE ASC;
            """);
        command.AddParam("@LibraryRootId", SqliteValueConverter.FormatGuid(libraryRootId));

        var grouped = new Dictionary<Guid, List<Chapter>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            Chapter chapter = ReadChapter(reader);
            if (!grouped.TryGetValue(chapter.SeriesId, out List<Chapter>? list))
            {
                list = [];
                grouped[chapter.SeriesId] = list;
            }

            list.Add(chapter);
        }

        var result = new Dictionary<Guid, IReadOnlyList<Chapter>>(grouped.Count);
        foreach (KeyValuePair<Guid, List<Chapter>> kvp in grouped)
        {
            result[kvp.Key] = kvp.Value;
        }

        return result;
    }

    public async Task ApplyScanBatchAsync(
        LibraryScanBatch batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.IsEmpty)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var remappedSeriesIds = new Dictionary<Guid, Guid>();

            // Strict FK/constraint-safe order: UpsertSeries -> DeleteChapters -> UpsertChapters -> DeleteSeries
            if (batch.SeriesToUpsert.Count > 0)
            {
                await using var upsertSeriesCmd = connection.CreateCommand(
                    $"""
                    {UpsertSeriesConflictSql}

                    SELECT Id
                    FROM Series
                    WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
                    """,
                    transaction);

                foreach (Series series in batch.SeriesToUpsert)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    BindSeriesParameters(upsertSeriesCmd, series);

                    object? scalar = await upsertSeriesCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    if (scalar is not string idText)
                    {
                        throw new InvalidOperationException($"Failed to read back upserted series ID for '{series.ExternalId}'.");
                    }

                    Guid canonicalId = SqliteValueConverter.ParseGuid(idText);
                    if (canonicalId != series.Id)
                    {
                        remappedSeriesIds[series.Id] = canonicalId;
                    }
                }
            }

            if (batch.ChapterIdsToDelete.Count > 0)
            {
                await using var deleteChapterCmd = connection.CreateCommand(
                    "DELETE FROM Chapters WHERE Id = @Id;",
                    transaction);
                SqliteParameter idParam = deleteChapterCmd.Parameters.Add("@Id", SqliteType.Text);

                foreach (Guid chapterId in batch.ChapterIdsToDelete)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    idParam.Value = SqliteValueConverter.FormatGuid(chapterId);
                    await deleteChapterCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            if (batch.ChaptersToUpsert.Count > 0)
            {
                await using var upsertChapterCmd = connection.CreateCommand(
                    UpsertChapterConflictSql,
                    transaction);

                foreach (Chapter chapter in batch.ChaptersToUpsert)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Guid effectiveSeriesId = remappedSeriesIds.TryGetValue(chapter.SeriesId, out Guid mapped)
                        ? mapped
                        : chapter.SeriesId;

                    BindChapterParameters(upsertChapterCmd, chapter, effectiveSeriesId);
                    await upsertChapterCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            if (batch.SeriesIdsToDelete.Count > 0)
            {
                await using var deleteSettingsCmd = connection.CreateCommand(
                    "DELETE FROM ReaderItemSettings WHERE SourceKind = @SourceKind AND ItemKey = @ItemKey;",
                    transaction);
                deleteSettingsCmd.AddParam("@SourceKind", (int)ReaderItemSourceKind.LocalSeries);
                SqliteParameter settingsKeyParam = deleteSettingsCmd.Parameters.Add("@ItemKey", SqliteType.Text);

                await using var deleteSeriesCmd = connection.CreateCommand(
                    "DELETE FROM Series WHERE Id = @Id;",
                    transaction);
                SqliteParameter seriesIdParam = deleteSeriesCmd.Parameters.Add("@Id", SqliteType.Text);

                foreach (Guid seriesId in batch.SeriesIdsToDelete)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string formattedId = SqliteValueConverter.FormatGuid(seriesId);

                    settingsKeyParam.Value = formattedId;
                    await deleteSettingsCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                    seriesIdParam.Value = formattedId;
                    await deleteSeriesCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Preserve original exception when rollback also fails.
            }

            throw;
        }
    }
}
