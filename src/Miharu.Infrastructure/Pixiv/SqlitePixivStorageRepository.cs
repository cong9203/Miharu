using System.Globalization;
using Dapper;
using Miharu.Core.Pixiv;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// SQLite/Dapper repository for app-local Pixiv Saved Artworks, Saved Artists, and Favorite Tags.
/// Strictly isolated from offline library tables.
/// </summary>
public sealed class SqlitePixivStorageRepository : IPixivStorageRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqlitePixivStorageRepository(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<PixivSavedArtworkRecord>> GetSavedArtworksAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<SavedArtworkRow>(new CommandDefinition(
            """
            SELECT ArtworkId, Title, ArtistId, ArtistName, ThumbnailUrl, PageCount, XRestrict, SavedAtUtc
            FROM PixivSavedArtworks
            ORDER BY SavedAtUtc DESC, ArtworkId DESC;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => new PixivSavedArtworkRecord(
            r.ArtworkId,
            r.Title,
            r.ArtistId,
            r.ArtistName,
            r.ThumbnailUrl,
            Math.Max(1, r.PageCount),
            r.XRestrict,
            ParseUtc(r.SavedAtUtc))).ToList();
    }

    public async Task<IReadOnlySet<long>> GetSavedArtworkIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var ids = await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT ArtworkId FROM PixivSavedArtworks;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return ids.ToHashSet();
    }

    public async Task<bool> IsArtworkSavedAsync(long artworkId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        int count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM PixivSavedArtworks WHERE ArtworkId = @ArtworkId;",
            new { ArtworkId = artworkId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return count > 0;
    }

    public async Task SaveArtworkAsync(PixivSavedArtworkRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO PixivSavedArtworks (ArtworkId, Title, ArtistId, ArtistName, ThumbnailUrl, PageCount, XRestrict, SavedAtUtc)
            VALUES (@ArtworkId, @Title, @ArtistId, @ArtistName, @ThumbnailUrl, @PageCount, @XRestrict, @SavedAtUtc)
            ON CONFLICT(ArtworkId) DO UPDATE SET
                Title = excluded.Title,
                ArtistId = excluded.ArtistId,
                ArtistName = excluded.ArtistName,
                ThumbnailUrl = excluded.ThumbnailUrl,
                PageCount = excluded.PageCount,
                XRestrict = excluded.XRestrict,
                SavedAtUtc = excluded.SavedAtUtc;
            """,
            new
            {
                record.ArtworkId,
                record.Title,
                record.ArtistId,
                record.ArtistName,
                record.ThumbnailUrl,
                PageCount = Math.Max(1, record.PageCount),
                record.XRestrict,
                SavedAtUtc = record.SavedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task RemoveSavedArtworkAsync(long artworkId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM PixivSavedArtworks WHERE ArtworkId = @ArtworkId;",
            new { ArtworkId = artworkId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PixivSavedArtistRecord>> GetSavedArtistsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<SavedArtistRow>(new CommandDefinition(
            """
            SELECT ArtistId, Name, Account, AvatarUrl, SavedAtUtc
            FROM PixivSavedArtists
            ORDER BY SavedAtUtc DESC, ArtistId DESC;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => new PixivSavedArtistRecord(
            r.ArtistId,
            r.Name,
            r.Account,
            r.AvatarUrl,
            ParseUtc(r.SavedAtUtc))).ToList();
    }

    public async Task<IReadOnlySet<long>> GetSavedArtistIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var ids = await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT ArtistId FROM PixivSavedArtists;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return ids.ToHashSet();
    }

    public async Task<bool> IsArtistSavedAsync(long artistId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        int count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM PixivSavedArtists WHERE ArtistId = @ArtistId;",
            new { ArtistId = artistId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return count > 0;
    }

    public async Task SaveArtistAsync(PixivSavedArtistRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO PixivSavedArtists (ArtistId, Name, Account, AvatarUrl, SavedAtUtc)
            VALUES (@ArtistId, @Name, @Account, @AvatarUrl, @SavedAtUtc)
            ON CONFLICT(ArtistId) DO UPDATE SET
                Name = excluded.Name,
                Account = excluded.Account,
                AvatarUrl = excluded.AvatarUrl,
                SavedAtUtc = excluded.SavedAtUtc;
            """,
            new
            {
                record.ArtistId,
                record.Name,
                record.Account,
                record.AvatarUrl,
                SavedAtUtc = record.SavedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task RemoveSavedArtistAsync(long artistId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM PixivSavedArtists WHERE ArtistId = @ArtistId;",
            new { ArtistId = artistId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PixivFavoriteTagRecord>> GetFavoriteTagsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<FavoriteTagRow>(new CommandDefinition(
            """
            SELECT TagName, TranslatedName, AddedAtUtc
            FROM PixivFavoriteTags
            ORDER BY AddedAtUtc DESC, TagName COLLATE NOCASE ASC;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rows.Select(static r => new PixivFavoriteTagRecord(
            r.TagName,
            r.TranslatedName,
            ParseUtc(r.AddedAtUtc))).ToList();
    }

    public async Task<IReadOnlySet<string>> GetFavoriteTagNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var tags = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT TagName FROM PixivFavoriteTags;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return new HashSet<string>(tags, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<bool> IsTagFavoritedAsync(string tagName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        int count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM PixivFavoriteTags WHERE TagName = @TagName COLLATE NOCASE;",
            new { TagName = tagName.Trim() },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return count > 0;
    }

    public async Task AddFavoriteTagAsync(PixivFavoriteTagRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        string normalized = record.TagName.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO PixivFavoriteTags (TagName, TranslatedName, AddedAtUtc)
            VALUES (@TagName, @TranslatedName, @AddedAtUtc)
            ON CONFLICT(TagName) DO UPDATE SET
                TranslatedName = COALESCE(excluded.TranslatedName, PixivFavoriteTags.TranslatedName),
                AddedAtUtc = excluded.AddedAtUtc;
            """,
            new
            {
                TagName = normalized,
                TranslatedName = string.IsNullOrWhiteSpace(record.TranslatedName) ? null : record.TranslatedName.Trim(),
                AddedAtUtc = record.AddedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task RemoveFavoriteTagAsync(string tagName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM PixivFavoriteTags WHERE TagName = @TagName COLLATE NOCASE;",
            new { TagName = tagName.Trim() },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static DateTimeOffset ParseUtc(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.UtcNow;

    private sealed class SavedArtworkRow
    {
        public long ArtworkId { get; set; }
        public string Title { get; set; } = string.Empty;
        public long ArtistId { get; set; }
        public string ArtistName { get; set; } = string.Empty;
        public string ThumbnailUrl { get; set; } = string.Empty;
        public int PageCount { get; set; }
        public int XRestrict { get; set; }
        public string SavedAtUtc { get; set; } = string.Empty;
    }

    private sealed class SavedArtistRow
    {
        public long ArtistId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Account { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public string SavedAtUtc { get; set; } = string.Empty;
    }

    private sealed class FavoriteTagRow
    {
        public string TagName { get; set; } = string.Empty;
        public string? TranslatedName { get; set; }
        public string AddedAtUtc { get; set; } = string.Empty;
    }
}
