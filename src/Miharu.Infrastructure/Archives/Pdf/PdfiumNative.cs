using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Miharu.Infrastructure.Archives.Pdf;

/// <summary>
/// Direct .NET 11 <see cref="LibraryImportAttribute"/> P/Invoke bindings for open-source PDFium
/// (<c>pdfium.dll</c>, Apache-2.0) with zero reflection and Native AOT compatibility.
/// All native calls are serialized through <see cref="Gate"/> because PDFium is not globally thread-safe.
/// </summary>
internal static unsafe partial class PdfiumNative
{
    private const string LibraryName = "pdfium";

    /// <summary>
    /// 4 bytes per pixel in BGRA order, matching <c>SKColorType.Bgra8888</c> with zero pixel swizzle.
    /// </summary>
    public const int FPDFBitmap_BGRA = 4;

    /// <summary>
    /// Render annotations (highlights, stamps, overlays) onto the page bitmap.
    /// </summary>
    public const int FPDF_ANNOT = 0x01;

    /// <summary>
    /// Process-wide synchronization lock guarding all PDFium C-API calls.
    /// </summary>
    public static readonly Lock Gate = new();

    private static bool s_initialized;
    private static bool s_resolverRegistered;

    static PdfiumNative()
    {
        RegisterDllResolver();
    }

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (s_initialized)
            {
                return;
            }

            RegisterDllResolver();
            FPDF_InitLibrary();
            s_initialized = true;

            AppDomain.CurrentDomain.ProcessExit += static (_, _) =>
            {
                lock (Gate)
                {
                    if (!s_initialized)
                    {
                        return;
                    }

                    try
                    {
                        FPDF_DestroyLibrary();
                    }
                    catch
                    {
                        // Best-effort teardown on process exit.
                    }
                    finally
                    {
                        s_initialized = false;
                    }
                }
            };
        }
    }

    private static void RegisterDllResolver()
    {
        if (s_resolverRegistered)
        {
            return;
        }

        s_resolverRegistered = true;
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(PdfiumNative).Assembly, ResolvePdfiumLibrary);
        }
        catch (InvalidOperationException)
        {
            // Resolver already registered on this assembly.
        }
    }

    private static IntPtr ResolvePdfiumLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        if (NativeLibrary.TryLoad(libraryName, assembly, searchPath, out IntPtr defaultHandle))
        {
            return defaultHandle;
        }

        string baseDir = AppContext.BaseDirectory;
        string[] candidatePaths =
        [
            Path.Combine(baseDir, "pdfium.dll"),
            Path.Combine(baseDir, "runtimes", "win-x64", "native", "pdfium.dll"),
            Path.Combine(baseDir, "x64", "pdfium.dll")
        ];

        foreach (string path in candidatePaths)
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Native <c>FPDF_FILEACCESS</c> layout on Windows x64 (LLP64 where C <c>unsigned long</c> is 32-bit <see cref="uint"/>).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FpdfFileAccess
    {
        public uint FileLen;
        public delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, uint, int> GetBlock;
        public IntPtr Param;
    }

    /// <summary>
    /// Native AOT-safe callback reading arbitrary byte ranges from a <see cref="FileStream"/>
    /// referenced by a <see cref="GCHandle"/> in <paramref name="param"/>.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int ReadStreamBlock(IntPtr param, uint position, IntPtr buffer, uint size)
    {
        if (param == IntPtr.Zero || buffer == IntPtr.Zero)
        {
            return 0;
        }

        if (size == 0)
        {
            return 1;
        }

        try
        {
            GCHandle handle = GCHandle.FromIntPtr(param);
            if (handle.Target is not FileStream stream)
            {
                return 0;
            }

            if (position + (long)size > stream.Length)
            {
                return 0;
            }

            stream.Position = position;
            var destination = new Span<byte>((void*)buffer, (int)size);
            int totalRead = 0;
            while (totalRead < destination.Length)
            {
                int read = stream.Read(destination[totalRead..]);
                if (read <= 0)
                {
                    return 0;
                }

                totalRead += read;
            }

            return 1;
        }
        catch
        {
            return 0;
        }
    }

    [LibraryImport(LibraryName, EntryPoint = "FPDF_InitLibrary")]
    internal static partial void FPDF_InitLibrary();

    [LibraryImport(LibraryName, EntryPoint = "FPDF_DestroyLibrary")]
    internal static partial void FPDF_DestroyLibrary();

    [LibraryImport(LibraryName, EntryPoint = "FPDF_LoadCustomDocument")]
    internal static partial IntPtr FPDF_LoadCustomDocument(IntPtr fileAccess, IntPtr password);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_CloseDocument")]
    internal static partial void FPDF_CloseDocument(IntPtr document);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_GetPageCount")]
    internal static partial int FPDF_GetPageCount(IntPtr document);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_LoadPage")]
    internal static partial IntPtr FPDF_LoadPage(IntPtr document, int pageIndex);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_ClosePage")]
    internal static partial void FPDF_ClosePage(IntPtr page);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_GetPageWidthF")]
    internal static partial float FPDF_GetPageWidthF(IntPtr page);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_GetPageHeightF")]
    internal static partial float FPDF_GetPageHeightF(IntPtr page);

    [LibraryImport(LibraryName, EntryPoint = "FPDFBitmap_CreateEx")]
    internal static partial IntPtr FPDFBitmap_CreateEx(
        int width,
        int height,
        int format,
        IntPtr firstScan,
        int stride);

    [LibraryImport(LibraryName, EntryPoint = "FPDFBitmap_FillRect")]
    internal static partial void FPDFBitmap_FillRect(
        IntPtr bitmap,
        int left,
        int top,
        int width,
        int height,
        uint color);

    [LibraryImport(LibraryName, EntryPoint = "FPDF_RenderPageBitmap")]
    internal static partial void FPDF_RenderPageBitmap(
        IntPtr bitmap,
        IntPtr page,
        int startX,
        int startY,
        int sizeX,
        int sizeY,
        int rotate,
        int flags);

    [LibraryImport(LibraryName, EntryPoint = "FPDFBitmap_Destroy")]
    internal static partial void FPDFBitmap_Destroy(IntPtr bitmap);
}
