using System.Globalization;
using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Direct <c>Microsoft.Data.Sqlite</c> implementation of <see cref="ILibraryRepository"/> using
/// parameterized commands and explicit typed <see cref="SqliteDataReader"/> mappers with zero
/// reflection or runtime code generation for Native AOT compatibility.
/// </summary>
public sealed class SqliteLibraryRepository : ILibraryRepository
{
    private const string SeriesColumns = """
        Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
        Author, SeriesName, Tags, Year, Characters, IsMetadataUserEdited,
        CoverPath, DominantColorHex,
        IsFavorite, PreferredReadingMode, PreferredReadingDirection,
        CreatedAtUtc, UpdatedAtUtc
        """;

    private const string ChapterColumns = """
        Id, SeriesId, SourceType, ExternalId, Title, VolumeName, VolumeNumber,
        ChapterNumber, SortKey, StorageType, SourcePath, PageCount, FileSizeBytes,
        FileModifiedAtUtc, Summary, Writer, Penciller, Tags, CreatedAtUtc, UpdatedAtUtc
        """;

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
        await using var command = connection.CreateCommand(
            """
            INSERT INTO LibraryRoots (Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc)
            VALUES (@Id, @Name, @Path, @SourceType, @CreatedAtUtc, @LastScannedAtUtc)
            ON CONFLICT(Path) DO UPDATE SET
                Name = excluded.Name,
                SourceType = excluded.SourceType,
                LastScannedAtUtc = COALESCE(excluded.LastScannedAtUtc, LibraryRoots.LastScannedAtUtc);

            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            WHERE Path = @Path;
            """);

        command.AddParam("@Id", FormatGuid(root.Id));
        command.AddParam("@Name", root.Name);
        command.AddParam("@Path", root.Path);
        command.AddParam("@SourceType", (int)root.SourceType);
        command.AddParam("@CreatedAtUtc", FormatTimestamp(root.CreatedAtUtc));
        command.AddParam("@LastScannedAtUtc", FormatNullableTimestamp(root.LastScannedAtUtc));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Failed to read back upserted library root '{root.Path}'.");
        }

        return ReadLibraryRoot(reader);
    }

    public async Task<LibraryRoot?> GetLibraryRootByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            WHERE Id = @Id;
            """);
        command.AddParam("@Id", FormatGuid(id));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadLibraryRoot(reader)
            : null;
    }

    public async Task<IReadOnlyList<LibraryRoot>> GetLibraryRootsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT Id, Name, Path, SourceType, CreatedAtUtc, LastScannedAtUtc
            FROM LibraryRoots
            ORDER BY Name COLLATE NOCASE ASC;
            """);

        var results = new List<LibraryRoot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadLibraryRoot(reader));
        }

        return results;
    }

    public async Task DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("DELETE FROM LibraryRoots WHERE Id = @Id;");
        command.AddParam("@Id", FormatGuid(id));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateLibraryRootLastScannedAsync(Guid id, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "UPDATE LibraryRoots SET LastScannedAtUtc = @LastScannedAtUtc WHERE Id = @Id;");
        command.AddParam("@Id", FormatGuid(id));
        command.AddParam("@LastScannedAtUtc", FormatTimestamp(scannedAtUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Series> UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            INSERT INTO Series (
                {SeriesColumns}
            )
            VALUES (
                @Id, @LibraryRootId, @SourceType, @ExternalId, @Title, @SortTitle,
                @Author, @SeriesName, @Tags, @Year, @Characters, @IsMetadataUserEdited,
                @CoverPath, @DominantColorHex,
                @IsFavorite, @PreferredReadingMode, @PreferredReadingDirection,
                @CreatedAtUtc, @UpdatedAtUtc
            )
            ON CONFLICT(LibraryRootId, ExternalId) DO UPDATE SET
                SourceType = excluded.SourceType,
                Title = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Title ELSE excluded.Title END,
                SortTitle = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.SortTitle ELSE excluded.SortTitle END,
                Author = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Author ELSE excluded.Author END,
                SeriesName = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.SeriesName ELSE excluded.SeriesName END,
                Tags = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Tags ELSE excluded.Tags END,
                Year = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Year ELSE excluded.Year END,
                Characters = CASE WHEN Series.IsMetadataUserEdited = 1 THEN Series.Characters ELSE excluded.Characters END,
                CoverPath = COALESCE(excluded.CoverPath, Series.CoverPath),
                DominantColorHex = COALESCE(excluded.DominantColorHex, Series.DominantColorHex),
                PreferredReadingMode = COALESCE(excluded.PreferredReadingMode, Series.PreferredReadingMode),
                PreferredReadingDirection = COALESCE(excluded.PreferredReadingDirection, Series.PreferredReadingDirection),
                UpdatedAtUtc = excluded.UpdatedAtUtc;

            SELECT
                {SeriesColumns}
            FROM Series
            WHERE LibraryRootId = @LibraryRootId AND ExternalId = @ExternalId;
            """);

        command.AddParam("@Id", FormatGuid(series.Id));
        command.AddParam("@LibraryRootId", FormatGuid(series.LibraryRootId));
        command.AddParam("@SourceType", (int)series.SourceType);
        command.AddParam("@ExternalId", series.ExternalId);
        command.AddParam("@Title", series.Title);
        command.AddParam("@SortTitle", series.SortTitle);
        command.AddParam("@Author", series.Author);
        command.AddParam("@SeriesName", series.SeriesName);
        command.AddParam("@Tags", series.Tags);
        command.AddParam("@Year", series.Year);
        command.AddParam("@Characters", series.Characters);
        command.AddParam("@IsMetadataUserEdited", series.IsMetadataUserEdited ? 1 : 0);
        command.AddParam("@CoverPath", series.CoverPath);
        command.AddParam("@DominantColorHex", series.DominantColorHex);
        command.AddParam("@IsFavorite", series.IsFavorite ? 1 : 0);
        command.AddParam("@PreferredReadingMode", series.PreferredReadingMode is null ? null : (int)series.PreferredReadingMode.Value);
        command.AddParam("@PreferredReadingDirection", series.PreferredReadingDirection is null ? null : (int)series.PreferredReadingDirection.Value);
        command.AddParam("@CreatedAtUtc", FormatTimestamp(series.CreatedAtUtc));
        command.AddParam("@UpdatedAtUtc", FormatTimestamp(series.UpdatedAtUtc));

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
        command.AddParam("@Id", FormatGuid(id));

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
        command.AddParam("@LibraryRootId", FormatGuid(libraryRootId));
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
        command.AddParam("@LibraryRootId", FormatGuid(libraryRootId));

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
        command.AddParam("@Id", FormatGuid(seriesId));
        command.AddParam("@IsFavorite", isFavorite ? 1 : 0);
        command.AddParam("@UpdatedAtUtc", FormatTimestamp(updatedAtUtc));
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
        command.AddParam("@Id", FormatGuid(seriesId));
        command.AddParam("@CoverPath", coverPath);
        command.AddParam("@DominantColorHex", dominantColorHex);
        command.AddParam("@UpdatedAtUtc", FormatTimestamp(updatedAtUtc));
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

        command.AddParam("@Id", FormatGuid(seriesId));
        command.AddParam("@Title", normalizedTitle);
        command.AddParam("@SortTitle", normalizedTitle);
        command.AddParam("@Author", NormalizeOptional(metadata.Author));
        command.AddParam("@SeriesName", NormalizeOptional(metadata.SeriesName));
        command.AddParam("@Year", metadata.Year);
        command.AddParam("@Tags", NormalizeOptional(metadata.Tags));
        command.AddParam("@Characters", NormalizeOptional(metadata.Characters));
        command.AddParam("@IsMetadataUserEdited", metadata.IsMetadataUserEdited ? 1 : 0);
        command.AddParam("@UpdatedAtUtc", FormatTimestamp(updatedAtUtc));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSeries(reader)
            : null;
    }

    public async Task DeleteSeriesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        string formattedId = FormatGuid(id);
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

    public async Task<Chapter> UpsertChapterAsync(Chapter chapter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chapter);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            $"""
            INSERT INTO Chapters (
                {ChapterColumns}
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
                {ChapterColumns}
            FROM Chapters
            WHERE SeriesId = @SeriesId AND ExternalId = @ExternalId;
            """);

        command.AddParam("@Id", FormatGuid(chapter.Id));
        command.AddParam("@SeriesId", FormatGuid(chapter.SeriesId));
        command.AddParam("@SourceType", (int)chapter.SourceType);
        command.AddParam("@ExternalId", chapter.ExternalId);
        command.AddParam("@Title", chapter.Title);
        command.AddParam("@VolumeName", chapter.VolumeName);
        command.AddParam("@VolumeNumber", chapter.VolumeNumber);
        command.AddParam("@ChapterNumber", chapter.ChapterNumber);
        command.AddParam("@SortKey", chapter.SortKey);
        command.AddParam("@StorageType", (int)chapter.StorageType);
        command.AddParam("@SourcePath", chapter.SourcePath);
        command.AddParam("@PageCount", chapter.PageCount);
        command.AddParam("@FileSizeBytes", chapter.FileSizeBytes);
        command.AddParam("@FileModifiedAtUtc", FormatTimestamp(chapter.FileModifiedAtUtc));
        command.AddParam("@Summary", chapter.Summary);
        command.AddParam("@Writer", chapter.Writer);
        command.AddParam("@Penciller", chapter.Penciller);
        command.AddParam("@Tags", chapter.Tags);
        command.AddParam("@CreatedAtUtc", FormatTimestamp(chapter.CreatedAtUtc));
        command.AddParam("@UpdatedAtUtc", FormatTimestamp(chapter.UpdatedAtUtc));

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
        command.AddParam("@Id", FormatGuid(id));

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
        command.AddParam("@SeriesId", FormatGuid(seriesId));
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
        command.AddParam("@SeriesId", FormatGuid(seriesId));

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
        command.AddParam("@Id", FormatGuid(id));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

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

        command.AddParam("@ChapterId", FormatGuid(progress.ChapterId));
        command.AddParam("@SeriesId", FormatGuid(progress.SeriesId));
        command.AddParam("@CurrentPageIndex", progress.CurrentPageIndex);
        command.AddParam("@TotalPages", progress.TotalPages);
        command.AddParam("@IsCompleted", progress.IsCompleted ? 1 : 0);
        command.AddParam("@ReadingMode", (int)progress.ReadingMode);
        command.AddParam("@ReadingDirection", (int)progress.ReadingDirection);
        command.AddParam("@LastReadAtUtc", FormatTimestamp(progress.LastReadAtUtc));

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
        command.AddParam("@ChapterId", FormatGuid(chapterId));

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
        command.AddParam("@SeriesId", FormatGuid(seriesId));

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
        command.AddParam("@ChapterId", FormatGuid(chapterId));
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
                ParseGuid(reader.GetString(0)),
                (int)reader.GetInt64(1),
                (int)reader.GetInt64(2),
                ParseNullableTimestamp(reader.GetNullableString(3)),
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
            insertCmd.AddParam("@Id", FormatGuid(shelf.Id))
                .AddParam("@Name", shelf.Name)
                .AddParam("@SortOrder", shelf.SortOrder)
                .AddParam("@CreatedAt", FormatTimestamp(shelf.CreatedAtUtc))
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
            updateCmd.AddParam("@Id", FormatGuid(shelfId))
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
            updateCmd.AddParam("@Id", FormatGuid(shelfId))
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
        selectCmd.AddParam("@Id", FormatGuid(shelfId));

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
                existingIds.Add(ParseGuid(reader.GetString(0)));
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
                .AddParam("@Id", FormatGuid(finalOrder[i]));
            await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteShelfAsync(Guid shelfId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("DELETE FROM Shelves WHERE Id = @Id;");
        command.AddParam("@Id", FormatGuid(shelfId));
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
        command.AddParam("@ShelfId", FormatGuid(shelfId))
            .AddParam("@SeriesId", FormatGuid(seriesId))
            .AddParam("@AddedAt", FormatTimestamp(DateTimeOffset.UtcNow));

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
        command.AddParam("@ShelfId", FormatGuid(shelfId))
            .AddParam("@SeriesId", FormatGuid(seriesId));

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
        command.AddParam("@ShelfId", FormatGuid(shelfId));

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ParseGuid(reader.GetString(0)));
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
        command.AddParam("@SeriesId", FormatGuid(seriesId));

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ParseGuid(reader.GetString(0)));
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
            Guid shelfId = ParseGuid(reader.GetString(0));
            Guid seriesId = ParseGuid(reader.GetString(1));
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

        string timestamp = FormatTimestamp(updatedAtUtc);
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
                idParam.Value = FormatGuid(seriesId);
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

        string shelfIdText = FormatGuid(shelfId);
        if (isMember)
        {
            string timestamp = FormatTimestamp(DateTimeOffset.UtcNow);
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
                seriesParam.Value = FormatGuid(seriesId);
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
                seriesParam.Value = FormatGuid(seriesId);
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
                seriesParam.Value = FormatGuid(seriesId);
                await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        string timestamp = FormatTimestamp(updatedAtUtc);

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
            sidParam.Value = FormatGuid(seriesId);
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
        string timestamp = FormatTimestamp(updatedAtUtc);

        foreach (Guid seriesId in seriesIds.Distinct())
        {
            string formattedId = FormatGuid(seriesId);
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

    private static Shelf ReadShelf(SqliteDataReader reader) => new(
        ParseGuid(reader.GetString(0)),
        reader.GetString(1),
        (int)reader.GetInt64(2),
        ParseTimestamp(reader.GetString(3)),
        Shelf.NormalizeIconKey(reader.GetNullableString(4)));

    private static string NormalizeShelfName(string name)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Shelf name cannot be empty.", nameof(name));
        }

        return trimmed.Length > Shelf.MaxNameLength
            ? trimmed[..Shelf.MaxNameLength]
            : trimmed;
    }

    private static LibraryRoot ReadLibraryRoot(SqliteDataReader reader) => new(
        ParseGuid(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        (SourceType)reader.GetInt64(3),
        ParseTimestamp(reader.GetString(4)),
        ParseNullableTimestamp(reader.GetNullableString(5)));

    private static Series ReadSeries(SqliteDataReader reader, int offset = 0)
    {
        long? year = reader.GetNullableInt64(offset + 9);
        long? preferredReadingMode = reader.GetNullableInt64(offset + 15);
        long? preferredReadingDirection = reader.GetNullableInt64(offset + 16);

        return new Series(
            ParseGuid(reader.GetString(offset + 0)),
            ParseGuid(reader.GetString(offset + 1)),
            (SourceType)reader.GetInt64(offset + 2),
            reader.GetString(offset + 3),
            reader.GetString(offset + 4),
            reader.GetString(offset + 5),
            reader.GetNullableString(offset + 6),
            reader.GetNullableString(offset + 8),
            reader.GetNullableString(offset + 12),
            reader.GetNullableString(offset + 13),
            reader.GetInt64(offset + 14) != 0,
            preferredReadingMode is null ? null : (ReadingMode)preferredReadingMode.Value,
            preferredReadingDirection is null ? null : (ReadingDirection)preferredReadingDirection.Value,
            ParseTimestamp(reader.GetString(offset + 17)),
            ParseTimestamp(reader.GetString(offset + 18)),
            year is null ? null : (int)year.Value,
            reader.GetNullableString(offset + 10),
            reader.GetInt64(offset + 11) != 0,
            reader.GetNullableString(offset + 7));
    }

    private static Chapter ReadChapter(SqliteDataReader reader, int offset = 0) => new(
        ParseGuid(reader.GetString(offset + 0)),
        ParseGuid(reader.GetString(offset + 1)),
        (SourceType)reader.GetInt64(offset + 2),
        reader.GetString(offset + 3),
        reader.GetString(offset + 4),
        reader.GetNullableString(offset + 5),
        reader.GetNullableDouble(offset + 6),
        reader.GetNullableDouble(offset + 7),
        reader.GetString(offset + 8),
        (ChapterStorageType)reader.GetInt64(offset + 9),
        reader.GetString(offset + 10),
        (int)reader.GetInt64(offset + 11),
        reader.GetInt64(offset + 12),
        ParseTimestamp(reader.GetString(offset + 13)),
        reader.GetNullableString(offset + 14),
        reader.GetNullableString(offset + 15),
        reader.GetNullableString(offset + 16),
        reader.GetNullableString(offset + 17),
        ParseTimestamp(reader.GetString(offset + 18)),
        ParseTimestamp(reader.GetString(offset + 19)));

    private static ReadingProgress ReadReadingProgress(SqliteDataReader reader, int offset = 0) => new(
        ParseGuid(reader.GetString(offset + 0)),
        ParseGuid(reader.GetString(offset + 1)),
        (int)reader.GetInt64(offset + 2),
        (int)reader.GetInt64(offset + 3),
        reader.GetInt64(offset + 4) != 0,
        (ReadingMode)reader.GetInt64(offset + 5),
        (ReadingDirection)reader.GetInt64(offset + 6),
        ParseTimestamp(reader.GetString(offset + 7)));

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
}
