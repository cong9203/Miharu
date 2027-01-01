using Microsoft.Data.Sqlite;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

public sealed partial class SqliteLibraryRepository
{
    public async Task<Series> UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            {UpsertSeriesConflictSql}

            SELECT
                {SeriesColumns}
            FROM Series
            WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
            """);

        BindSeriesParameters(command, series);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Failed to read back upserted series '{series.ExternalId}'.");
        }

        return ReadSeries(reader);
    }

    public async Task<Series?> GetSeriesByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {SeriesColumns}
            FROM Series
            WHERE Id = @Id;
            """);
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSeries(reader)
            : null;
    }

    public async Task<Series?> GetSeriesByExternalIdAsync(Guid libraryRootId, string externalId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {SeriesColumns}
            FROM Series
            WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
            """);
        command.AddParam("@LibraryRootId", SqliteValueConverter.FormatGuid(libraryRootId));
        command.AddParam("@ExternalId", externalId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSeries(reader)
            : null;
    }

    public async Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {SeriesColumns}
            FROM Series
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """);

        var results = new List<Series>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadSeries(reader));
        }

        return results;
    }

    public async Task<IReadOnlyList<Series>> GetSeriesByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {SeriesColumns}
            FROM Series
            WHERE LibraryRootId = @LibraryRootId
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """);
        command.AddParam("@LibraryRootId", SqliteValueConverter.FormatGuid(libraryRootId));

        var results = new List<Series>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadSeries(reader));
        }

        return results;
    }

    public async Task<IReadOnlyList<Series>> GetFavoriteSeriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            SELECT
                {SeriesColumns}
            FROM Series
            WHERE IsFavorite = 1
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """);

        var results = new List<Series>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadSeries(reader));
        }

        return results;
    }

    public async Task SetSeriesFavoriteAsync(Guid seriesId, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            UPDATE Series
            SET IsFavorite = @IsFavorite,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """);
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(seriesId));
        command.AddParam("@IsFavorite", isFavorite ? 1 : 0);
        command.AddParam("@UpdatedAtUtc", SqliteValueConverter.FormatTimestamp(updatedAtUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateSeriesCoverAsync(Guid seriesId, string? coverPath, string? dominantColorHex, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            UPDATE Series
            SET CoverPath = @CoverPath,
                DominantColorHex = @DominantColorHex,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """);
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(seriesId));
        command.AddParam("@CoverPath", coverPath);
        command.AddParam("@DominantColorHex", dominantColorHex);
        command.AddParam("@UpdatedAtUtc", SqliteValueConverter.FormatTimestamp(updatedAtUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Series?> UpdateSeriesMetadataAsync(
        Guid seriesId,
        SeriesMetadataUpdate metadata,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.Title);

        string normalizedTitle = metadata.Title.Trim();
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            UPDATE Series
            SET Title = @Title,
                SortTitle = @SortTitle,
                Author = @Author,
                SeriesName = @SeriesName,
                Year = @Year,
                Tags = @Tags,
                Characters = @Characters,
                IsMetadataUserEdited = @IsMetadataUserEdited,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;

            SELECT
                {SeriesColumns}
            FROM Series
            WHERE Id = @Id;
            """);

        command.AddParam("@Id", SqliteValueConverter.FormatGuid(seriesId));
        command.AddParam("@Title", normalizedTitle);
        command.AddParam("@SortTitle", normalizedTitle);
        command.AddParam("@Author", NormalizeOptional(metadata.Author));
        command.AddParam("@SeriesName", NormalizeOptional(metadata.SeriesName));
        command.AddParam("@Year", metadata.Year);
        command.AddParam("@Tags", NormalizeOptional(metadata.Tags));
        command.AddParam("@Characters", NormalizeOptional(metadata.Characters));
        command.AddParam("@IsMetadataUserEdited", metadata.IsMetadataUserEdited ? 1 : 0);
        command.AddParam("@UpdatedAtUtc", SqliteValueConverter.FormatTimestamp(updatedAtUtc));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSeries(reader)
            : null;
    }

    public async Task DeleteSeriesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        string formattedId = SqliteValueConverter.FormatGuid(id);
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var deleteSettings = connection.CreateCommand(
            "DELETE FROM ReaderItemSettings WHERE SourceKind = @SourceKind AND ItemKey = @ItemKey;");
        deleteSettings.AddParam("@SourceKind", (int)ReaderItemSourceKind.LocalSeries);
        deleteSettings.AddParam("@ItemKey", formattedId);
        await deleteSettings.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand("DELETE FROM Series WHERE Id = @Id;");
        command.AddParam("@Id", formattedId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetSeriesFavoriteBatchAsync(
        IReadOnlyList<Guid> seriesIds,
        bool isFavorite,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        if (seriesIds.Count == 0)
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        string timestamp = SqliteValueConverter.FormatTimestamp(updatedAtUtc);
        int flag = isFavorite ? 1 : 0;

        await using (var command = connection.CreateCommand(
            """
            UPDATE Series
            SET IsFavorite = @IsFavorite,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """,
            transaction))
        {
            SqliteParameter idParam = command.Parameters.Add("@Id", SqliteType.Text);
            command.AddParam("@IsFavorite", flag)
                .AddParam("@UpdatedAtUtc", timestamp);

            foreach (Guid seriesId in seriesIds.Distinct())
            {
                idParam.Value = SqliteValueConverter.FormatGuid(seriesId);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetSeriesShelfMembershipBatchAsync(
        Guid shelfId,
        IReadOnlyList<Guid> seriesIds,
        bool isMember,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        if (seriesIds.Count == 0)
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        string shelfIdText = SqliteValueConverter.FormatGuid(shelfId);
        if (isMember)
        {
            string timestamp = SqliteValueConverter.FormatTimestamp(DateTimeOffset.UtcNow);
            await using var command = connection.CreateCommand(
                """
                INSERT OR IGNORE INTO ShelfSeries (ShelfId, SeriesId, AddedAt)
                VALUES (@ShelfId, @SeriesId, @AddedAt);
                """,
                transaction);
            command.AddParam("@ShelfId", shelfIdText)
                .AddParam("@AddedAt", timestamp);
            SqliteParameter seriesParam = command.Parameters.Add("@SeriesId", SqliteType.Text);

            foreach (Guid seriesId in seriesIds.Distinct())
            {
                seriesParam.Value = SqliteValueConverter.FormatGuid(seriesId);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            await using var command = connection.CreateCommand(
                """
                DELETE FROM ShelfSeries
                WHERE ShelfId = @ShelfId AND SeriesId = @SeriesId;
                """,
                transaction);
            command.AddParam("@ShelfId", shelfIdText);
            SqliteParameter seriesParam = command.Parameters.Add("@SeriesId", SqliteType.Text);

            foreach (Guid seriesId in seriesIds.Distinct())
            {
                seriesParam.Value = SqliteValueConverter.FormatGuid(seriesId);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetSeriesCompletedBatchAsync(
        IReadOnlyList<Guid> seriesIds,
        bool isCompleted,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        if (seriesIds.Count == 0)
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        Guid[] distinctIds = seriesIds.Distinct().ToArray();

        if (!isCompleted)
        {
            await using var deleteCmd = connection.CreateCommand(
                "DELETE FROM ReadingProgress WHERE SeriesId = @SeriesId;",
                transaction);
            SqliteParameter seriesParam = deleteCmd.Parameters.Add("@SeriesId", SqliteType.Text);

            foreach (Guid seriesId in distinctIds)
            {
                seriesParam.Value = SqliteValueConverter.FormatGuid(seriesId);
                await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        string timestamp = SqliteValueConverter.FormatTimestamp(updatedAtUtc);

        await using var upsertCmd = connection.CreateCommand(
            """
            INSERT INTO ReadingProgress (
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            )
            SELECT
                c.Id,
                c.SeriesId,
                CASE WHEN c.PageCount > 0 THEN c.PageCount - 1 ELSE 0 END,
                c.PageCount,
                1,
                COALESCE(rp.ReadingMode, s.PreferredReadingMode, @DefaultMode),
                COALESCE(rp.ReadingDirection, s.PreferredReadingDirection, @DefaultDirection),
                @LastReadAtUtc
            FROM Chapters c
            INNER JOIN Series s ON s.Id = c.SeriesId
            LEFT JOIN ReadingProgress rp ON rp.ChapterId = c.Id
            WHERE c.SeriesId = @SeriesId
            ON CONFLICT(ChapterId) DO UPDATE SET
                SeriesId = excluded.SeriesId,
                CurrentPageIndex = CASE WHEN excluded.TotalPages > 0 THEN excluded.TotalPages - 1 ELSE ReadingProgress.CurrentPageIndex END,
                TotalPages = CASE WHEN excluded.TotalPages > 0 THEN excluded.TotalPages ELSE ReadingProgress.TotalPages END,
                IsCompleted = 1,
                LastReadAtUtc = excluded.LastReadAtUtc;
            """,
            transaction);

        SqliteParameter sidParam = upsertCmd.Parameters.Add("@SeriesId", SqliteType.Text);
        upsertCmd.AddParam("@DefaultMode", (int)ReadingMode.SinglePage)
            .AddParam("@DefaultDirection", (int)ReadingDirection.RightToLeft)
            .AddParam("@LastReadAtUtc", timestamp);

        foreach (Guid seriesId in distinctIds)
        {
            sidParam.Value = SqliteValueConverter.FormatGuid(seriesId);
            await upsertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Series>> UpdateSeriesMetadataBatchAsync(
        IReadOnlyList<Guid> seriesIds,
        BatchSeriesMetadataUpdate update,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        ArgumentNullException.ThrowIfNull(update);

        if (seriesIds.Count == 0 || !update.HasAnyFieldSelected)
        {
            return [];
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var updatedResults = new List<Series>(seriesIds.Count);
        string timestamp = SqliteValueConverter.FormatTimestamp(updatedAtUtc);

        foreach (Guid seriesId in seriesIds.Distinct())
        {
            string formattedId = SqliteValueConverter.FormatGuid(seriesId);
            Series? current = null;

            await using (var selectCmd = connection.CreateCommand(
                $"""
                SELECT {SeriesColumns}
                FROM Series
                WHERE Id = @Id;
                """,
                transaction))
            {
                selectCmd.AddParam("@Id", formattedId);
                await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    current = ReadSeries(reader);
                }
            }

            if (current is null)
            {
                continue;
            }

            SeriesMetadataUpdate merged = BatchMetadataMerger.Apply(current, update);

            await using (var updateCmd = connection.CreateCommand(
                """
                UPDATE Series
                SET Author = @Author,
                    SeriesName = @SeriesName,
                    Year = @Year,
                    Tags = @Tags,
                    Characters = @Characters,
                    IsMetadataUserEdited = 1,
                    UpdatedAtUtc = @UpdatedAtUtc
                WHERE Id = @Id;
                """,
                transaction))
            {
                updateCmd.AddParam("@Id", formattedId)
                    .AddParam("@Author", NormalizeOptional(merged.Author))
                    .AddParam("@SeriesName", NormalizeOptional(merged.SeriesName))
                    .AddParam("@Year", merged.Year)
                    .AddParam("@Tags", NormalizeOptional(merged.Tags))
                    .AddParam("@Characters", NormalizeOptional(merged.Characters))
                    .AddParam("@UpdatedAtUtc", timestamp);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            updatedResults.Add(current with
            {
                Author = NormalizeOptional(merged.Author),
                SeriesName = NormalizeOptional(merged.SeriesName),
                Year = merged.Year,
                Tags = NormalizeOptional(merged.Tags),
                Characters = NormalizeOptional(merged.Characters),
                IsMetadataUserEdited = true,
                UpdatedAtUtc = updatedAtUtc
            });
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return updatedResults;
    }
}
