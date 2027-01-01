namespace Miharu.Infrastructure.IO;

/// <summary>
/// Best-effort file and directory cleanup utilities shared across Infrastructure components.
/// Swallows expected I/O and access errors when removing temporary, staging, or stale cache paths.
/// </summary>
internal static class FileSystemCleanup
{
    public static bool TryDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch
        {
            // Ignore best-effort cleanup failure.
        }

        return false;
    }

    public static bool TryDeleteDirectory(string? path, bool recursive = true)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive);
                return true;
            }
        }
        catch
        {
            // Ignore best-effort cleanup failure.
        }

        return false;
    }

    public static bool TryDeleteFileOrDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (File.Exists(path))
        {
            return TryDeleteFile(path);
        }

        if (Directory.Exists(path))
        {
            return TryDeleteDirectory(path, recursive: true);
        }

        return false;
    }
}
