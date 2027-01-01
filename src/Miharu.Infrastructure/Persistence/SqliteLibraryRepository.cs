using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Direct <c>Microsoft.Data.Sqlite</c> implementation of <see cref="ILibraryRepository"/> using
/// parameterized commands and explicit typed <see cref="SqliteDataReader"/> mappers with zero
/// reflection or runtime code generation for Native AOT compatibility.
/// </summary>
public sealed partial class SqliteLibraryRepository : ILibraryRepository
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

    private const string QualifiedChapterColumns = """
        c.Id, c.SeriesId, c.SourceType, c.ExternalId, c.Title, c.VolumeName, c.VolumeNumber,
        c.ChapterNumber, c.SortKey, c.StorageType, c.SourcePath, c.PageCount, c.FileSizeBytes,
        c.FileModifiedAtUtc, c.Summary, c.Writer, c.Penciller, c.Tags, c.CreatedAtUtc, c.UpdatedAtUtc
        """;

    private const string UpsertSeriesConflictSql = """
        INSERT INTO Series (
            Id, LibraryRootId, SourceType, ExternalId, Title, SortTitle,
            Author, SeriesName, Tags, Year, Characters, IsMetadataUserEdited,
            CoverPath, DominantColorHex,
            IsFavorite, PreferredReadingMode, PreferredReadingDirection,
            CreatedAtUtc, UpdatedAtUtc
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
        """;

    private const string UpsertChapterConflictSql = """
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

        command.AddParam("@Id", SqliteValueConverter.FormatGuid(root.Id));
        command.AddParam("@Name", root.Name);
        command.AddParam("@Path", root.Path);
        command.AddParam("@SourceType", (int)root.SourceType);
        command.AddParam("@CreatedAtUtc", SqliteValueConverter.FormatTimestamp(root.CreatedAtUtc));
        command.AddParam("@LastScannedAtUtc", SqliteValueConverter.FormatNullableTimestamp(root.LastScannedAtUtc));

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
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));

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
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateLibraryRootLastScannedAsync(Guid id, DateTimeOffset scannedAtUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "UPDATE LibraryRoots SET LastScannedAtUtc = @LastScannedAtUtc WHERE Id = @Id;");
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(id));
        command.AddParam("@LastScannedAtUtc", SqliteValueConverter.FormatTimestamp(scannedAtUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindSeriesParameters(SqliteCommand command, Series series)
    {
        command.Parameters.Clear();
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(series.Id));
        command.AddParam("@LibraryRootId", SqliteValueConverter.FormatGuid(series.LibraryRootId));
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
        command.AddParam("@CreatedAtUtc", SqliteValueConverter.FormatTimestamp(series.CreatedAtUtc));
        command.AddParam("@UpdatedAtUtc", SqliteValueConverter.FormatTimestamp(series.UpdatedAtUtc));
    }

    private static void BindChapterParameters(SqliteCommand command, Chapter chapter, Guid seriesId)
    {
        command.Parameters.Clear();
        command.AddParam("@Id", SqliteValueConverter.FormatGuid(chapter.Id));
        command.AddParam("@SeriesId", SqliteValueConverter.FormatGuid(seriesId));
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
        command.AddParam("@FileModifiedAtUtc", SqliteValueConverter.FormatTimestamp(chapter.FileModifiedAtUtc));
        command.AddParam("@Summary", chapter.Summary);
        command.AddParam("@Writer", chapter.Writer);
        command.AddParam("@Penciller", chapter.Penciller);
        command.AddParam("@Tags", chapter.Tags);
        command.AddParam("@CreatedAtUtc", SqliteValueConverter.FormatTimestamp(chapter.CreatedAtUtc));
        command.AddParam("@UpdatedAtUtc", SqliteValueConverter.FormatTimestamp(chapter.UpdatedAtUtc));
    }

    private static Shelf ReadShelf(SqliteDataReader reader) => new(
        SqliteValueConverter.ParseGuid(reader.GetString(0)),
        reader.GetString(1),
        (int)reader.GetInt64(2),
        SqliteValueConverter.ParseTimestamp(reader.GetString(3)),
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
        SqliteValueConverter.ParseGuid(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        (SourceType)reader.GetInt64(3),
        SqliteValueConverter.ParseTimestamp(reader.GetString(4)),
        SqliteValueConverter.ParseNullableTimestamp(reader.GetNullableString(5)));

    private static Series ReadSeries(SqliteDataReader reader, int offset = 0)
    {
        long? year = reader.GetNullableInt64(offset + 9);
        long? preferredReadingMode = reader.GetNullableInt64(offset + 15);
        long? preferredReadingDirection = reader.GetNullableInt64(offset + 16);

        return new Series(
            SqliteValueConverter.ParseGuid(reader.GetString(offset + 0)),
            SqliteValueConverter.ParseGuid(reader.GetString(offset + 1)),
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
            SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 17)),
            SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 18)),
            year is null ? null : (int)year.Value,
            reader.GetNullableString(offset + 10),
            reader.GetInt64(offset + 11) != 0,
            reader.GetNullableString(offset + 7));
    }

    private static Chapter ReadChapter(SqliteDataReader reader, int offset = 0) => new(
        SqliteValueConverter.ParseGuid(reader.GetString(offset + 0)),
        SqliteValueConverter.ParseGuid(reader.GetString(offset + 1)),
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
        SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 13)),
        reader.GetNullableString(offset + 14),
        reader.GetNullableString(offset + 15),
        reader.GetNullableString(offset + 16),
        reader.GetNullableString(offset + 17),
        SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 18)),
        SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 19)));

    private static ReadingProgress ReadReadingProgress(SqliteDataReader reader, int offset = 0) => new(
        SqliteValueConverter.ParseGuid(reader.GetString(offset + 0)),
        SqliteValueConverter.ParseGuid(reader.GetString(offset + 1)),
        (int)reader.GetInt64(offset + 2),
        (int)reader.GetInt64(offset + 3),
        reader.GetInt64(offset + 4) != 0,
        (ReadingMode)reader.GetInt64(offset + 5),
        (ReadingDirection)reader.GetInt64(offset + 6),
        SqliteValueConverter.ParseTimestamp(reader.GetString(offset + 7)));

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
