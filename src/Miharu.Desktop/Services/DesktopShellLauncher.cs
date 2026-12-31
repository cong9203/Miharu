using System.Diagnostics;

namespace Miharu.Desktop.Services;

/// <summary>
/// Centralized, validated launcher for external HTTP/HTTPS URLs and Windows File Explorer targets.
/// Enforces URI scheme checks, argument-injection guards, deterministic <see cref="Process"/> disposal,
/// and consistent diagnostic logging via <see cref="CrashLogger"/>.
/// </summary>
public static class DesktopShellLauncher
{
    /// <summary>
    /// Opens an external HTTP/HTTPS URL in the user's default browser.
    /// </summary>
    public static bool TryOpenExternalUrl(string? url, string source = "DesktopShellLauncher.TryOpenExternalUrl")
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            CrashLogger.LogMessage("WARN", source, $"Rejected non-HTTP(S) external URL: {url}");
            return false;
        }

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException(source, ex, $"Url={uri.AbsoluteUri}");
            return false;
        }
    }

    /// <summary>
    /// Opens a file (selected in Explorer) or directory, falling back to its parent directory if moved.
    /// Rejects embedded quotes and control characters to prevent <c>explorer.exe</c> argument injection.
    /// </summary>
    public static bool TryOpenInExplorer(
        string? rawPath,
        string source = "DesktopShellLauncher.TryOpenInExplorer",
        bool createIfMissingDirectory = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || ContainsUnsafeExplorerCharacters(rawPath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(rawPath);
            if (ContainsUnsafeExplorerCharacters(fullPath))
            {
                return false;
            }

            if (File.Exists(fullPath))
            {
                using Process? _ = Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{fullPath}\"",
                    UseShellExecute = false
                });
                return true;
            }

            if (createIfMissingDirectory && !Directory.Exists(fullPath))
            {
                Directory.CreateDirectory(fullPath);
            }

            if (Directory.Exists(fullPath))
            {
                using Process? _ = Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{fullPath}\"",
                    UseShellExecute = false
                });
                return true;
            }

            string? parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(parentDir) &&
                !ContainsUnsafeExplorerCharacters(parentDir) &&
                Directory.Exists(parentDir))
            {
                using Process? _ = Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{parentDir}\"",
                    UseShellExecute = false
                });
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException(source, ex, $"Path={rawPath}");
            return false;
        }
    }

    private static bool ContainsUnsafeExplorerCharacters(string value)
    {
        foreach (char ch in value)
        {
            if (ch == '"' || ch < 0x20)
            {
                return true;
            }
        }

        return false;
    }
}
