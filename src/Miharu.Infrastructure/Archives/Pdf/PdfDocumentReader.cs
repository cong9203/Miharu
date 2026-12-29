using System.Runtime.InteropServices;
using Miharu.Core.Models;
using SkiaSharp;

namespace Miharu.Infrastructure.Archives.Pdf;

/// <summary>
/// Thread-safe, deterministically disposable PDF document handle backed by open-source PDFium.
/// Streams directly from disk via <c>FPDF_LoadCustomDocument</c> (100% Unicode path safe) and
/// renders pages straight into <see cref="SKBitmap"/> pixel buffers with zero intermediate copies.
/// </summary>
public sealed unsafe class PdfDocumentReader : IDisposable
{
    private const float DefaultRenderScale = 2.5f; // ~180 DPI on 72-pt PDF coordinates
    private const int DefaultMaxDimension = 4096;
    private const long MaxPdfFileSizeBytes = 2L * 1024 * 1024 * 1024; // 2 GiB safety limit

    private readonly string _filePath;
    private readonly ArchiveSecurityOptions _securityOptions;
    private FileStream? _fileStream;
    private GCHandle _streamHandle;
    private PdfiumNative.FpdfFileAccess* _fileAccessPtr;
    private IntPtr _documentHandle;
    private bool _disposed;

    private PdfDocumentReader(
        string filePath,
        ArchiveSecurityOptions securityOptions,
        FileStream fileStream,
        GCHandle streamHandle,
        PdfiumNative.FpdfFileAccess* fileAccessPtr,
        IntPtr documentHandle,
        int pageCount)
    {
        _filePath = filePath;
        _securityOptions = securityOptions;
        _fileStream = fileStream;
        _streamHandle = streamHandle;
        _fileAccessPtr = fileAccessPtr;
        _documentHandle = documentHandle;
        PageCount = pageCount;
    }

    public int PageCount { get; }

    public static bool IsPdfFile(string path) =>
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Opens a PDF file for inspection and rendering, validating page count against security limits.
    /// </summary>
    public static PdfDocumentReader Open(string filePath, ArchiveSecurityOptions? securityOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArchiveSecurityOptions options = securityOptions ?? ArchiveSecurityOptions.Default;

        var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fileStream.Length <= 0 || fileStream.Length > MaxPdfFileSizeBytes)
        {
            fileStream.Dispose();
            throw new ArchiveSecurityException($"PDF file '{filePath}' has an unsupported size ({fileStream.Length} bytes).");
        }

        GCHandle streamHandle = default;
        PdfiumNative.FpdfFileAccess* fileAccessPtr = null;
        IntPtr docHandle = IntPtr.Zero;

        try
        {
            streamHandle = GCHandle.Alloc(fileStream);
            fileAccessPtr = (PdfiumNative.FpdfFileAccess*)NativeMemory.Alloc((nuint)sizeof(PdfiumNative.FpdfFileAccess));
            fileAccessPtr->FileLen = (uint)fileStream.Length;
            fileAccessPtr->GetBlock = &PdfiumNative.ReadStreamBlock;
            fileAccessPtr->Param = GCHandle.ToIntPtr(streamHandle);

            PdfiumNative.EnsureInitialized();

            int pageCount;
            lock (PdfiumNative.Gate)
            {
                docHandle = PdfiumNative.FPDF_LoadCustomDocument((IntPtr)fileAccessPtr, IntPtr.Zero);
                if (docHandle == IntPtr.Zero)
                {
                    throw new InvalidDataException($"Could not open PDF document '{filePath}'. It may be encrypted or corrupt.");
                }

                pageCount = PdfiumNative.FPDF_GetPageCount(docHandle);
            }

            if (pageCount < 0)
            {
                throw new InvalidDataException($"PDF document '{filePath}' reported an invalid page count ({pageCount}).");
            }

            ArchiveSecurityGuard.ValidateEntryCount(pageCount, options);

            return new PdfDocumentReader(filePath, options, fileStream, streamHandle, fileAccessPtr, docHandle, pageCount);
        }
        catch
        {
            if (docHandle != IntPtr.Zero)
            {
                lock (PdfiumNative.Gate)
                {
                    PdfiumNative.FPDF_CloseDocument(docHandle);
                }
            }

            if (fileAccessPtr != null)
            {
                NativeMemory.Free(fileAccessPtr);
            }

            if (streamHandle.IsAllocated)
            {
                streamHandle.Free();
            }

            fileStream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Inspects a PDF file and returns its ordered virtual <see cref="PageEntry"/> list without keeping handles open.
    /// </summary>
    public static IReadOnlyList<PageEntry> InspectPages(string filePath, ArchiveSecurityOptions? securityOptions = null)
    {
        using PdfDocumentReader reader = Open(filePath, securityOptions);
        return reader.CreatePageEntries();
    }

    public IReadOnlyList<PageEntry> CreatePageEntries()
    {
        var pages = new List<PageEntry>(PageCount);
        for (int i = 0; i < PageCount; i++)
        {
            pages.Add(new PageEntry(i, $"Page {i + 1}", $"page/{i}", 0));
        }

        return pages;
    }

    /// <summary>
    /// Renders <paramref name="pageIndex"/> directly into a new <see cref="SKBitmap"/> pixel buffer
    /// (BGRA8888, white page background) scaled cleanly within optional <paramref name="maxWidth"/> and
    /// <paramref name="maxHeight"/> limits. Caller owns and must dispose the returned bitmap.
    /// </summary>
    public SKBitmap RenderPageBitmap(int pageIndex, int? maxWidth = null, int? maxHeight = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageIndex),
                $"PDF page index {pageIndex} is out of bounds for '{_filePath}' (PageCount={PageCount}).");
        }

        int capWidth = maxWidth is > 0 ? maxWidth.Value : DefaultMaxDimension;
        int capHeight = maxHeight is > 0 ? maxHeight.Value : DefaultMaxDimension;

        lock (PdfiumNative.Gate)
        {
            ObjectDisposedException.ThrowIf(_disposed || _documentHandle == IntPtr.Zero, this);

            IntPtr pageHandle = PdfiumNative.FPDF_LoadPage(_documentHandle, pageIndex);
            if (pageHandle == IntPtr.Zero)
            {
                throw new InvalidDataException($"Failed to load page {pageIndex + 1} from PDF '{_filePath}'.");
            }

            try
            {
                float pageWidthPts = MathF.Max(1f, PdfiumNative.FPDF_GetPageWidthF(pageHandle));
                float pageHeightPts = MathF.Max(1f, PdfiumNative.FPDF_GetPageHeightF(pageHandle));

                float scale = DefaultRenderScale;
                if (pageWidthPts * scale > capWidth)
                {
                    scale = MathF.Min(scale, capWidth / pageWidthPts);
                }

                if (pageHeightPts * scale > capHeight)
                {
                    scale = MathF.Min(scale, capHeight / pageHeightPts);
                }

                int pixelWidth = Math.Max(1, (int)MathF.Round(pageWidthPts * scale));
                int pixelHeight = Math.Max(1, (int)MathF.Round(pageHeightPts * scale));

                var imageInfo = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
                var bitmap = new SKBitmap(imageInfo);
                IntPtr pdfBitmap = IntPtr.Zero;

                try
                {
                    IntPtr pixels = bitmap.GetPixels();
                    if (pixels == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("Failed to allocate SkiaSharp bitmap pixel buffer for PDF page.");
                    }

                    pdfBitmap = PdfiumNative.FPDFBitmap_CreateEx(
                        pixelWidth,
                        pixelHeight,
                        PdfiumNative.FPDFBitmap_BGRA,
                        pixels,
                        bitmap.RowBytes);

                    if (pdfBitmap == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("PDFium failed to create native bitmap wrapper.");
                    }

                    // Fill crisp white page background before rendering vector/image content.
                    PdfiumNative.FPDFBitmap_FillRect(pdfBitmap, 0, 0, pixelWidth, pixelHeight, 0xFFFFFFFFu);

                    PdfiumNative.FPDF_RenderPageBitmap(
                        pdfBitmap,
                        pageHandle,
                        startX: 0,
                        startY: 0,
                        sizeX: pixelWidth,
                        sizeY: pixelHeight,
                        rotate: 0,
                        flags: PdfiumNative.FPDF_ANNOT);

                    return bitmap;
                }
                catch
                {
                    bitmap.Dispose();
                    throw;
                }
                finally
                {
                    if (pdfBitmap != IntPtr.Zero)
                    {
                        PdfiumNative.FPDFBitmap_Destroy(pdfBitmap);
                    }
                }
            }
            finally
            {
                PdfiumNative.FPDF_ClosePage(pageHandle);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (PdfiumNative.Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_documentHandle != IntPtr.Zero)
            {
                PdfiumNative.FPDF_CloseDocument(_documentHandle);
                _documentHandle = IntPtr.Zero;
            }
        }

        if (_fileAccessPtr != null)
        {
            NativeMemory.Free(_fileAccessPtr);
            _fileAccessPtr = null;
        }

        if (_streamHandle.IsAllocated)
        {
            _streamHandle.Free();
        }

        _fileStream?.Dispose();
        _fileStream = null;
    }
}
