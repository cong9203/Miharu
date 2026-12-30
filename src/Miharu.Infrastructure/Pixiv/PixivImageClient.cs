using Miharu.Core.Pixiv;

namespace Miharu.Infrastructure.Pixiv;

/// <summary>
/// Streams Pixiv CDN (<c>i.pximg.net</c>) images with the required <c>Referer</c> header into a
/// bounded seekable in-memory stream suitable for off-thread <c>SkiaSharp</c> / Avalonia decoding.
/// </summary>
public sealed class PixivImageClient : IPixivImageClient, IDisposable
{
    private const long MaxImageBytes = 50L * 1024L * 1024L;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private bool _disposed;

    public PixivImageClient(HttpClient? httpClient = null)
    {
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<Stream> OpenImageStreamAsync(string imageUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
        request.Headers.TryAddWithoutValidation("Referer", PixivApiConstants.AppApiReferer);
        request.Headers.TryAddWithoutValidation("User-Agent", PixivApiConstants.AppUserAgent);

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        long? contentLength = response.Content.Headers.ContentLength;
        if (contentLength.HasValue && contentLength.Value > MaxImageBytes)
        {
            throw new InvalidDataException($"Image size ({contentLength.Value} bytes) exceeds safety limit.");
        }

        await using Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        int initialCapacity = contentLength is > 0 and <= int.MaxValue
            ? (int)Math.Min(contentLength.Value, 4 * 1024 * 1024)
            : 64 * 1024;

        var memoryStream = new MemoryStream(initialCapacity);
        try
        {
            byte[] buffer = new byte[16 * 1024];
            long totalRead = 0;
            int read;
            while ((read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > MaxImageBytes)
                {
                    throw new InvalidDataException("Image stream exceeded maximum allowed size.");
                }

                memoryStream.Write(buffer, 0, read);
            }

            memoryStream.Position = 0;
            return memoryStream;
        }
        catch
        {
            memoryStream.Dispose();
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

        string? directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
        request.Headers.TryAddWithoutValidation("Referer", PixivApiConstants.AppApiReferer);
        request.Headers.TryAddWithoutValidation("User-Agent", PixivApiConstants.AppUserAgent);

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        long? contentLength = response.Content.Headers.ContentLength;
        if (contentLength.HasValue && contentLength.Value > MaxImageBytes)
        {
            throw new InvalidDataException($"Image size ({contentLength.Value} bytes) exceeds safety limit.");
        }

        string partPath = $"{destinationPath}.part";
        long totalWritten = 0;

        try
        {
            await using (Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fileStream = new FileStream(
                partPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16 * 1024,
                useAsync: true))
            {
                byte[] buffer = new byte[16 * 1024];
                int read;
                while ((read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    totalWritten += read;
                    if (totalWritten > MaxImageBytes)
                    {
                        throw new InvalidDataException("Image stream exceeded maximum allowed size.");
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    onBytesReceived?.Invoke(read);
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(partPath, destinationPath, overwrite: true);
            return totalWritten;
        }
        catch
        {
            try
            {
                if (File.Exists(partPath))
                {
                    File.Delete(partPath);
                }
            }
            catch
            {
                // Ignore best-effort cleanup failure.
            }

            throw;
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
