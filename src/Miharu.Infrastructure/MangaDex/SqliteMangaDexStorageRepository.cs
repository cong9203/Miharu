using System.Globalization;
using Microsoft.Data.Sqlite;
using Miharu.Core.MangaDex;
using Miharu.Core.Models;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.MangaDex;

/// <summary>
/// Direct, zero-reflection <c>Microsoft.Data.Sqlite</c> repository for offline-first MangaDex
/// saved titles, reading progress, and cached chapter updates.
/// Strictly isolated from local Library tables.
/// </summary>
public sealed class SqliteMangaDexStorageRepository : IMangaDexStorageRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteMangaDexStorageRepository(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<MangaDexSavedMangaRecord>> GetSavedMangaAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT MangaId, Title, Author, Artist, CoverFileName, CoverUrl, Status, ContentRating,
                   Year, Description, SavedAtUtc, LastCheckedAtUtc, LatestChapterId,
                   LatestChapterNumber, LatestChapterTitle, LatestChapterPublishAtUtc, UnreadCount,
                   AutoDownloadUpdates
            FROM MangaDexSavedManga
            ORDER BY SavedAtUtc DESC, Title COLLATE NOCASE ASC;
            """);

        var results = new List<MangaDexSavedMangaRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadSavedManga(reader));
        }

        return results;
    }

    public async Task<MangaDexSavedMangaRecord?> GetSavedMangaByIdAsync(string mangaId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return null;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT MangaId, Title, Author, Artist, CoverFileName, CoverUrl, Status, ContentRating,
                   Year, Description, SavedAtUtc, LastCheckedAtUtc, LatestChapterId,
                   LatestChapterNumber, LatestChapterTitle, LatestChapterPublishAtUtc, UnreadCount,
                   AutoDownloadUpdates
            FROM MangaDexSavedManga
            WHERE MangaId = @MangaId
            LIMIT 1;
            """);
        command.AddParam("@MangaId", mangaId.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSavedManga(reader)
            : null;
    }

    public async Task<IReadOnlySet<string>> GetSavedMangaIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("SELECT MangaId FROM MangaDexSavedManga;");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public async Task<bool> IsMangaSavedAsync(string mangaId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return false;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "SELECT COUNT(1) FROM MangaDexSavedManga WHERE MangaId = @MangaId;");
        command.AddParam("@MangaId", mangaId.Trim());

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture) > 0;
    }

    public async Task SaveMangaAsync(MangaDexSavedMangaRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.MangaId))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO MangaDexSavedManga (
                MangaId, Title, Author, Artist, CoverFileName, CoverUrl, Status, ContentRating,
                Year, Description, SavedAtUtc, LastCheckedAtUtc, LatestChapterId,
                LatestChapterNumber, LatestChapterTitle, LatestChapterPublishAtUtc, UnreadCount,
                AutoDownloadUpdates
            )
            VALUES (
                @MangaId, @Title, @Author, @Artist, @CoverFileName, @CoverUrl, @Status, @ContentRating,
                @Year, @Description, @SavedAtUtc, @LastCheckedAtUtc, @LatestChapterId,
                @LatestChapterNumber, @LatestChapterTitle, @LatestChapterPublishAtUtc, @UnreadCount,
                @AutoDownloadUpdates
            )
            ON CONFLICT(MangaId) DO UPDATE SET
                Title = excluded.Title,
                Author = COALESCE(excluded.Author, MangaDexSavedManga.Author),
                Artist = COALESCE(excluded.Artist, MangaDexSavedManga.Artist),
                CoverFileName = COALESCE(excluded.CoverFileName, MangaDexSavedManga.CoverFileName),
                CoverUrl = COALESCE(excluded.CoverUrl, MangaDexSavedManga.CoverUrl),
                Status = COALESCE(excluded.Status, MangaDexSavedManga.Status),
                ContentRating = COALESCE(excluded.ContentRating, MangaDexSavedManga.ContentRating),
                Year = COALESCE(excluded.Year, MangaDexSavedManga.Year),
                Description = COALESCE(NULLIF(TRIM(excluded.Description), ''), MangaDexSavedManga.Description);
            """);

        command.AddParam("@MangaId", record.MangaId.Trim());
        command.AddParam("@Title", record.Title);
        command.AddParam("@Author", record.Author);
        command.AddParam("@Artist", record.Artist);
        command.AddParam("@CoverFileName", record.CoverFileName);
        command.AddParam("@CoverUrl", record.CoverUrl);
        command.AddParam("@Status", record.Status);
        command.AddParam("@ContentRating", record.ContentRating);
        command.AddParam("@Year", record.Year);
        command.AddParam("@Description", record.Description);
        command.AddParam("@SavedAtUtc", FormatUtc(record.SavedAtUtc));
        command.AddParam("@LastCheckedAtUtc", FormatNullableUtc(record.LastCheckedAtUtc));
        command.AddParam("@LatestChapterId", record.LatestChapterId);
        command.AddParam("@LatestChapterNumber", record.LatestChapterNumber);
        command.AddParam("@LatestChapterTitle", record.LatestChapterTitle);
        command.AddParam("@LatestChapterPublishAtUtc", FormatNullableUtc(record.LatestChapterPublishAtUtc));
        command.AddParam("@UnreadCount", Math.Max(0, record.UnreadCount));
        command.AddParam("@AutoDownloadUpdates", record.AutoDownloadUpdates ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateSavedMangaCheckStateAsync(
        string mangaId,
        DateTimeOffset lastCheckedAtUtc,
        string? latestChapterId,
        string? latestChapterNumber,
        string? latestChapterTitle,
        DateTimeOffset? latestChapterPublishAtUtc,
        int unreadCount,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            UPDATE MangaDexSavedManga
            SET LastCheckedAtUtc = @LastCheckedAtUtc,
                LatestChapterId = @LatestChapterId,
                LatestChapterNumber = @LatestChapterNumber,
                LatestChapterTitle = @LatestChapterTitle,
                LatestChapterPublishAtUtc = @LatestChapterPublishAtUtc,
                UnreadCount = @UnreadCount
            WHERE MangaId = @MangaId;
            """);

        command.AddParam("@MangaId", mangaId.Trim());
        command.AddParam("@LastCheckedAtUtc", FormatUtc(lastCheckedAtUtc));
        command.AddParam("@LatestChapterId", latestChapterId);
        command.AddParam("@LatestChapterNumber", latestChapterNumber);
        command.AddParam("@LatestChapterTitle", latestChapterTitle);
        command.AddParam("@LatestChapterPublishAtUtc", FormatNullableUtc(latestChapterPublishAtUtc));
        command.AddParam("@UnreadCount", Math.Max(0, unreadCount));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateSavedMangaUnreadCountAsync(string mangaId, int unreadCount, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            UPDATE MangaDexSavedManga
            SET UnreadCount = @UnreadCount
            WHERE MangaId = @MangaId;
            """);

        command.AddParam("@MangaId", mangaId.Trim());
        command.AddParam("@UnreadCount", Math.Max(0, unreadCount));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetMangaAutoDownloadAsync(string mangaId, bool enabled, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            UPDATE MangaDexSavedManga
            SET AutoDownloadUpdates = @Enabled
            WHERE MangaId = @MangaId;
            """);

        command.AddParam("@MangaId", mangaId.Trim());
        command.AddParam("@Enabled", enabled ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UnsaveMangaAsync(string mangaId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return;
        }

        string normalizedId = mangaId.Trim();
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var deleteSaved = connection.CreateCommand(
            "DELETE FROM MangaDexSavedManga WHERE MangaId = @MangaId;",
            transaction))
        {
            deleteSaved.AddParam("@MangaId", normalizedId);
            await deleteSaved.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var deleteUpdates = connection.CreateCommand(
            "DELETE FROM MangaDexUpdateFeed WHERE MangaId = @MangaId;",
            transaction))
        {
            deleteUpdates.AddParam("@MangaId", normalizedId);
            await deleteUpdates.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var deleteReaderSettings = connection.CreateCommand(
            "DELETE FROM ReaderItemSettings WHERE SourceKind = @SourceKind AND ItemKey = @ItemKey;",
            transaction))
        {
            deleteReaderSettings.AddParam("@SourceKind", (int)ReaderItemSourceKind.MangaDexSavedManga);
            deleteReaderSettings.AddParam("@ItemKey", normalizedId);
            await deleteReaderSettings.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Intentionally preserve MangaDexReadingProgress so re-saving restores reading history.
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, MangaDexReadingProgress>> GetReadingProgressForMangaAsync(
        string mangaId,
        CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, MangaDexReadingProgress>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return map;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT MangaId, ChapterId, LastPageIndex, TotalPages, IsCompleted, UpdatedAtUtc
            FROM MangaDexReadingProgress
            WHERE MangaId = @MangaId;
            """);
        command.AddParam("@MangaId", mangaId.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            MangaDexReadingProgress prog = ReadProgress(reader);
            map[prog.ChapterId] = prog;
        }

        return map;
    }

    public async Task<MangaDexReadingProgress?> GetChapterProgressAsync(
        string mangaId,
        string chapterId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId) || string.IsNullOrWhiteSpace(chapterId))
        {
            return null;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT MangaId, ChapterId, LastPageIndex, TotalPages, IsCompleted, UpdatedAtUtc
            FROM MangaDexReadingProgress
            WHERE MangaId = @MangaId AND ChapterId = @ChapterId
            LIMIT 1;
            """);
        command.AddParam("@MangaId", mangaId.Trim());
        command.AddParam("@ChapterId", chapterId.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadProgress(reader)
            : null;
    }

    public async Task<MangaDexReadingProgress?> GetLatestReadingProgressAsync(
        string mangaId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return null;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT MangaId, ChapterId, LastPageIndex, TotalPages, IsCompleted, UpdatedAtUtc
            FROM MangaDexReadingProgress
            WHERE MangaId = @MangaId
            ORDER BY UpdatedAtUtc DESC
            LIMIT 1;
            """);
        command.AddParam("@MangaId", mangaId.Trim());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadProgress(reader)
            : null;
    }

    public async Task UpsertReadingProgressAsync(
        MangaDexReadingProgress progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (string.IsNullOrWhiteSpace(progress.MangaId) || string.IsNullOrWhiteSpace(progress.ChapterId))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO MangaDexReadingProgress (
                MangaId, ChapterId, LastPageIndex, TotalPages, IsCompleted, UpdatedAtUtc
            )
            VALUES (
                @MangaId, @ChapterId, @LastPageIndex, @TotalPages, @IsCompleted, @UpdatedAtUtc
            )
            ON CONFLICT(MangaId, ChapterId) DO UPDATE SET
                LastPageIndex = excluded.LastPageIndex,
                TotalPages = CASE WHEN excluded.TotalPages > 0 THEN excluded.TotalPages ELSE MangaDexReadingProgress.TotalPages END,
                IsCompleted = CASE WHEN MangaDexReadingProgress.IsCompleted = 1 THEN 1 ELSE excluded.IsCompleted END,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """);

        command.AddParam("@MangaId", progress.MangaId.Trim());
        command.AddParam("@ChapterId", progress.ChapterId.Trim());
        command.AddParam("@LastPageIndex", Math.Max(0, progress.LastPageIndex));
        command.AddParam("@TotalPages", Math.Max(0, progress.TotalPages));
        command.AddParam("@IsCompleted", progress.IsCompleted ? 1 : 0);
        command.AddParam("@UpdatedAtUtc", FormatUtc(progress.UpdatedAtUtc));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetChaptersCompletedAsync(
        string mangaId,
        IReadOnlyList<(string ChapterId, int TotalPages)> chapters,
        bool isCompleted,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId) || chapters.Count == 0)
        {
            return;
        }

        string normalizedMangaId = mangaId.Trim();
        string nowText = FormatUtc(DateTimeOffset.UtcNow);
        int completedFlag = isCompleted ? 1 : 0;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand(
            """
            INSERT INTO MangaDexReadingProgress (
                MangaId, ChapterId, LastPageIndex, TotalPages, IsCompleted, UpdatedAtUtc
            )
            VALUES (
                @MangaId, @ChapterId, @LastPageIndex, @TotalPages, @IsCompleted, @UpdatedAtUtc
            )
            ON CONFLICT(MangaId, ChapterId) DO UPDATE SET
                LastPageIndex = CASE
                    WHEN excluded.IsCompleted = 1 AND excluded.TotalPages > 0 THEN excluded.TotalPages - 1
                    WHEN excluded.IsCompleted = 0 THEN 0
                    ELSE MangaDexReadingProgress.LastPageIndex
                END,
                TotalPages = CASE WHEN excluded.TotalPages > 0 THEN excluded.TotalPages ELSE MangaDexReadingProgress.TotalPages END,
                IsCompleted = excluded.IsCompleted,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """,
            transaction);

        SqliteParameter mangaParam = command.Parameters.Add("@MangaId", SqliteType.Text);
        SqliteParameter chapterParam = command.Parameters.Add("@ChapterId", SqliteType.Text);
        SqliteParameter lastPageParam = command.Parameters.Add("@LastPageIndex", SqliteType.Integer);
        SqliteParameter totalPagesParam = command.Parameters.Add("@TotalPages", SqliteType.Integer);
        SqliteParameter completedParam = command.Parameters.Add("@IsCompleted", SqliteType.Integer);
        SqliteParameter updatedParam = command.Parameters.Add("@UpdatedAtUtc", SqliteType.Text);

        mangaParam.Value = normalizedMangaId;
        completedParam.Value = completedFlag;
        updatedParam.Value = nowText;

        foreach ((string chapterId, int totalPages) in chapters)
        {
            if (string.IsNullOrWhiteSpace(chapterId))
            {
                continue;
            }

            int safeTotal = Math.Max(0, totalPages);
            chapterParam.Value = chapterId.Trim();
            totalPagesParam.Value = safeTotal;
            lastPageParam.Value = isCompleted && safeTotal > 0 ? safeTotal - 1 : 0;

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MangaDexUpdateEntry>> GetRecentUpdatesAsync(
        int limit = 150,
        CancellationToken cancellationToken = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 500);
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT ChapterId, MangaId, MangaTitle, MangaCoverUrl, Volume, ChapterNumber,
                   ChapterTitle, TranslatedLanguage, ScanlationGroup, PageCount,
                   ExternalUrl, PublishAtUtc, CheckedAtUtc
            FROM MangaDexUpdateFeed
            ORDER BY PublishAtUtc DESC, ChapterId ASC
            LIMIT @Limit;
            """);
        command.AddParam("@Limit", safeLimit);

        var results = new List<MangaDexUpdateEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadUpdateEntry(reader));
        }

        return results;
    }

    public async Task ReplaceUpdatesForMangaAsync(
        string mangaId,
        IReadOnlyList<MangaDexUpdateEntry> entries,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return;
        }

        string normalizedMangaId = mangaId.Trim();
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var deleteCmd = connection.CreateCommand(
            "DELETE FROM MangaDexUpdateFeed WHERE MangaId = @MangaId;",
            transaction))
        {
            deleteCmd.AddParam("@MangaId", normalizedMangaId);
            await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (entries.Count > 0)
        {
            await using var insertCmd = connection.CreateCommand(
                """
                INSERT INTO MangaDexUpdateFeed (
                    ChapterId, MangaId, MangaTitle, MangaCoverUrl, Volume, ChapterNumber,
                    ChapterTitle, TranslatedLanguage, ScanlationGroup, PageCount,
                    ExternalUrl, PublishAtUtc, CheckedAtUtc
                )
                VALUES (
                    @ChapterId, @MangaId, @MangaTitle, @MangaCoverUrl, @Volume, @ChapterNumber,
                    @ChapterTitle, @TranslatedLanguage, @ScanlationGroup, @PageCount,
                    @ExternalUrl, @PublishAtUtc, @CheckedAtUtc
                )
                ON CONFLICT(ChapterId) DO UPDATE SET
                    MangaTitle = excluded.MangaTitle,
                    MangaCoverUrl = excluded.MangaCoverUrl,
                    Volume = excluded.Volume,
                    ChapterNumber = excluded.ChapterNumber,
                    ChapterTitle = excluded.ChapterTitle,
                    TranslatedLanguage = excluded.TranslatedLanguage,
                    ScanlationGroup = excluded.ScanlationGroup,
                    PageCount = excluded.PageCount,
                    ExternalUrl = excluded.ExternalUrl,
                    PublishAtUtc = excluded.PublishAtUtc,
                    CheckedAtUtc = excluded.CheckedAtUtc;
                """,
                transaction);

            SqliteParameter chId = insertCmd.Parameters.Add("@ChapterId", SqliteType.Text);
            SqliteParameter mId = insertCmd.Parameters.Add("@MangaId", SqliteType.Text);
            SqliteParameter mTitle = insertCmd.Parameters.Add("@MangaTitle", SqliteType.Text);
            SqliteParameter mCover = insertCmd.Parameters.Add("@MangaCoverUrl", SqliteType.Text);
            SqliteParameter vol = insertCmd.Parameters.Add("@Volume", SqliteType.Text);
            SqliteParameter chNum = insertCmd.Parameters.Add("@ChapterNumber", SqliteType.Text);
            SqliteParameter chTitle = insertCmd.Parameters.Add("@ChapterTitle", SqliteType.Text);
            SqliteParameter lang = insertCmd.Parameters.Add("@TranslatedLanguage", SqliteType.Text);
            SqliteParameter grp = insertCmd.Parameters.Add("@ScanlationGroup", SqliteType.Text);
            SqliteParameter pages = insertCmd.Parameters.Add("@PageCount", SqliteType.Integer);
            SqliteParameter extUrl = insertCmd.Parameters.Add("@ExternalUrl", SqliteType.Text);
            SqliteParameter pubAt = insertCmd.Parameters.Add("@PublishAtUtc", SqliteType.Text);
            SqliteParameter chkAt = insertCmd.Parameters.Add("@CheckedAtUtc", SqliteType.Text);

            foreach (MangaDexUpdateEntry entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.ChapterId))
                {
                    continue;
                }

                chId.Value = entry.ChapterId.Trim();
                mId.Value = normalizedMangaId;
                mTitle.Value = entry.MangaTitle;
                mCover.Value = (object?)entry.MangaCoverUrl ?? DBNull.Value;
                vol.Value = (object?)entry.Volume ?? DBNull.Value;
                chNum.Value = (object?)entry.ChapterNumber ?? DBNull.Value;
                chTitle.Value = (object?)entry.ChapterTitle ?? DBNull.Value;
                lang.Value = entry.TranslatedLanguage;
                grp.Value = (object?)entry.ScanlationGroup ?? DBNull.Value;
                pages.Value = Math.Max(0, entry.PageCount);
                extUrl.Value = (object?)entry.ExternalUrl ?? DBNull.Value;
                pubAt.Value = FormatUtc(entry.PublishAtUtc);
                chkAt.Value = FormatUtc(entry.CheckedAtUtc);

                await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<string>> GetUpdateChapterIdsForMangaAsync(
        string mangaId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mangaId))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "SELECT ChapterId FROM MangaDexUpdateFeed WHERE MangaId = @MangaId;");
        command.AddParam("@MangaId", mangaId.Trim());

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    private static MangaDexSavedMangaRecord ReadSavedManga(SqliteDataReader reader) => new(
        MangaId: reader.GetString(0),
        Title: reader.GetString(1),
        Author: reader.GetNullableString(2),
        Artist: reader.GetNullableString(3),
        CoverFileName: reader.GetNullableString(4),
        CoverUrl: reader.GetNullableString(5),
        Status: reader.GetNullableString(6),
        ContentRating: reader.GetNullableString(7),
        Year: reader.GetNullableInt32(8),
        Description: reader.GetNullableString(9),
        SavedAtUtc: ParseUtc(reader.GetNullableString(10)),
        LastCheckedAtUtc: ParseNullableUtc(reader.GetNullableString(11)),
        LatestChapterId: reader.GetNullableString(12),
        LatestChapterNumber: reader.GetNullableString(13),
        LatestChapterTitle: reader.GetNullableString(14),
        LatestChapterPublishAtUtc: ParseNullableUtc(reader.GetNullableString(15)),
        UnreadCount: Math.Max(0, reader.GetInt32(16)),
        AutoDownloadUpdates: reader.GetInt32(17) != 0);

    private static MangaDexReadingProgress ReadProgress(SqliteDataReader reader) => new(
        MangaId: reader.GetString(0),
        ChapterId: reader.GetString(1),
        LastPageIndex: Math.Max(0, reader.GetInt32(2)),
        TotalPages: Math.Max(0, reader.GetInt32(3)),
        IsCompleted: reader.GetInt32(4) != 0,
        UpdatedAtUtc: ParseUtc(reader.GetNullableString(5)));

    private static MangaDexUpdateEntry ReadUpdateEntry(SqliteDataReader reader) => new(
        ChapterId: reader.GetString(0),
        MangaId: reader.GetString(1),
        MangaTitle: reader.GetString(2),
        MangaCoverUrl: reader.GetNullableString(3),
        Volume: reader.GetNullableString(4),
        ChapterNumber: reader.GetNullableString(5),
        ChapterTitle: reader.GetNullableString(6),
        TranslatedLanguage: reader.GetString(7),
        ScanlationGroup: reader.GetNullableString(8),
        PageCount: Math.Max(0, reader.GetInt32(9)),
        ExternalUrl: reader.GetNullableString(10),
        PublishAtUtc: ParseUtc(reader.GetNullableString(11)),
        CheckedAtUtc: ParseUtc(reader.GetNullableString(12)));

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string? FormatNullableUtc(DateTimeOffset? value) =>
        value.HasValue ? FormatUtc(value.Value) : null;

    private static DateTimeOffset ParseUtc(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.UtcNow;

    private static DateTimeOffset? ParseNullableUtc(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : null;
}
