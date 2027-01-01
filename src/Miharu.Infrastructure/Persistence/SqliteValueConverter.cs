using System.Globalization;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// Shared AOT-safe GUID and ISO-8601 UTC timestamp conversion helpers for SQLite repositories.
/// </summary>
internal static class SqliteValueConverter
{
    public static string FormatGuid(Guid value) => value.ToString("D");

    public static Guid ParseGuid(string value) => Guid.Parse(value);

    public static Guid ParseGuidOrFallback(string? value, Guid fallback) =>
        Guid.TryParse(value, out Guid parsed) ? parsed : fallback;

    public static string FormatTimestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static string? FormatNullableTimestamp(DateTimeOffset? value) =>
        value.HasValue ? FormatTimestamp(value.Value) : null;

    public static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public static DateTimeOffset ParseTimestampOrDefault(string? value, DateTimeOffset fallback) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : fallback;

    public static DateTimeOffset? ParseNullableTimestamp(string? value) =>
        string.IsNullOrEmpty(value) ? null : ParseTimestamp(value);

    public static DateTimeOffset? TryParseNullableTimestamp(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : null;
}
