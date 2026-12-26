using System.Globalization;
using System.Text;

namespace Miharu.Desktop.Services;

/// <summary>
/// Thread-safe, non-throwing diagnostic logger writing timestamped exception details and stack traces
/// to <c>%LocalAppData%\Miharu\logs\miharu-YYYYMMDD.log</c>.
/// </summary>
public static class CrashLogger
{
    private static readonly Lock WriteLock = new();

    /// <summary>
    /// Gets the directory where daily Miharu diagnostic log files are stored.
    /// </summary>
    public static string LogsDirectoryPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Miharu",
            "logs");

    /// <summary>
    /// Gets the full path to today's log file.
    /// </summary>
    public static string GetCurrentLogFilePath() =>
        Path.Combine(
            LogsDirectoryPath,
            $"miharu-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

    /// <summary>
    /// Appends a formatted exception entry to the daily log file. Never throws.
    /// </summary>
    public static void LogException(string source, Exception? exception, string? context = null)
    {
        try
        {
            var sb = new StringBuilder(512);
            sb.Append('[');
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));
            sb.Append("] [ERROR] [");
            sb.Append(string.IsNullOrWhiteSpace(source) ? "Unknown" : source);
            sb.AppendLine("]");

            if (!string.IsNullOrWhiteSpace(context))
            {
                sb.Append("Context: ");
                sb.AppendLine(context);
            }

            if (exception is null)
            {
                sb.AppendLine("Exception: <null>");
            }
            else
            {
                sb.AppendLine(exception.ToString());
            }

            sb.AppendLine(new string('-', 72));
            WriteEntry(sb.ToString());
        }
        catch
        {
            // Logging must never throw or mask the original failure.
        }
    }

    /// <summary>
    /// Appends a plain diagnostic message to the daily log file. Never throws.
    /// </summary>
    public static void LogMessage(string level, string source, string message)
    {
        try
        {
            string entry = $"[{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)}] [{level}] [{source}] {message}{Environment.NewLine}";
            WriteEntry(entry);
        }
        catch
        {
            // Logging must never throw.
        }
    }

    private static void WriteEntry(string content)
    {
        lock (WriteLock)
        {
            string dir = LogsDirectoryPath;
            Directory.CreateDirectory(dir);
            File.AppendAllText(GetCurrentLogFilePath(), content, Encoding.UTF8);
        }
    }
}
