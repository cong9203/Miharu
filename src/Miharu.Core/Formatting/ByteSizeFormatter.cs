using System.Globalization;

namespace Miharu.Core.Formatting;

/// <summary>
/// Formats byte counts into compact human-readable strings (<c>KB</c>, <c>MB</c>, <c>GB</c>).
/// </summary>
public static class ByteSizeFormatter
{
    public static string Format(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 KB";
        }

        if (bytes < 1024L * 1024L)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.0} KB");
        }

        double mb = bytes / (1024.0 * 1024.0);
        if (mb < 1024.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb:0.0} MB");
        }

        double gb = mb / 1024.0;
        return string.Create(CultureInfo.InvariantCulture, $"{gb:0.0} GB");
    }
}
