using System.Globalization;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

public sealed partial class SqliteLibraryRepository
{
    public async Task UpsertReadingProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO ReadingProgress (
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            )
            VALUES (
                @ChapterId, @SeriesId, @CurrentPageIndex, @TotalPages,
                @IsCompleted, @ReadingMode, @ReadingDirection, @LastReadAtUtc
            )
            ON CONFLICT(ChapterId) DO UPDATE SET
                SeriesId = excluded.SeriesId,
                CurrentPageIndex = excluded.CurrentPageIndex,
                TotalPages = excluded.TotalPages,
                IsCompleted = excluded.IsCompleted,
                ReadingMode = excluded.ReadingMode,
                ReadingDirection = excluded.ReadingDirection,
                LastReadAtUtc = excluded.LastReadAtUtc;
            """);

        command.AddParam("@ChapterId", SqliteValueConverter.FormatGuid(progress.ChapterId));
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(progress.SeriesId));
        command.AddParam("@CurrentPageIndex", progress.CurrentPageIndex);
        command.AddParam("@TotalPages", progress.TotalPages);
        command.AddParam("@IsCompleted", progress.IsCompleted ? 1 : 0);
        command.AddParam("@ReadingMode", (int)progress.ReadingMode);
        command.AddParam("@ReadingDirection", (int)progress.ReadingDirection);
        command.AddParam("@LastReadAtUtc", SqliteValueConverter.FormatTimestamp(progress.LastReadAtUtc));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReadingProgress?> GetReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            FROM ReadingProgress
            WHERE ChapterId = @ChapterId;
            """);
        command.AddParam("@ChapterId", SqliteValueConverter.FormatGuid(chapterId));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadReadingProgress(reader)
            : null;
    }

    public async Task<IReadOnlyList<ReadingProgress>> GetReadingProgressBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            FROM ReadingProgress
            WHERE SeriesId = @SeriesId
            ORDER BY LastReadAtUtc DESC;
            """);
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));

        var results = new List<ReadingProgress>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadReadingProgress(reader));
        }

        return results;
    }

    public async Task DeleteReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("DELETE FROM ReadingProgress WHERE ChapterId = @ChapterId;");
        command.AddParam("@ChapterId", SqliteValueConverter.FormatGuid(chapterId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ContinueReadingItem>> GetContinueReadingAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return [];
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            WITH RankedProgress AS (
                SELECT
                    ChapterId,
                    SeriesId,
                    CurrentPageIndex,
                    TotalPages,
                    IsCompleted,
                    ReadingMode,
                    ReadingDirection,
                    LastReadAtUtc,
                    ROW_NUMBER() OVER (
                        PARTITION BY SeriesId
                        ORDER BY LastReadAtUtc DESC, ChapterId ASC
                    ) AS RowNum
                FROM ReadingProgress
            )
            SELECT
                s.Id,
                s.LibraryRootId,
                s.SourceType,
                s.ExternalId,
                s.Title,
                s.SortTitle,
                s.Author,
                s.SeriesName,
                s.Tags,
                s.Year,
                s.Characters,
                s.IsMetadataUserEdited,
                s.CoverPath,
                s.DominantColorHex,
                s.IsFavorite,
                s.PreferredReadingMode,
                s.PreferredReadingDirection,
                s.CreatedAtUtc,
                s.UpdatedAtUtc,

                c.Id,
                c.SeriesId,
                c.SourceType,
                c.ExternalId,
                c.Title,
                c.VolumeName,
                c.VolumeNumber,
                c.ChapterNumber,
                c.SortKey,
                c.StorageType,
                c.SourcePath,
                c.PageCount,
                c.FileSizeBytes,
                c.FileModifiedAtUtc,
                c.Summary,
                c.Writer,
                c.Penciller,
                c.Tags,
                c.CreatedAtUtc,
                c.UpdatedAtUtc,

                rp.ChapterId,
                rp.SeriesId,
                rp.CurrentPageIndex,
                rp.TotalPages,
                rp.IsCompleted,
                rp.ReadingMode,
                rp.ReadingDirection,
                rp.LastReadAtUtc
            FROM RankedProgress rp
            INNER JOIN Series s ON s.Id = rp.SeriesId
            INNER JOIN Chapters c ON c.Id = rp.ChapterId
            WHERE rp.RowNum = 1
            ORDER BY rp.LastReadAtUtc DESC
            LIMIT @Limit;
            """);
        command.AddParam("@Limit", limit);

        var results = new List<ContinueReadingItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new ContinueReadingItem(
                ReadSeries(reader, offset: 0),
                ReadChapter(reader, offset: 19),
                ReadReadingProgress(reader, offset: 39)));
        }

        return results;
    }

    public async Task<IReadOnlyList<SeriesProgressSummary>> GetSeriesProgressSummariesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT
                s.Id AS SeriesId,
                COUNT(c.Id) AS TotalChapters,
                COALESCE(SUM(CASE WHEN rp.IsCompleted = 1 THEN 1 ELSE 0 END), 0) AS CompletedChapters,
                MAX(rp.LastReadAtUtc) AS LastReadAtUtc,
                COALESCE(SUM(CASE
                    WHEN COALESCE(rp.TotalPages, 0) > c.PageCount THEN rp.TotalPages
                    ELSE c.PageCount
                END), 0) AS TotalPages,
                COALESCE(SUM(CASE
                    WHEN rp.IsCompleted = 1 THEN (CASE WHEN COALESCE(rp.TotalPages, 0) > c.PageCount THEN rp.TotalPages ELSE c.PageCount END)
                    WHEN rp.ChapterId IS NOT NULL AND (rp.CurrentPageIndex > 0 OR rp.TotalPages > 0) THEN
                        MIN(rp.CurrentPageIndex + 1, CASE WHEN COALESCE(rp.TotalPages, 0) > c.PageCount THEN rp.TotalPages ELSE c.PageCount END)
                    ELSE 0
                END), 0) AS ReadPages,
                COALESCE(SUM(CASE
                    WHEN rp.ChapterId IS NOT NULL AND (rp.IsCompleted = 1 OR rp.CurrentPageIndex > 0 OR rp.TotalPages > 0) THEN 1
                    ELSE 0
                END), 0) AS StartedChapters
            FROM Series s
            LEFT JOIN Chapters c ON c.SeriesId = s.Id
            LEFT JOIN ReadingProgress rp ON rp.ChapterId = c.Id
            GROUP BY s.Id;
            """);

        var results = new List<SeriesProgressSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new SeriesProgressSummary(
                SqliteValueConverter.ParseGuid(reader.GetString(0)),
                (int)reader.GetInt64(1),
                (int)reader.GetInt64(2),
                SqliteValueConverter.ParseNullableTimestamp(reader.GetNullableString(3)),
                (int)reader.GetInt64(4),
                (int)reader.GetInt64(5),
                (int)reader.GetInt64(6)));
        }

        return results;
    }

    public async Task<IReadOnlyList<Shelf>> GetShelvesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT Id, Name, SortOrder, CreatedAt, IconKey
            FROM Shelves
            ORDER BY SortOrder ASC, CreatedAt ASC;
            """);

        var results = new List<Shelf>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadShelf(reader));
        }

        return results;
    }

    public async Task<Shelf> CreateShelfAsync(string name, string? iconKey = null, CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeShelfName(name);
        string normalizedIcon = Shelf.NormalizeIconKey(iconKey);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long count;
        await using (var countCmd = connection.CreateCommand("SELECT COUNT(*) FROM Shelves;", transaction))
        {
            object? scalar = await countCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            count = scalar is long l ? l : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
        }

        if (count >= Shelf.MaxCustomShelves)
        {
            throw new InvalidOperationException($"A maximum of {Shelf.MaxCustomShelves} custom shelves is allowed.");
        }

        int nextSortOrder;
        await using (var maxCmd = connection.CreateCommand("SELECT COALESCE(MAX(SortOrder), -1) + 1 FROM Shelves;", transaction))
        {
            object? scalar = await maxCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            nextSortOrder = scalar is long l ? (int)l : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
        }

        var shelf = new Shelf(
            Id: Guid.NewGuid(),
            Name: normalizedName,
            SortOrder: nextSortOrder,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            IconKey: normalizedIcon);

        await using (var insertCmd = connection.CreateCommand(
            """
            INSERT INTO Shelves (Id, Name, SortOrder, CreatedAt, IconKey)
            VALUES (@Id, @Name, @SortOrder, @CreatedAt, @IconKey);
            """,
            transaction))
        {
            insertCmd.AddParam("@Id", SqliteValueConverter.FormatGuid(shelf.Id))
                .AddParam("@Name", shelf.Name)
                .AddParam("@SortOrder", shelf.SortOrder)
                .AddParam("@CreatedAt", SqliteValueConverter.FormatTimestamp(shelf.CreatedAtUtc))
                .AddParam("@IconKey", shelf.IconKey);

            await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return shelf;
    }

    public async Task<Shelf?> RenameShelfAsync(Guid shelfId, string newName, string? iconKey = null, CancellationToken cancellationToken = default)
    {
        string normalizedName = NormalizeShelfName(newName);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (iconKey is null)
        {
            await using var updateCmd = connection.CreateCommand(
                """
                UPDATE Shelves
                SET Name = @Name
                WHERE Id = @Id;
                """);
            updateCmd.AddParam("@Id", SqliteValueConverter.FormatGuid(shelfId))
                .AddParam("@Name", normalizedName);

            int affected = await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected == 0)
            {
                return null;
            }
        }
        else
        {
            string normalizedIcon = Shelf.NormalizeIconKey(iconKey);
            await using var updateCmd = connection.CreateCommand(
                """
                UPDATE Shelves
                SET Name = @Name, IconKey = @IconKey
                WHERE Id = @Id;
                """);
            updateCmd.AddParam("@Id", SqliteValueConverter.FormatGuid(shelfId))
                .AddParam("@Name", normalizedName)
                .AddParam("@IconKey", normalizedIcon);

            int affected = await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected == 0)
            {
                return null;
            }
        }

        await using var selectCmd = connection.CreateCommand(
            """
            SELECT Id, Name, SortOrder, CreatedAt, IconKey
            FROM Shelves
            WHERE Id = @Id;
            """);
        selectCmd.AddParam("@Id", SqliteValueConverter.FormatGuid(shelfId));

        await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadShelf(reader) : null;
    }

    public async Task ReorderShelvesAsync(IReadOnlyList<Guid> orderedShelfIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedShelfIds);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var existingIds = new List<Guid>();
        await using (var existingCmd = connection.CreateCommand(
            """
            SELECT Id
            FROM Shelves
            ORDER BY SortOrder ASC, CreatedAt ASC;
            """,
            transaction))
        {
            await using var reader = await existingCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existingIds.Add(SqliteValueConverter.ParseGuid(reader.GetString(0)));
            }
        }

        var existingSet = new HashSet<Guid>(existingIds);
        var finalOrder = new List<Guid>(existingIds.Count);
        var seen = new HashSet<Guid>();

        foreach (Guid id in orderedShelfIds)
        {
            if (existingSet.Contains(id) && seen.Add(id))
            {
                finalOrder.Add(id);
            }
        }

        foreach (Guid id in existingIds)
        {
            if (seen.Add(id))
            {
                finalOrder.Add(id);
            }
        }

        for (int i = 0; i < finalOrder.Count; i++)
        {
            await using var updateCmd = connection.CreateCommand(
                """
                UPDATE Shelves
                SET SortOrder = @SortOrder
                WHERE Id = @Id;
                """,
                transaction);
            updateCmd.AddParam("@SortOrder", i)
                .AddParam("@Id", SqliteValueConverter.FormatGuid(finalOrder[i]));
            await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteShelfAsync(Guid shelfId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("DELETE FROM Shelves WHERE Id = @Id;");
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(shelfId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddSeriesToShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT OR IGNORE INTO ShelfSeries (ShelfId, SeriesId, AddedAt)
            VALUES (@ShelfId, @SeriesId, @AddedAt);
            """);
        command.AddParam("@ShelfId", SqliteValueConverter.FormatGuid(shelfId))
            .AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId))
            .AddParam("@AddedAt", SqliteValueConverter.FormatTimestamp(DateTimeOffset.UtcNow));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveSeriesFromShelfAsync(Guid shelfId, Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            DELETE FROM ShelfSeries
            WHERE ShelfId = @ShelfId AND SeriesId = @SeriesId;
            """);
        command.AddParam("@ShelfId", SqliteValueConverter.FormatGuid(shelfId))
            .AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Guid>> GetSeriesIdsInShelfAsync(Guid shelfId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT SeriesId
            FROM ShelfSeries
            WHERE ShelfId = @ShelfId
            ORDER BY AddedAt DESC;
            """);
        command.AddParam("@ShelfId", SqliteValueConverter.FormatGuid(shelfId));

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(SqliteValueConverter.ParseGuid(reader.GetString(0)));
        }

        return results;
    }

    public async Task<IReadOnlyList<Guid>> GetShelfIdsForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT ss.ShelfId
            FROM ShelfSeries ss
            INNER JOIN Shelves s ON s.Id = ss.ShelfId
            WHERE ss.SeriesId = @SeriesId
            ORDER BY s.SortOrder ASC, s.CreatedAt ASC;
            """);
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(SqliteValueConverter.ParseGuid(reader.GetString(0)));
        }

        return results;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> GetAllShelfSeriesMapAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("SELECT ShelfId, SeriesId FROM ShelfSeries;");

        var map = new Dictionary<Guid, HashSet<Guid>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            Guid shelfId = SqliteValueConverter.ParseGuid(reader.GetString(0));
            Guid seriesId = SqliteValueConverter.ParseGuid(reader.GetString(1));
            if (!map.TryGetValue(shelfId, out HashSet<Guid>? seriesSet))
            {
                seriesSet = [];
                map[shelfId] = seriesSet;
            }

            seriesSet.Add(seriesId);
        }

        var result = new Dictionary<Guid, IReadOnlySet<Guid>>(map.Count);
        foreach (KeyValuePair<Guid, HashSet<Guid>> kvp in map)
        {
            result[kvp.Key] = kvp.Value;
        }

        return result;
    }
}
