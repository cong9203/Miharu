using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Dapper-backed SQLite implementation of <see cref="ILibraryRepository"/> using parameterized queries
/// and explicit internal row DTOs to keep <c>Miharu.Core</c> records immutable and free of global type handlers.
/// </summary>
public sealed class SqliteLibraryRepository : ILibraryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteLibraryRepository(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<LibraryRoot> UpsertLibraryRootAsync(LibraryRoot root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            INSERT INTO LibraryRoots (Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc)
            VALUES (@Id, @Name, @Path, @SourceType, @CreatedAtUtc, @LastScannedAtUtc)
            ON CONFLICT(Path) DO UPDATE SET
                Name = excluded.Name,
                SourceType = excluded.SourceType,
                LastScannedAtUtc = COALESCE(excluded.LastScannedAtUtc, LibraryRoots.LastScannedAtUtc);

            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            WHERE Path = @Path;
            """;

        var row = await connection.QuerySingleAsync<LibraryRootRow>(new CommandDefinition(
            sql,
            new
            {
                Id = FormatGuid(root.Id),
                root.Name,
                root.Path,
                SourceType = (int)root.SourceType,
                CreatedAtUtc = FormatTimestamp(root.CreatedAtUtc),
                LastScannedAtUtc = FormatNullableTimestamp(root.LastScannedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row.ToDomain();
    }

    public async Task<LibraryRoot?> GetLibraryRootByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            WHERE Id = @Id;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<LibraryRootRow>(new CommandDefinition(
            sql,
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<IReadOnlyList<LibraryRoot>> GetLibraryRootsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            ORDER BY Name COLLATE NOCASE ASC;
            """;

        var rows = await connection.QueryAsync<LibraryRootRow>(new CommandDefinition(
            sql,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM LibraryRoots WHERE Id = @Id;",
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task UpdateLibraryRootLastScannedAsync(Guid id, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE LibraryRoots SET LastScannedAtUtc = @LastScannedAtUtc WHERE Id = @Id;",
            new
            {
                Id = FormatGuid(id),
                LastScannedAtUtc = FormatTimestamp(scannedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<Series> UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            INSERT INTO Series (
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            )
            VALUES (
                @Id, @LibraryRootId, @SourceType, @ExternalId, @Title, @SortTitle,
                @Summary, @Writer, @Penciller, @Tags, @Year, @Characters, @IsMetadataUserEdited,
                @CoverPath, @DominantColorHex,
                @IsFavorite, @PreferredReadingMode, @PreferredReadingDirection,
                @CreatedAtUtc, @UpdatedAtUtc
            )
            ON CONFLICT(LibraryRootId, ExternalId) DO UPDATE SET
                SourceType = excluded.SourceType,
                Title = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Title ELSE excluded.Title END,
                SortTitle = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.SortTitle ELSE excluded.SortTitle END,
                Summary = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Summary ELSE excluded.Summary END,
                Writer = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Writer ELSE excluded.Writer END,
                Penciller = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Penciller ELSE excluded.Penciller END,
                Tags = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Tags ELSE excluded.Tags END,
                Year = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Year ELSE excluded.Year END,
                Characters = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Characters ELSE excluded.Characters END,
                CoverPath = COALESCE(excluded.CoverPath, Series.CoverPath),
                DominantColorHex = COALESCE(excluded.DominantColorHex, Series.DominantColorHex),
                PreferredReadingMode = COALESCE(excluded.PreferredReadingMode, Series.PreferredReadingMode),
                PreferredReadingDirection = COALESCE(excluded.PreferredReadingDirection, Series.PreferredReadingDirection),
                UpdatedAtUtc = excluded.UpdatedAtUtc;

            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
            """;

        var row = await connection.QuerySingleAsync<SeriesRow>(new CommandDefinition(
            sql,
            new
            {
                Id = FormatGuid(series.Id),
                LibraryRootId = FormatGuid(series.LibraryRootId),
                SourceType = (int)series.SourceType,
                series.ExternalId,
                series.Title,
                series.SortTitle,
                series.Summary,
                series.Writer,
                series.Penciller,
                series.Tags,
                series.Year,
                series.Characters,
                IsMetadataUserEdited = series.IsMetadataUserEdited ? 1 : 0,
                series.CoverPath,
                series.DominantColorHex,
                IsFavorite = series.IsFavorite ? 1 : 0,
                PreferredReadingMode = (int?)series.PreferredReadingMode,
                PreferredReadingDirection = (int?)series.PreferredReadingDirection,
                CreatedAtUtc = FormatTimestamp(series.CreatedAtUtc),
                UpdatedAtUtc = FormatTimestamp(series.UpdatedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row.ToDomain();
    }

    public async Task<Series?> GetSeriesByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE Id = @Id;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<SeriesRow>(new CommandDefinition(
            sql,
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<Series?> GetSeriesByExternalIdAsync(Guid libraryRootId, string externalId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<SeriesRow>(new CommandDefinition(
            sql,
            new
            {
                LibraryRootId = FormatGuid(libraryRootId),
                ExternalId = externalId
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<IReadOnlyList<Series>> GetAllSeriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """;

        var rows = await connection.QueryAsync<SeriesRow>(new CommandDefinition(
            sql,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<Series>> GetSeriesByRootAsync(Guid libraryRootId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE LibraryRootId = @LibraryRootId
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """;

        var rows = await connection.QueryAsync<SeriesRow>(new CommandDefinition(
            sql,
            new { LibraryRootId = FormatGuid(libraryRootId) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<Series>> GetFavoriteSeriesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE IsFavorite = 1
            ORDER BY SortTitle COLLATE NOCASE ASC, Title COLLATE NOCASE ASC;
            """;

        var rows = await connection.QueryAsync<SeriesRow>(new CommandDefinition(
            sql,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task SetSeriesFavoriteAsync(Guid seriesId, bool isFavorite, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Series
            SET IsFavorite = @IsFavorite,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """,
            new
            {
                Id = FormatGuid(seriesId),
                IsFavorite = isFavorite ? 1 : 0,
                UpdatedAtUtc = FormatTimestamp(updatedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task UpdateSeriesCoverAsync(Guid seriesId, string? coverPath, string? dominantColorHex, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Series
            SET CoverPath = @CoverPath,
                DominantColorHex = @DominantColorHex,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """,
            new
            {
                Id = FormatGuid(seriesId),
                CoverPath = coverPath,
                DominantColorHex = dominantColorHex,
                UpdatedAtUtc = FormatTimestamp(updatedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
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
        const string sql = """
            UPDATE Series
            SET Title = @Title,
                SortTitle = @SortTitle,
                Writer = @Writer,
                Penciller = @Penciller,
                Year = @Year,
                Tags = @Tags,
                Characters = @Characters,
                Summary = @Summary,
                IsMetadataUserEdited = @IsMetadataUserEdited,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;

            SELECT
                Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
                Summary, Writer, Penciller, Tags, Year, Characters, IsMetadataUserEdited,
                CoverPath, DominantColorHex,
                IsFavorite, PreferredReadingMode, PreferredReadingDirection,
                CreatedAtUtc, UpdatedAtUtc
            FROM Series
            WHERE Id = @Id;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<SeriesRow>(new CommandDefinition(
            sql,
            new
            {
                Id = FormatGuid(seriesId),
                Title = normalizedTitle,
                SortTitle = normalizedTitle,
                Writer = NormalizeOptional(metadata.Writer),
                Penciller = NormalizeOptional(metadata.Penciller),
                metadata.Year,
                Tags = NormalizeOptional(metadata.Tags),
                Characters = NormalizeOptional(metadata.Characters),
                Summary = NormalizeOptional(metadata.Summary),
                IsMetadataUserEdited = metadata.IsMetadataUserEdited ? 1 : 0,
                UpdatedAtUtc = FormatTimestamp(updatedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task DeleteSeriesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM Series WHERE Id = @Id;",
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<Chapter> UpsertChapterAsync(Chapter chapter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            INSERT INTO Chapters (
                Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
                ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
                FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
            )
            VALUES (
                @Id, @SeriesId, @SourceType, @ExternalId, @Title, @VolumeName, @VolumeNumber,
                @ChapterNumber, @SortKey, @StorageType, @SourcePath, @PageCount, @FileSizeBytes,
                @FileModifiedAtUtc, @Summary, @Writer, @Penciller, @Tags, @CreatedAtUtc, @UpdatedAtUtc
            )
            ON CONFLICT(SeriesId, ExternalId) DO UPDATE SET
                SourceType = excluded.SourceType,
                Title = excluded.Title,
                VolumeName = excluded.VolumeName,
                VolumeNumber = excluded.VolumeNumber,
                ChapterNumber = excluded.ChapterNumber,
                SortKey = excluded.SortKey,
                StorageType = excluded.StorageType,
                SourcePath = excluded.SourcePath,
                PageCount = excluded.PageCount,
                FileSizeBytes = excluded.FileSizeBytes,
                FileModifiedAtUtc = excluded.FileModifiedAtUtc,
                Summary = excluded.Summary,
                Writer = excluded.Writer,
                Penciller = excluded.Penciller,
                Tags = excluded.Tags,
                UpdatedAtUtc = excluded.UpdatedAtUtc;

            SELECT
                Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
                ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
                FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
            FROM Chapters
            WHERE SeriesId = @SeriesId AND ExternalId = @ExternalId;
            """;

        var row = await connection.QuerySingleAsync<ChapterRow>(new CommandDefinition(
            sql,
            new
            {
                Id = FormatGuid(chapter.Id),
                SeriesId = FormatGuid(chapter.SeriesId),
                SourceType = (int)chapter.SourceType,
                chapter.ExternalId,
                chapter.Title,
                chapter.VolumeName,
                chapter.VolumeNumber,
                chapter.ChapterNumber,
                chapter.SortKey,
                StorageType = (int)chapter.StorageType,
                chapter.SourcePath,
                chapter.PageCount,
                chapter.FileSizeBytes,
                FileModifiedAtUtc = FormatTimestamp(chapter.FileModifiedAtUtc),
                chapter.Summary,
                chapter.Writer,
                chapter.Penciller,
                chapter.Tags,
                CreatedAtUtc = FormatTimestamp(chapter.CreatedAtUtc),
                UpdatedAtUtc = FormatTimestamp(chapter.UpdatedAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row.ToDomain();
    }

    public async Task<Chapter?> GetChapterByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
                ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
                FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
            FROM Chapters
            WHERE Id = @Id;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<ChapterRow>(new CommandDefinition(
            sql,
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<Chapter?> GetChapterByExternalIdAsync(Guid seriesId, string externalId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
                ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
                FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
            FROM Chapters
            WHERE SeriesId = @SeriesId AND ExternalId = @ExternalId;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<ChapterRow>(new CommandDefinition(
            sql,
            new
            {
                SeriesId = FormatGuid(seriesId),
                ExternalId = externalId
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<IReadOnlyList<Chapter>> GetChaptersBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
                ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
                FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
            FROM Chapters
            WHERE SeriesId = @SeriesId
            ORDER BY
                CASE WHEN VolumeNumber IS NULL THEN 1 ELSE 0 END ASC,
                VolumeNumber ASC,
                CASE WHEN ChapterNumber IS NULL THEN 1 ELSE 0 END ASC,
                ChapterNumber ASC,
                SortKey COLLATE NOCASE ASC;
            """;

        var rows = await connection.QueryAsync<ChapterRow>(new CommandDefinition(
            sql,
            new { SeriesId = FormatGuid(seriesId) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task DeleteChapterAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM Chapters WHERE Id = @Id;",
            new { Id = FormatGuid(id) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task UpsertReadingProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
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
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                ChapterId = FormatGuid(progress.ChapterId),
                SeriesId = FormatGuid(progress.SeriesId),
                progress.CurrentPageIndex,
                progress.TotalPages,
                IsCompleted = progress.IsCompleted ? 1 : 0,
                ReadingMode = (int)progress.ReadingMode,
                ReadingDirection = (int)progress.ReadingDirection,
                LastReadAtUtc = FormatTimestamp(progress.LastReadAtUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<ReadingProgress?> GetReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            FROM ReadingProgress
            WHERE ChapterId = @ChapterId;
            """;

        var row = await connection.QuerySingleOrDefaultAsync<ReadingProgressRow>(new CommandDefinition(
            sql,
            new { ChapterId = FormatGuid(chapterId) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row?.ToDomain();
    }

    public async Task<IReadOnlyList<ReadingProgress>> GetReadingProgressBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                ChapterId, SeriesId, CurrentPageIndex, TotalPages,
                IsCompleted, ReadingMode, ReadingDirection, LastReadAtUtc
            FROM ReadingProgress
            WHERE SeriesId = @SeriesId
            ORDER BY LastReadAtUtc DESC;
            """;

        var rows = await connection.QueryAsync<ReadingProgressRow>(new CommandDefinition(
            sql,
            new { SeriesId = FormatGuid(seriesId) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task DeleteReadingProgressAsync(Guid chapterId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM ReadingProgress WHERE ChapterId = @ChapterId;",
            new { ChapterId = FormatGuid(chapterId) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ContinueReadingItem>> GetContinueReadingAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return [];
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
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
                s.Id AS S_Id,
                s.LibraryRootId AS S_LibraryRootId,
                s.SourceType AS S_SourceType,
                s.ExternalId AS S_ExternalId,
                s.Title AS S_Title,
                s.SortTitle AS S_SortTitle,
                s.Summary AS S_Summary,
                s.Writer AS S_Writer,
                s.Penciller AS S_Penciller,
                s.Tags AS S_Tags,
                s.Year AS S_Year,
                s.Characters AS S_Characters,
                s.IsMetadataUserEdited AS S_IsMetadataUserEdited,
                s.CoverPath AS S_CoverPath,
                s.DominantColorHex AS S_DominantColorHex,
                s.IsFavorite AS S_IsFavorite,
                s.PreferredReadingMode AS S_PreferredReadingMode,
                s.PreferredReadingDirection AS S_PreferredReadingDirection,
                s.CreatedAtUtc AS S_CreatedAtUtc,
                s.UpdatedAtUtc AS S_UpdatedAtUtc,

                c.Id AS C_Id,
                c.SeriesId AS C_SeriesId,
                c.SourceType AS C_SourceType,
                c.ExternalId AS C_ExternalId,
                c.Title AS C_Title,
                c.VolumeName AS C_VolumeName,
                c.VolumeNumber AS C_VolumeNumber,
                c.ChapterNumber AS C_ChapterNumber,
                c.SortKey AS C_SortKey,
                c.StorageType AS C_StorageType,
                c.SourcePath AS C_SourcePath,
                c.PageCount AS C_PageCount,
                c.FileSizeBytes AS C_FileSizeBytes,
                c.FileModifiedAtUtc AS C_FileModifiedAtUtc,
                c.Summary AS C_Summary,
                c.Writer AS C_Writer,
                c.Penciller AS C_Penciller,
                c.Tags AS C_Tags,
                c.CreatedAtUtc AS C_CreatedAtUtc,
                c.UpdatedAtUtc AS C_UpdatedAtUtc,

                rp.ChapterId AS P_ChapterId,
                rp.SeriesId AS P_SeriesId,
                rp.CurrentPageIndex AS P_CurrentPageIndex,
                rp.TotalPages AS P_TotalPages,
                rp.IsCompleted AS P_IsCompleted,
                rp.ReadingMode AS P_ReadingMode,
                rp.ReadingDirection AS P_ReadingDirection,
                rp.LastReadAtUtc AS P_LastReadAtUtc
            FROM RankedProgress rp
            INNER JOIN Series s ON s.Id = rp.SeriesId
            INNER JOIN Chapters c ON c.Id = rp.ChapterId
            WHERE rp.RowNum = 1
            ORDER BY rp.LastReadAtUtc DESC
            LIMIT @Limit;
            """;

        var rows = await connection.QueryAsync<ContinueReadingRow>(new CommandDefinition(
            sql,
            new { Limit = limit },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<SeriesProgressSummary>> GetSeriesProgressSummariesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT
                s.Id AS SeriesId,
                COUNT(c.Id) AS TotalChapters,
                COALESCE(SUM(CASE WHEN rp.IsCompleted = 1 THEN 1 ELSE 0 END), 0) AS CompletedChapters,
                MAX(rp.LastReadAtUtc) AS LastReadAtUtc
            FROM Series s
            LEFT JOIN Chapters c ON c.SeriesId = s.Id
            LEFT JOIN ReadingProgress rp ON rp.ChapterId = c.Id
            GROUP BY s.Id;
            """;

        var rows = await connection.QueryAsync<SeriesProgressSummaryRow>(new CommandDefinition(
            sql,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => r.ToDomain()).ToList();
    }

    private static string FormatGuid(Guid value) => value.ToString("D");

    private static string FormatTimestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string? FormatNullableTimestamp(DateTimeOffset? value) =>
        value is null ? null : FormatTimestamp(value.Value);

    private static Guid ParseGuid(string value) => Guid.Parse(value);

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullableTimestamp(string? value) =>
        string.IsNullOrEmpty(value) ? null : ParseTimestamp(value);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class LibraryRootRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public long SourceType { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string? LastScannedAtUtc { get; set; }

        public LibraryRoot ToDomain() => new(
            ParseGuid(Id),
            Name,
            Path,
            (SourceType)SourceType,
            ParseTimestamp(CreatedAtUtc),
            ParseNullableTimestamp(LastScannedAtUtc));
    }

    private sealed class SeriesRow
    {
        public string Id { get; set; } = string.Empty;
        public string LibraryRootId { get; set; } = string.Empty;
        public long SourceType { get; set; }
        public string ExternalId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string SortTitle { get; set; } = string.Empty;
        public string? Summary { get; set; }
        public string? Writer { get; set; }
        public string? Penciller { get; set; }
        public string? Tags { get; set; }
        public long? Year { get; set; }
        public string? Characters { get; set; }
        public long IsMetadataUserEdited { get; set; }
        public string? CoverPath { get; set; }
        public string? DominantColorHex { get; set; }
        public long IsFavorite { get; set; }
        public long? PreferredReadingMode { get; set; }
        public long? PreferredReadingDirection { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;

        public Series ToDomain() => new(
            ParseGuid(Id),
            ParseGuid(LibraryRootId),
            (SourceType)SourceType,
            ExternalId,
            Title,
            SortTitle,
            Summary,
            Writer,
            Penciller,
            Tags,
            CoverPath,
            DominantColorHex,
            IsFavorite != 0,
            PreferredReadingMode is null ? null : (ReadingMode)PreferredReadingMode.Value,
            PreferredReadingDirection is null ? null : (ReadingDirection)PreferredReadingDirection.Value,
            ParseTimestamp(CreatedAtUtc),
            ParseTimestamp(UpdatedAtUtc),
            Year is null ? null : (int)Year.Value,
            Characters,
            IsMetadataUserEdited != 0);
    }

    private sealed class ChapterRow
    {
        public string Id { get; set; } = string.Empty;
        public string SeriesId { get; set; } = string.Empty;
        public long SourceType { get; set; }
        public string ExternalId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? VolumeName { get; set; }
        public double? VolumeNumber { get; set; }
        public double? ChapterNumber { get; set; }
        public string SortKey { get; set; } = string.Empty;
        public long StorageType { get; set; }
        public string SourcePath { get; set; } = string.Empty;
        public long PageCount { get; set; }
        public long FileSizeBytes { get; set; }
        public string FileModifiedAtUtc { get; set; } = string.Empty;
        public string? Summary { get; set; }
        public string? Writer { get; set; }
        public string? Penciller { get; set; }
        public string? Tags { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;

        public Chapter ToDomain() => new(
            ParseGuid(Id),
            ParseGuid(SeriesId),
            (SourceType)SourceType,
            ExternalId,
            Title,
            VolumeName,
            VolumeNumber,
            ChapterNumber,
            SortKey,
            (ChapterStorageType)StorageType,
            SourcePath,
            (int)PageCount,
            FileSizeBytes,
            ParseTimestamp(FileModifiedAtUtc),
            Summary,
            Writer,
            Penciller,
            Tags,
            ParseTimestamp(CreatedAtUtc),
            ParseTimestamp(UpdatedAtUtc));
    }

    private sealed class ReadingProgressRow
    {
        public string ChapterId { get; set; } = string.Empty;
        public string SeriesId { get; set; } = string.Empty;
        public long CurrentPageIndex { get; set; }
        public long TotalPages { get; set; }
        public long IsCompleted { get; set; }
        public long ReadingMode { get; set; }
        public long ReadingDirection { get; set; }
        public string LastReadAtUtc { get; set; } = string.Empty;

        public ReadingProgress ToDomain() => new(
            ParseGuid(ChapterId),
            ParseGuid(SeriesId),
            (int)CurrentPageIndex,
            (int)TotalPages,
            IsCompleted != 0,
            (ReadingMode)ReadingMode,
            (ReadingDirection)ReadingDirection,
            ParseTimestamp(LastReadAtUtc));
    }

    private sealed class ContinueReadingRow
    {
        public string S_Id { get; set; } = string.Empty;
        public string S_LibraryRootId { get; set; } = string.Empty;
        public long S_SourceType { get; set; }
        public string S_ExternalId { get; set; } = string.Empty;
        public string S_Title { get; set; } = string.Empty;
        public string S_SortTitle { get; set; } = string.Empty;
        public string? S_Summary { get; set; }
        public string? S_Writer { get; set; }
        public string? S_Penciller { get; set; }
        public string? S_Tags { get; set; }
        public long? S_Year { get; set; }
        public string? S_Characters { get; set; }
        public long S_IsMetadataUserEdited { get; set; }
        public string? S_CoverPath { get; set; }
        public string? S_DominantColorHex { get; set; }
        public long S_IsFavorite { get; set; }
        public long? S_PreferredReadingMode { get; set; }
        public long? S_PreferredReadingDirection { get; set; }
        public string S_CreatedAtUtc { get; set; } = string.Empty;
        public string S_UpdatedAtUtc { get; set; } = string.Empty;

        public string C_Id { get; set; } = string.Empty;
        public string C_SeriesId { get; set; } = string.Empty;
        public long C_SourceType { get; set; }
        public string C_ExternalId { get; set; } = string.Empty;
        public string C_Title { get; set; } = string.Empty;
        public string? C_VolumeName { get; set; }
        public double? C_VolumeNumber { get; set; }
        public double? C_ChapterNumber { get; set; }
        public string C_SortKey { get; set; } = string.Empty;
        public long C_StorageType { get; set; }
        public string C_SourcePath { get; set; } = string.Empty;
        public long C_PageCount { get; set; }
        public long C_FileSizeBytes { get; set; }
        public string C_FileModifiedAtUtc { get; set; } = string.Empty;
        public string? C_Summary { get; set; }
        public string? C_Writer { get; set; }
        public string? C_Penciller { get; set; }
        public string? C_Tags { get; set; }
        public string C_CreatedAtUtc { get; set; } = string.Empty;
        public string C_UpdatedAtUtc { get; set; } = string.Empty;

        public string P_ChapterId { get; set; } = string.Empty;
        public string P_SeriesId { get; set; } = string.Empty;
        public long P_CurrentPageIndex { get; set; }
        public long P_TotalPages { get; set; }
        public long P_IsCompleted { get; set; }
        public long P_ReadingMode { get; set; }
        public long P_ReadingDirection { get; set; }
        public string P_LastReadAtUtc { get; set; } = string.Empty;

        public ContinueReadingItem ToDomain() => new(
            new Series(
                ParseGuid(S_Id),
                ParseGuid(S_LibraryRootId),
                (SourceType)S_SourceType,
                S_ExternalId,
                S_Title,
                S_SortTitle,
                S_Summary,
                S_Writer,
                S_Penciller,
                S_Tags,
                S_CoverPath,
                S_DominantColorHex,
                S_IsFavorite != 0,
                S_PreferredReadingMode is null ? null : (ReadingMode)S_PreferredReadingMode.Value,
                S_PreferredReadingDirection is null ? null : (ReadingDirection)S_PreferredReadingDirection.Value,
                ParseTimestamp(S_CreatedAtUtc),
                ParseTimestamp(S_UpdatedAtUtc),
                S_Year is null ? null : (int)S_Year.Value,
                S_Characters,
                S_IsMetadataUserEdited != 0),
            new Chapter(
                ParseGuid(C_Id),
                ParseGuid(C_SeriesId),
                (SourceType)C_SourceType,
                C_ExternalId,
                C_Title,
                C_VolumeName,
                C_VolumeNumber,
                C_ChapterNumber,
                C_SortKey,
                (ChapterStorageType)C_StorageType,
                C_SourcePath,
                (int)C_PageCount,
                C_FileSizeBytes,
                ParseTimestamp(C_FileModifiedAtUtc),
                C_Summary,
                C_Writer,
                C_Penciller,
                C_Tags,
                ParseTimestamp(C_CreatedAtUtc),
                ParseTimestamp(C_UpdatedAtUtc)),
            new ReadingProgress(
                ParseGuid(P_ChapterId),
                ParseGuid(P_SeriesId),
                (int)P_CurrentPageIndex,
                (int)P_TotalPages,
                P_IsCompleted != 0,
                (ReadingMode)P_ReadingMode,
                (ReadingDirection)P_ReadingDirection,
                ParseTimestamp(P_LastReadAtUtc)));
    }

    private sealed class SeriesProgressSummaryRow
    {
        public string SeriesId { get; set; } = string.Empty;
        public long TotalChapters { get; set; }
        public long CompletedChapters { get; set; }
        public string? LastReadAtUtc { get; set; }

        public SeriesProgressSummary ToDomain() => new(
            ParseGuid(SeriesId),
            (int)TotalChapters,
            (int)CompletedChapters,
            ParseNullableTimestamp(LastReadAtUtc));
    }
}
