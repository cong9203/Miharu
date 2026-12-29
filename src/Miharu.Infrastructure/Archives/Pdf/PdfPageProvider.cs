using Miharu.Core.Abstractions;
using Miharu.Core.Models;
using Miharu.Infrastructure.Imaging;
using SkiaSharp;

namespace Miharu.Infrastructure.Archives.Pdf;

/// <summary>
/// <see cref="IPageProvider"/> and <see cref="IDirectSkiaPageProvider"/> backed by open-source PDFium.
/// Keeps a single open <see cref="PdfDocumentReader"/> per chapter session and disposes all native handles
/// deterministically when the chapter or reader closes.
/// </summary>
public sealed class PdfPageProvider : IPageProvider, IDirectSkiaPageProvider, IDisposable
{
    private readonly Chapter _chapter;
    private readonly ArchiveSecurityOptions _securityOptions;
    private readonly Lock _initLock = new();
    private PdfDocumentReader? _document;
    private IReadOnlyList<PageEntry>? _cachedPages;
    private bool _disposed;

    public PdfPageProvider(Chapter chapter, ArchiveSecurityOptions? securityOptions = null)
    {
        ArgumentNullException.ThrowIfNull(chapter);
        _chapter = chapter;
        _securityOptions = securityOptions ?? ArchiveSecurityOptions.Default;
    }

    public Task<IReadOnlyList<PageEntry>> GetPagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            PdfDocumentReader document = GetOrOpenDocument();
            _cachedPages ??= document.CreatePageEntries();
            return _cachedPages;
        }, cancellationToken);
    }

    public Task<SKBitmap> RenderPageBitmapAsync(
        PageEntry page,
        int? maxWidth = null,
        int? maxHeight = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            PdfDocumentReader document = GetOrOpenDocument();
            return document.RenderPageBitmap(page.Index, maxWidth, maxHeight);
        }, cancellationToken);
    }

    public Task<Stream> OpenPageStreamAsync(PageEntry page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        return Task.Run<Stream>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SKBitmap bitmap = GetOrOpenDocument().RenderPageBitmap(page.Index);
            using SKImage image = SKImage.FromBitmap(bitmap)
                ?? throw new InvalidOperationException("Failed to create SKImage from rendered PDF bitmap.");
            using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("Failed to encode rendered PDF page to PNG stream.");
            return new MemoryStream(encoded.ToArray(), writable: false);
        }, cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _document?.Dispose();
            _document = null;
        }
    }

    private PdfDocumentReader GetOrOpenDocument()
    {
        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _document ??= PdfDocumentReader.Open(_chapter.SourcePath, _securityOptions);
            return _document;
        }
    }
}
