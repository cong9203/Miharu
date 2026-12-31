using System.Text.Json;
using System.Text.Json.Serialization;
using Miharu.Infrastructure.Persistence;

namespace Miharu.Desktop.Services;

/// <summary>
/// Loads, validates, broadcasts, and atomically persists <see cref="AppSettings"/> to
/// <c>settings.json</c> alongside <c>miharu.db</c> (off the UI thread).
/// </summary>
public sealed class AppSettingsService : IDisposable
{
    public const string SettingsFileName = "settings.json";

    private readonly Lock _stateLock = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private AppSettings _current;
    private Task _pendingWrite = Task.CompletedTask;
    private volatile bool _disposing;
    private bool _disposed;

    public AppSettingsService(IDatabasePathProvider databasePathProvider)
    {
        ArgumentNullException.ThrowIfNull(databasePathProvider);

        string? dataDirectory = Path.GetDirectoryName(Path.GetFullPath(databasePathProvider.DatabasePath));
        DataDirectoryPath = string.IsNullOrWhiteSpace(dataDirectory)
            ? AppContext.BaseDirectory
            : dataDirectory;
        SettingsFilePath = Path.Combine(DataDirectoryPath, SettingsFileName);
        (_current, bool needsMigrationSave) = LoadInitialSettings(SettingsFilePath);
        if (needsMigrationSave)
        {
            QueueSave();
        }
    }

    public AppSettingsService(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);
        SettingsFilePath = Path.GetFullPath(settingsFilePath);
        DataDirectoryPath = Path.GetDirectoryName(SettingsFilePath) ?? AppContext.BaseDirectory;
        (_current, bool needsMigrationSave) = LoadInitialSettings(SettingsFilePath);
        if (needsMigrationSave)
        {
            QueueSave();
        }
    }

    /// <summary>
    /// Gets the resolved application data directory containing <c>miharu.db</c> and <c>settings.json</c>.
    /// </summary>
    public string DataDirectoryPath { get; }

    /// <summary>
    /// Gets the full path to <c>settings.json</c>.
    /// </summary>
    public string SettingsFilePath { get; }

    /// <summary>
    /// Gets the current immutable settings snapshot.
    /// </summary>
    public AppSettings Current
    {
        get
        {
            lock (_stateLock)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Raised whenever settings are updated or reset.
    /// </summary>
    public event EventHandler<AppSettings>? SettingsChanged;

    /// <summary>
    /// Applies a pure mutation to <see cref="Current"/>, raises <see cref="SettingsChanged"/>,
    /// and schedules an atomic off-thread JSON write.
    /// </summary>
    public AppSettings Update(Func<AppSettings, AppSettings> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);

        AppSettings updated;
        bool changed;
        lock (_stateLock)
        {
            AppSettings next = mutator(_current).Sanitize();
            changed = !Equals(_current, next);
            _current = next;
            updated = next;
        }

        if (changed)
        {
            QueueSave();
            SettingsChanged?.Invoke(this, updated);
        }

        return updated;
    }

    /// <summary>
    /// Resets all application preferences to defaults without affecting library folders or reading progress.
    /// </summary>
    public AppSettings ResetToDefaults()
    {
        AppSettings defaults = AppSettings.CreateDefault();
        lock (_stateLock)
        {
            _current = defaults;
        }

        QueueSave();
        SettingsChanged?.Invoke(this, defaults);
        return defaults;
    }

    /// <summary>
    /// Waits for any queued off-thread settings write to finish.
    /// </summary>
    public Task FlushAsync() => _pendingWrite;

    public void Dispose()
    {
        if (_disposed || _disposing)
        {
            return;
        }

        // Prevent new QueueSave calls while allowing the already-queued write to finish cleanly.
        _disposing = true;
        try
        {
            _pendingWrite.Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppSettingsService.Dispose", ex);
        }
        finally
        {
            _disposed = true;
            _writeGate.Dispose();
        }
    }

    private void QueueSave()
    {
        if (_disposing || _disposed)
        {
            return;
        }

        _pendingWrite = Task.Run(SaveAtomicAsync);
    }

    private async Task SaveAtomicAsync()
    {
        if (_disposed)
        {
            return;
        }

        string? tempPath = null;
        try
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                // Read Current inside _writeGate so rapid concurrent Updates never write a stale snapshot.
                AppSettings snapshot = Current;
                AppSettings persisted = string.IsNullOrWhiteSpace(snapshot.PixivRefreshToken)
                    ? snapshot
                    : snapshot with { PixivRefreshToken = WindowsDpapiProtector.Protect(snapshot.PixivRefreshToken) };

                Directory.CreateDirectory(DataDirectoryPath);
                tempPath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
                string json = JsonSerializer.Serialize(persisted, AppSettingsJsonContext.Default.AppSettings);
                await File.WriteAllTextAsync(tempPath, json).ConfigureAwait(false);
                File.Move(tempPath, SettingsFilePath, overwrite: true);
                tempPath = null;
            }
            finally
            {
                _writeGate.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Shutdown race; ignore.
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppSettingsService.SaveAtomicAsync", ex, $"Path={SettingsFilePath}");
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private static (AppSettings Settings, bool NeedsMigrationSave) LoadInitialSettings(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return (AppSettings.CreateDefault(), false);
            }

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return (AppSettings.CreateDefault(), false);
            }

            AppSettings? loaded = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
            AppSettings sanitized = (loaded ?? AppSettings.CreateDefault()).Sanitize();

            if (!string.IsNullOrWhiteSpace(sanitized.PixivRefreshToken))
            {
                string decrypted = WindowsDpapiProtector.Unprotect(sanitized.PixivRefreshToken, out bool wasPlaintext);
                sanitized = sanitized with { PixivRefreshToken = decrypted };
                return (sanitized, wasPlaintext && OperatingSystem.IsWindows());
            }

            return (sanitized, false);
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppSettingsService.LoadInitialSettings", ex, $"Path={path}");
            return (AppSettings.CreateDefault(), false);
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;
