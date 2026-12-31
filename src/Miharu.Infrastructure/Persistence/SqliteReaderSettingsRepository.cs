using System.Globalization;
using Microsoft.Data.Sqlite;
using Miharu.Core.Abstractions;
using Miharu.Core.Models;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Direct <see cref="Microsoft.Data.Sqlite"/> persistence for per-item Reader settings
/// (Local Library series and Saved Pixiv artworks) and the last-read item state (zero reflection).
/// </summary>
public sealed class SqliteReaderSettingsRepository : IReaderSettingsRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteReaderSettingsRepository(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<ReaderItemSettings?> GetReaderItemSettingsAsync(
        ReaderItemSourceKind sourceKind,
        string itemKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemKey))
        {
            return null;
        }

        string trimmedKey = itemKey.Trim();

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT SourceKind, ItemKey, ReadingMode, ReadingDirection, FitMode,
                   OffsetFirstPage, AutoCropWhiteMargins, IsGrayscale,
                   Brightness, Saturation, Contrast, Sepia, Hue, UpdatedAtUtc, PageTransition
            FROM ReaderItemSettings
            WHERE SourceKind = @SourceKind AND ItemKey = @ItemKey;
            """);
        command.AddParam("@SourceKind", (int)sourceKind);
        command.AddParam("@ItemKey", trimmedKey);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return ReadReaderItemSettings(reader);
    }

    public async Task UpsertReaderItemSettingsAsync(
        ReaderItemSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ReaderItemSettings clean = settings.Sanitize();
        if (string.IsNullOrWhiteSpace(clean.ItemKey))
        {
            throw new ArgumentException("ItemKey must not be empty.", nameof(settings));
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO ReaderItemSettings (
                SourceKind, ItemKey, ReadingMode, ReadingDirection, FitMode,
                OffsetFirstPage, AutoCropWhiteMargins, IsGrayscale,
                Brightness, Saturation, Contrast, Sepia, Hue, UpdatedAtUtc, PageTransition
            )
            VALUES (
                @SourceKind, @ItemKey, @ReadingMode, @ReadingDirection, @FitMode,
                @OffsetFirstPage, @AutoCropWhiteMargins, @IsGrayscale,
                @Brightness, @Saturation, @Contrast, @Sepia, @Hue, @UpdatedAtUtc, @PageTransition
            )
            ON CONFLICT(SourceKind, ItemKey) DO UPDATE SET
                ReadingMode = excluded.ReadingMode,
                ReadingDirection = excluded.ReadingDirection,
                FitMode = excluded.FitMode,
                OffsetFirstPage = excluded.OffsetFirstPage,
                AutoCropWhiteMargins = excluded.AutoCropWhiteMargins,
                IsGrayscale = excluded.IsGrayscale,
                Brightness = excluded.Brightness,
                Saturation = excluded.Saturation,
                Contrast = excluded.Contrast,
                Sepia = excluded.Sepia,
                Hue = excluded.Hue,
                UpdatedAtUtc = excluded.UpdatedAtUtc,
                PageTransition = excluded.PageTransition;
            """);

        command.AddParam("@SourceKind", (int)clean.SourceKind);
        command.AddParam("@ItemKey", clean.ItemKey);
        command.AddParam("@ReadingMode", (int)clean.ReadingMode);
        command.AddParam("@ReadingDirection", (int)clean.ReadingDirection);
        command.AddParam("@FitMode", (int)clean.FitMode);
        command.AddParam("@OffsetFirstPage", clean.OffsetFirstPage ? 1 : 0);
        command.AddParam("@AutoCropWhiteMargins", clean.AutoCropWhiteMargins ? 1 : 0);
        command.AddParam("@IsGrayscale", clean.ColorFilter.IsGrayscale ? 1 : 0);
        command.AddParam("@Brightness", clean.ColorFilter.Brightness);
        command.AddParam("@Saturation", clean.ColorFilter.Saturation);
        command.AddParam("@Contrast", clean.ColorFilter.Contrast);
        command.AddParam("@Sepia", clean.ColorFilter.Sepia);
        command.AddParam("@Hue", clean.ColorFilter.Hue);
        command.AddParam("@UpdatedAtUtc", clean.UpdatedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        command.AddParam("@PageTransition", (int)clean.PageTransition);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteReaderItemSettingsAsync(
        ReaderItemSourceKind sourceKind,
        string itemKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(itemKey))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            "DELETE FROM ReaderItemSettings WHERE SourceKind = @SourceKind AND ItemKey = @ItemKey;");
        command.AddParam("@SourceKind", (int)sourceKind);
        command.AddParam("@ItemKey", itemKey.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<LastReadState?> GetLastReadStateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            SELECT SourceType, ItemKey, ChapterKey, PageIndex, UpdatedAtUtc
            FROM ReaderLastReadState
            WHERE Id = 1;
            """);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int sourceRaw = reader.GetInt32(0);
        LastReadSourceType sourceType = Enum.IsDefined(typeof(LastReadSourceType), sourceRaw)
            ? (LastReadSourceType)sourceRaw
            : LastReadSourceType.Library;

        string itemKey = reader.GetString(1);
        string? chapterKey = reader.GetNullableString(2);
        int pageIndex = Math.Max(0, reader.GetInt32(3));
        DateTimeOffset updatedAt = ParseTimestamp(reader.GetString(4));

        return new LastReadState(sourceType, itemKey, chapterKey, pageIndex, updatedAt);
    }

    public async Task UpsertLastReadStateAsync(LastReadState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(state.ItemKey))
        {
            return;
        }

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO ReaderLastReadState (Id, SourceType, ItemKey, ChapterKey, PageIndex, UpdatedAtUtc)
            VALUES (1, @SourceType, @ItemKey, @ChapterKey, @PageIndex, @UpdatedAtUtc)
            ON CONFLICT(Id) DO UPDATE SET
                SourceType = excluded.SourceType,
                ItemKey = excluded.ItemKey,
                ChapterKey = excluded.ChapterKey,
                PageIndex = excluded.PageIndex,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """);

        command.AddParam("@SourceType", (int)state.SourceType);
        command.AddParam("@ItemKey", state.ItemKey.Trim());
        command.AddParam("@ChapterKey", string.IsNullOrWhiteSpace(state.ChapterKey) ? null : state.ChapterKey.Trim());
        command.AddParam("@PageIndex", Math.Max(0, state.PageIndex));
        command.AddParam("@UpdatedAtUtc", state.UpdatedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ReaderItemSettings ReadReaderItemSettings(SqliteDataReader reader)
    {
        var filter = new ReaderColorFilterSettings(
            IsGrayscale: reader.GetInt64(7) != 0,
            Brightness: reader.GetDouble(8),
            Saturation: reader.GetDouble(9),
            Contrast: reader.GetDouble(10),
            Sepia: reader.GetDouble(11),
            Hue: reader.GetDouble(12));

        var settings = new ReaderItemSettings(
            SourceKind: (ReaderItemSourceKind)reader.GetInt32(0),
            ItemKey: reader.GetString(1),
            ReadingMode: (ReadingMode)reader.GetInt32(2),
            ReadingDirection: (ReadingDirection)reader.GetInt32(3),
            FitMode: (ReaderFitPreference)reader.GetInt32(4),
            OffsetFirstPage: reader.GetInt64(5) != 0,
            AutoCropWhiteMargins: reader.GetInt64(6) != 0,
            ColorFilter: filter,
            UpdatedAtUtc: ParseTimestamp(reader.GetString(13)),
            PageTransition: (PageTransitionMode)reader.GetInt32(14));

        return settings.Sanitize();
    }

    private static DateTimeOffset ParseTimestamp(string raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTimeOffset.UtcNow;
}
