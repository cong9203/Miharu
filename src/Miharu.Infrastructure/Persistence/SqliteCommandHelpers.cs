using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Miharu.Infrastructure.Persistence;

/// <summary>
/// AOT-safe helpers for parameterized <see cref="SqliteCommand"/> execution and nullable
/// <see cref="SqliteDataReader"/> column extraction without reflection or runtime code generation.
/// </summary>
internal static class SqliteCommandHelpers
{
    public static SqliteCommand CreateCommand(
        this SqliteConnection connection,
        string sql,
        DbTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction as SqliteTransaction;
        return command;
    }

    public static SqliteCommand AddParam(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static async Task<int> ExecuteNonQueryAsync(
        this SqliteConnection connection,
        string sql,
        DbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand(sql, transaction);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string? GetNullableString(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static int? GetNullableInt32(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    public static long? GetNullableInt64(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    public static double? GetNullableDouble(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
}
