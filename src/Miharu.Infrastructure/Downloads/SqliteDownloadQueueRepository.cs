using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Miharu.Core.Downloads;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Infrastructure.Downloads;

/// <summary>
/// Direct <see cref="Microsoft.Data.Sqlite"/> persistence repository for <c>DownloadJobs</c>
/// (<c>v007_DownloaderQueue</c>) with zero reflection for full Native AOT compatibility.
/// </summary>
public sealed class SqliteDownloadQueueRepository : IDownloadQueueRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteDownloadQueueRepository(SqliteConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<DownloadJob>> GetAllJobsAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            SELECT
                Id, SourceKind, SourceUrl, Title, Artist, TagsJson, ThumbnailPath,
                WorkingDirectory, OutputPath, Status, TotalPages, CompletedPages,
                DownloadedBytes, ErrorMessage, ExternalItemId, ChapterLabel,
                SiteName, Summary, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc, QueuePriority
            FROM DownloadJobs
            ORDER BY CreatedAtUtc DESC;
            """);

        var results = new List<DownloadJob>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadJob(reader));
        }

        return results;
    }

    public async Task<DownloadJob?> GetJobByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            SELECT
                Id, SourceKind, SourceUrl, Title, Artist, TagsJson, ThumbnailPath,
                WorkingDirectory, OutputPath, Status, TotalPages, CompletedPages,
                DownloadedBytes, ErrorMessage, ExternalItemId, ChapterLabel,
                SiteName, Summary, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc, QueuePriority
            FROM DownloadJobs
            WHERE Id = @Id
            LIMIT 1;
            """);
        command.AddParam("@Id", id.ToString("D"));

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadJob(reader)
            : null;
    }

    public async Task InsertJobAsync(DownloadJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            INSERT INTO DownloadJobs (
                Id, SourceKind, SourceUrl, Title, Artist, TagsJson, ThumbnailPath,
                WorkingDirectory, OutputPath, Status, TotalPages, CompletedPages,
                DownloadedBytes, ErrorMessage, ExternalItemId, ChapterLabel,
                SiteName, Summary, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc, QueuePriority
            )
            VALUES (
                @Id, @SourceKind, @SourceUrl, @Title, @Artist, @TagsJson, @ThumbnailPath,
                @WorkingDirectory, @OutputPath, @Status, @TotalPages, @CompletedPages,
                @DownloadedBytes, @ErrorMessage, @ExternalItemId, @ChapterLabel,
                @SiteName, @Summary, @CreatedAtUtc, @UpdatedAtUtc, @CompletedAtUtc, @QueuePriority
            );
            """);

        BindJobParameters(command, job);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateJobAsync(DownloadJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            UPDATE DownloadJobs
            SET
                SourceKind = @SourceKind,
                SourceUrl = @SourceUrl,
                Title = @Title,
                Artist = @Artist,
                TagsJson = @TagsJson,
                ThumbnailPath = @ThumbnailPath,
                WorkingDirectory = @WorkingDirectory,
                OutputPath = @OutputPath,
                Status = @Status,
                TotalPages = @TotalPages,
                CompletedPages = @CompletedPages,
                DownloadedBytes = @DownloadedBytes,
                ErrorMessage = @ErrorMessage,
                ExternalItemId = @ExternalItemId,
                ChapterLabel = @ChapterLabel,
                SiteName = @SiteName,
                Summary = @Summary,
                UpdatedAtUtc = @UpdatedAtUtc,
                CompletedAtUtc = @CompletedAtUtc,
                QueuePriority = @QueuePriority
            WHERE Id = @Id;
            """);

        BindJobParameters(command, job);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateJobPriorityAsync(
        Guid id,
        int queuePriority,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            UPDATE DownloadJobs
            SET QueuePriority = @QueuePriority,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """);

        command.AddParam("@Id", id.ToString("D"));
        command.AddParam("@QueuePriority", queuePriority);
        command.AddParam("@UpdatedAtUtc", updatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> TransitionInterruptedJobsToPausedAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand(
            """
            UPDATE DownloadJobs
            SET Status = @Paused,
                UpdatedAtUtc = @NowUtc
            WHERE Status IN (@Downloading, @Packaging);
            """);

        command.AddParam("@Paused", (int)DownloadJobStatus.Paused);
        command.AddParam("@Downloading", (int)DownloadJobStatus.Downloading);
        command.AddParam("@Packaging", (int)DownloadJobStatus.Packaging);
        command.AddParam("@NowUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteJobAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand("DELETE FROM DownloadJobs WHERE Id = @Id;");
        command.AddParam("@Id", id.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteCompletedJobsAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand("DELETE FROM DownloadJobs WHERE Status = @Completed;");
        command.AddParam("@Completed", (int)DownloadJobStatus.Completed);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindJobParameters(SqliteCommand command, DownloadJob job)
    {
        command.AddParam("@Id", job.Id.ToString("D"));
        command.AddParam("@SourceKind", (int)job.SourceKind);
        command.AddParam("@SourceUrl", job.SourceUrl);
        command.AddParam("@Title", job.Title);
        command.AddParam("@Artist", job.Artist);
        command.AddParam("@TagsJson", SerializeTags(job.Tags));
        command.AddParam("@ThumbnailPath", job.ThumbnailPath);
        command.AddParam("@WorkingDirectory", job.WorkingDirectory);
        command.AddParam("@OutputPath", job.OutputPath);
        command.AddParam("@Status", (int)job.Status);
        command.AddParam("@TotalPages", Math.Max(0, job.TotalPages));
        command.AddParam("@CompletedPages", Math.Max(0, job.CompletedPages));
        command.AddParam("@DownloadedBytes", Math.Max(0L, job.DownloadedBytes));
        command.AddParam("@ErrorMessage", job.ErrorMessage);
        command.AddParam("@ExternalItemId", job.ExternalItemId);
        command.AddParam("@ChapterLabel", job.ChapterLabel);
        command.AddParam("@SiteName", job.SiteName);
        command.AddParam("@Summary", job.Summary);
        command.AddParam("@CreatedAtUtc", job.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.AddParam("@UpdatedAtUtc", job.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.AddParam("@CompletedAtUtc", job.CompletedAtUtc?.ToString("O", CultureInfo.InvariantCulture));
        command.AddParam("@QueuePriority", job.QueuePriority);
    }

    private static DownloadJob ReadJob(SqliteDataReader reader)
    {
        Guid id = Guid.TryParse(reader.GetString(0), out Guid parsedId) ? parsedId : Guid.NewGuid();
        DownloadSourceKind sourceKind = Enum.IsDefined((DownloadSourceKind)reader.GetInt32(1))
            ? (DownloadSourceKind)reader.GetInt32(1)
            : DownloadSourceKind.GalleryDl;
        string sourceUrl = reader.GetString(2);
        string title = reader.GetString(3);
        string? artist = reader.GetNullableString(4);
        IReadOnlyList<string> tags = DeserializeTags(reader.GetNullableString(5));
        string? thumbnailPath = reader.GetNullableString(6);
        string workingDirectory = reader.GetString(7);
        string? outputPath = reader.GetNullableString(8);
        DownloadJobStatus status = Enum.IsDefined((DownloadJobStatus)reader.GetInt32(9))
            ? (DownloadJobStatus)reader.GetInt32(9)
            : DownloadJobStatus.Paused;
        int totalPages = reader.GetInt32(10);
        int completedPages = reader.GetInt32(11);
        long downloadedBytes = reader.GetInt64(12);
        string? errorMessage = reader.GetNullableString(13);
        string? externalItemId = reader.GetNullableString(14);
        string? chapterLabel = reader.GetNullableString(15);
        string? siteName = reader.GetNullableString(16);
        string? summary = reader.GetNullableString(17);
        DateTimeOffset createdAt = ParseTimestamp(reader.GetString(18));
        DateTimeOffset updatedAt = ParseTimestamp(reader.GetString(19));
        DateTimeOffset? completedAt = reader.GetNullableString(20) is { } completedRaw
            ? ParseTimestamp(completedRaw)
            : null;
        int queuePriority = reader.GetInt32(21);

        return new DownloadJob(
            Id: id,
            SourceKind: sourceKind,
            SourceUrl: sourceUrl,
            Title: title,
            Artist: artist,
            Tags: tags,
            ThumbnailPath: thumbnailPath,
            WorkingDirectory: workingDirectory,
            OutputPath: outputPath,
            Status: status,
            TotalPages: totalPages,
            CompletedPages: completedPages,
            DownloadedBytes: downloadedBytes,
            ErrorMessage: errorMessage,
            CreatedAtUtc: createdAt,
            UpdatedAtUtc: updatedAt,
            CompletedAtUtc: completedAt,
            ExternalItemId: externalItemId,
            ChapterLabel: chapterLabel,
            SiteName: siteName,
            Summary: summary,
            QueuePriority: queuePriority);
    }

    private static string? SerializeTags(IReadOnlyList<string>? tags)
    {
        if (tags is null || tags.Count == 0)
        {
            return null;
        }

        string[] array = tags as string[] ?? [.. tags];
        return JsonSerializer.Serialize(array, DownloadMetadataJsonContext.Default.StringArray);
    }

    private static IReadOnlyList<string> DeserializeTags(string? tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return [];
        }

        try
        {
            string[]? parsed = JsonSerializer.Deserialize(tagsJson, DownloadMetadataJsonContext.Default.StringArray);
            return parsed ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DateTimeOffset ParseTimestamp(string raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed)
            ? parsed
            : DateTimeOffset.UtcNow;
}

[JsonSerializable(typeof(string[]))]
internal sealed partial class DownloadMetadataJsonContext : JsonSerializerContext;
