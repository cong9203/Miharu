using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Miharu.Desktop.Services;

/// <summary>
/// Zero-dependency, Native AOT-safe Windows DPAPI helper (<c>CurrentUser</c> scope) used to protect
/// sensitive settings such as the Pixiv OAuth refresh token inside <c>settings.json</c>.
/// </summary>
public static partial class WindowsDpapiProtector
{
    public const string Prefix = "dpapi:";
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint CbData;
        public nint PbData;
    }

    /// <summary>
    /// Encrypts <paramref name="plaintext"/> for the current Windows user and returns a
    /// <c>dpapi:&lt;base64&gt;</c> string. Empty/whitespace inputs return <see cref="string.Empty"/>.
    /// </summary>
    public static string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        string trimmed = plaintext.Trim();
        if (trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (!OperatingSystem.IsWindows())
        {
            return trimmed;
        }

        byte[]? plainBytes = null;
        try
        {
            plainBytes = Encoding.UTF8.GetBytes(trimmed);
            byte[] protectedBytes = ProtectBytesWindows(plainBytes);
            return Prefix + Convert.ToBase64String(protectedBytes);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("WindowsDpapiProtector.Protect", ex);
            return string.Empty;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    /// <summary>
    /// Decrypts a stored secret string. Plaintext legacy values are returned directly with
    /// <paramref name="wasPlaintext"/> set to <see langword="true"/> so callers can re-save them encrypted.
    /// Corrupt or foreign-user DPAPI blobs degrade safely to <see cref="string.Empty"/>.
    /// </summary>
    public static string Unprotect(string? stored, out bool wasPlaintext)
    {
        wasPlaintext = false;
        if (string.IsNullOrWhiteSpace(stored))
        {
            return string.Empty;
        }

        string trimmed = stored.Trim();
        if (!trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            wasPlaintext = true;
            return trimmed;
        }

        if (!OperatingSystem.IsWindows())
        {
            return string.Empty;
        }

        byte[]? plainBytes = null;
        try
        {
            string base64 = trimmed[Prefix.Length..];
            byte[] cipherBytes = Convert.FromBase64String(base64);
            plainBytes = UnprotectBytesWindows(cipherBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("WindowsDpapiProtector.Unprotect", ex);
            return string.Empty;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectBytesWindows(byte[] plainBytes)
    {
        nint inputPtr = Marshal.AllocHGlobal(plainBytes.Length);
        DataBlob outputBlob = default;
        try
        {
            Marshal.Copy(plainBytes, 0, inputPtr, plainBytes.Length);
            var inputBlob = new DataBlob
            {
                CbData = checked((uint)plainBytes.Length),
                PbData = inputPtr
            };

            bool ok = CryptProtectData(
                in inputBlob,
                szDataDescr: nint.Zero,
                pOptionalEntropy: nint.Zero,
                pvReserved: nint.Zero,
                pPromptStruct: nint.Zero,
                dwFlags: CryptProtectUiForbidden,
                out outputBlob);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"CryptProtectData failed with Win32 error {err}.");
            }

            if (outputBlob.PbData == nint.Zero || outputBlob.CbData == 0)
            {
                throw new InvalidOperationException("CryptProtectData returned an empty buffer.");
            }

            int outLen = checked((int)outputBlob.CbData);
            byte[] result = new byte[outLen];
            Marshal.Copy(outputBlob.PbData, result, 0, outLen);
            return result;
        }
        finally
        {
            ZeroAndFreeHGlobal(inputPtr, plainBytes.Length);
            if (outputBlob.PbData != nint.Zero)
            {
                _ = LocalFree(outputBlob.PbData);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectBytesWindows(byte[] cipherBytes)
    {
        if (cipherBytes.Length == 0)
        {
            throw new FormatException("DPAPI payload is empty.");
        }

        nint inputPtr = Marshal.AllocHGlobal(cipherBytes.Length);
        DataBlob outputBlob = default;
        try
        {
            Marshal.Copy(cipherBytes, 0, inputPtr, cipherBytes.Length);
            var inputBlob = new DataBlob
            {
                CbData = checked((uint)cipherBytes.Length),
                PbData = inputPtr
            };

            bool ok = CryptUnprotectData(
                in inputBlob,
                ppszDataDescr: nint.Zero,
                pOptionalEntropy: nint.Zero,
                pvReserved: nint.Zero,
                pPromptStruct: nint.Zero,
                dwFlags: CryptProtectUiForbidden,
                out outputBlob);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"CryptUnprotectData failed with Win32 error {err}.");
            }

            if (outputBlob.PbData == nint.Zero || outputBlob.CbData == 0)
            {
                return [];
            }

            int outLen = checked((int)outputBlob.CbData);
            byte[] result = new byte[outLen];
            Marshal.Copy(outputBlob.PbData, result, 0, outLen);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);
            if (outputBlob.PbData != nint.Zero)
            {
                int outLen = checked((int)outputBlob.CbData);
                for (int i = 0; i < outLen; i++)
                {
                    Marshal.WriteByte(outputBlob.PbData, i, 0);
                }

                _ = LocalFree(outputBlob.PbData);
            }
        }
    }

    private static void ZeroAndFreeHGlobal(nint ptr, int length)
    {
        if (ptr == nint.Zero)
        {
            return;
        }

        for (int i = 0; i < length; i++)
        {
            Marshal.WriteByte(ptr, i, 0);
        }

        Marshal.FreeHGlobal(ptr);
    }

    [SupportedOSPlatform("windows")]
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        in DataBlob pDataIn,
        nint szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [SupportedOSPlatform("windows")]
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        in DataBlob pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);
}
