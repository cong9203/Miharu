using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

public sealed partial class SqliteLibraryRepository
{
    public async Task<Chapter> UpsertChapterAsync(Chapter chapter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            {UpsertChapterConflictSql}

            SELECT
                {ChapterColumns}
            FROM Chapters
            WHERE SeriesId = @SeriesId AND ExternalId = @ExternalId;
            """);

        BindChapterParameters(command, chapter, chapter.SeriesId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Failed to read back upserted chapter '{chapter.ExternalId}'.");
        }

        return ReadChapter(reader);
    }

    public async Task<Chapter?> GetChapterByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {ChapterColumns}
            FROM Chapters
            WHERE Id = @Id;
            """);
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadChapter(reader)
            : null;
    }

    public async Task<Chapter?> GetChapterByExternalIdAsync(Guid seriesId, string externalId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {ChapterColumns}
            FROM Chapters
            WHERE SeriesId = @SeriesId AND ExternalId = @ExternalId;
            """);
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));
        command.AddParam("@ExternalId", externalId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadChapter(reader)
            : null;
    }

    public async Task<IReadOnlyList<Chapter>> GetChaptersBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {ChapterColumns}
            FROM Chapters
            WHERE SeriesId = @SeriesId
            ORDER BY
                CASE WHEN VolumeNumber IS NULL THEN 1 ELSE 0 END ASC,
                VolumeNumber ASC,
                CASE WHEN ChapterNumber IS NULL THEN 1 ELSE 0 END ASC,
                ChapterNumber ASC,
                SortKey COLLATE NOCASE ASC;
            """);
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));

        var results = new List<Chapter>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadChapter(reader));
        }

        return results;
    }

    public async Task DeleteChapterAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("DELETE FROM Chapters WHERE Id = @Id;");
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
