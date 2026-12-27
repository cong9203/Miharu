using System.Globalization;
using Miharu.Core.Pixiv;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Direct <c>Microsoft.Data.Sqlite</c> repository for app-local Pixiv Saved Artworks, Saved Artists,
/// and Favorite Tags. Strictly isolated from offline library tables.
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
        await using var command = connection.CreateCommand(
            """
            SELECT ArtworkId, Title, ArtistId, ArtistName, ThumbnailUrl, PageCount, XRestrict, SavedAtUtc
            FROM PixivSavedArtworks
            ORDER BY SavedAtUtc DESC, ArtworkId DESC;
            """);

        var results = new List<PixivSavedArtworkRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PixivSavedArtworkRecord(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetString(3),
                reader.GetString(4),
                Math.Max(1, reader.GetInt32(5)),
                reader.GetInt32(6),
                ParseUtc(reader.GetNullableString(7))));
        }

        return results;
    }

    public async Task<IReadOnlySet<long>> GetSavedArtworkIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("SELECT ArtworkId FROM PixivSavedArtworks;");

        var ids = new HashSet<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    public async Task<bool> IsArtworkSavedAsync(long artworkId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "SELECT COUNT(1) FROM PixivSavedArtworks WHERE ArtworkId = @ArtworkId;");
        command.AddParam("@ArtworkId", artworkId);

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture) > 0;
    }

    public async Task SaveArtworkAsync(PixivSavedArtworkRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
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
            """);

        command.AddParam("@ArtworkId", record.ArtworkId);
        command.AddParam("@Title", record.Title);
        command.AddParam("@ArtistId", record.ArtistId);
        command.AddParam("@ArtistName", record.ArtistName);
        command.AddParam("@ThumbnailUrl", record.ThumbnailUrl);
        command.AddParam("@PageCount", Math.Max(1, record.PageCount));
        command.AddParam("@XRestrict", record.XRestrict);
        command.AddParam("@SavedAtUtc", record.SavedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveSavedArtworkAsync(long artworkId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "DELETE FROM PixivSavedArtworks WHERE ArtworkId = @ArtworkId;");
        command.AddParam("@ArtworkId", artworkId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PixivSavedArtistRecord>> GetSavedArtistsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT ArtistId, Name, Account, AvatarUrl, SavedAtUtc
            FROM PixivSavedArtists
            ORDER BY SavedAtUtc DESC, ArtistId DESC;
            """);

        var results = new List<PixivSavedArtistRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PixivSavedArtistRecord(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetNullableString(3),
                ParseUtc(reader.GetNullableString(4))));
        }

        return results;
    }

    public async Task<IReadOnlySet<long>> GetSavedArtistIdsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("SELECT ArtistId FROM PixivSavedArtists;");

        var ids = new HashSet<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    public async Task<bool> IsArtistSavedAsync(long artistId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "SELECT COUNT(1) FROM PixivSavedArtists WHERE ArtistId = @ArtistId;");
        command.AddParam("@ArtistId", artistId);

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture) > 0;
    }

    public async Task SaveArtistAsync(PixivSavedArtistRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO PixivSavedArtists (ArtistId, Name, Account, AvatarUrl, SavedAtUtc)
            VALUES (@ArtistId, @Name, @Account, @AvatarUrl, @SavedAtUtc)
            ON CONFLICT(ArtistId) DO UPDATE SET
                Name = excluded.Name,
                Account = excluded.Account,
                AvatarUrl = excluded.AvatarUrl,
                SavedAtUtc = excluded.SavedAtUtc;
            """);

        command.AddParam("@ArtistId", record.ArtistId);
        command.AddParam("@Name", record.Name);
        command.AddParam("@Account", record.Account);
        command.AddParam("@AvatarUrl", record.AvatarUrl);
        command.AddParam("@SavedAtUtc", record.SavedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveSavedArtistAsync(long artistId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "DELETE FROM PixivSavedArtists WHERE ArtistId = @ArtistId;");
        command.AddParam("@ArtistId", artistId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PixivFavoriteTagRecord>> GetFavoriteTagsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT TagName, TranslatedName, AddedAtUtc
            FROM PixivFavoriteTags
            ORDER BY AddedAtUtc DESC, TagName COLLATE NOCASE ASC;
            """);

        var results = new List<PixivFavoriteTagRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PixivFavoriteTagRecord(
                reader.GetString(0),
                reader.GetNullableString(1),
                ParseUtc(reader.GetNullableString(2))));
        }

        return results;
    }

    public async Task<IReadOnlySet<string>> GetFavoriteTagNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand("SELECT TagName FROM PixivFavoriteTags;");

        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tags.Add(reader.GetString(0));
        }

        return tags;
    }

    public async Task<bool> IsTagFavoritedAsync(string tagName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "SELECT COUNT(1) FROM PixivFavoriteTags WHERE TagName = @TagName COLLATE NOCASE;");
        command.AddParam("@TagName", tagName.Trim());

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture) > 0;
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
        await using var command = connection.CreateCommand(
            """
            INSERT INTO PixivFavoriteTags (TagName, TranslatedName, AddedAtUtc)
            VALUES (@TagName, @TranslatedName, @AddedAtUtc)
            ON CONFLICT(TagName) DO UPDATE SET
                TranslatedName = COALESCE(excluded.TranslatedName, PixivFavoriteTags.TranslatedName),
                AddedAtUtc = excluded.AddedAtUtc;
            """);

        command.AddParam("@TagName", normalized);
        command.AddParam("@TranslatedName", string.IsNullOrWhiteSpace(record.TranslatedName) ? null : record.TranslatedName.Trim());
        command.AddParam("@AddedAtUtc", record.AddedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveFavoriteTagAsync(string tagName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "DELETE FROM PixivFavoriteTags WHERE TagName = @TagName COLLATE NOCASE;");
        command.AddParam("@TagName", tagName.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DateTimeOffset ParseUtc(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.UtcNow;
}
