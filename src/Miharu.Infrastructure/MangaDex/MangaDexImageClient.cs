using System.Net;
using Miharu.Core.MangaDex;

namespace Miharu.Infrastructure.MangaDex;

/// <summary>
/// HTTP image client for MangaDex cover art (<c>uploads.mangadex.org</c>) and MangaDex@Home
/// chapter pages, enforcing <c>User-Agent: Miharu/0.6.5</c> and atomic <c>.part</c> file downloads.
/// </summary>
public sealed class MangaDexImageClient : IMangaDexImageClient, IDisposable
{
    public const long MaxImageBytes = 50L * 1024L * 1024L;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private bool _disposed;

    public MangaDexImageClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                MaxConnectionsPerServer = 8
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(45)
            };
            _ownsHttpClient = true;
        }
    }

    public async Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", MangaDexApiClient.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "image/webp,image/png,image/jpeg,image/*,*/*;q=0.8");

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long contentLength && contentLength > MaxImageBytes)
        {
            throw new InvalidDataException($"MangaDex image exceeds the maximum allowed size ({contentLength} > {MaxImageBytes} bytes).");
        }

        var buffer = new MemoryStream();
        try
        {
            await using Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            byte[] chunk = new byte[65536];
            long totalBytes = 0;

            while (true)
            {
                int read = await networkStream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                totalBytes += read;
                if (totalBytes > MaxImageBytes)
                {
                    throw new InvalidDataException($"MangaDex image stream exceeds the maximum allowed size ({MaxImageBytes} bytes).");
                }

                buffer.Write(chunk, 0, read);
            }

            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    public async Task<long> DownloadImageToFileAsync(
        string imageUrl,
        string destinationPath,
        Action<long>? onBytesReceived = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string? parentDir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        string tempPath = $"{destinationPath}.{Guid.NewGuid():N}.part";
        long totalBytes = 0;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", MangaDexApiClient.UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "image/webp,image/png,image/jpeg,image/*,*/*;q=0.8");

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is long contentLength && contentLength > MaxImageBytes)
            {
                throw new InvalidDataException($"MangaDex image exceeds the maximum allowed size ({contentLength} > {MaxImageBytes} bytes).");
            }

            await using (Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[65536];
                while (true)
                {
                    int read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    totalBytes += read;
                    if (totalBytes > MaxImageBytes)
                    {
                        throw new InvalidDataException($"MangaDex image download exceeds the maximum allowed size ({MaxImageBytes} bytes).");
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    onBytesReceived?.Invoke(read);
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
            return totalBytes;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of interrupted partial file.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
