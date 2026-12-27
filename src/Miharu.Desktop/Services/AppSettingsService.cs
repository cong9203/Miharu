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
    private bool _disposed;

    public AppSettingsService(IDatabasePathProvider databasePathProvider)
    {
        ArgumentNullException.ThrowIfNull(databasePathProvider);

        string? dataDirectory = Path.GetDirectoryName(Path.GetFullPath(databasePathProvider.DatabasePath));
        DataDirectoryPath = string.IsNullOrWhiteSpace(dataDirectory)
            ? AppContext.BaseDirectory
            : dataDirectory;
        SettingsFilePath = Path.Combine(DataDirectoryPath, SettingsFileName);
        _current = LoadInitialSettings(SettingsFilePath);
    }

    public AppSettingsService(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);
        SettingsFilePath = Path.GetFullPath(settingsFilePath);
        DataDirectoryPath = Path.GetDirectoryName(SettingsFilePath) ?? AppContext.BaseDirectory;
        _current = LoadInitialSettings(SettingsFilePath);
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
            QueueSave(updated);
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

        QueueSave(defaults);
        SettingsChanged?.Invoke(this, defaults);
        return defaults;
    }

    /// <summary>
    /// Waits for any queued off-thread settings write to finish.
    /// </summary>
    public Task FlushAsync() => _pendingWrite;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _pendingWrite.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppSettingsService.Dispose", ex);
        }

        _writeGate.Dispose();
    }

    private void QueueSave(AppSettings snapshot)
    {
        if (_disposed)
        {
            return;
        }

        _pendingWrite = Task.Run(() => SaveAtomicAsync(snapshot));
    }

    private async Task SaveAtomicAsync(AppSettings snapshot)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await _writeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(DataDirectoryPath);
                string tempPath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
                string json = JsonSerializer.Serialize(snapshot, AppSettingsJsonContext.Default.AppSettings);
                await File.WriteAllTextAsync(tempPath, json).ConfigureAwait(false);
                File.Move(tempPath, SettingsFilePath, overwrite: true);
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
    }

    private static AppSettings LoadInitialSettings(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return AppSettings.CreateDefault();
            }

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return AppSettings.CreateDefault();
            }

            AppSettings? loaded = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
            return (loaded ?? AppSettings.CreateDefault()).Sanitize();
        }
        catch (Exception ex)
        {
            CrashLogger.LogException("AppSettingsService.LoadInitialSettings", ex, $"Path={path}");
            return AppSettings.CreateDefault();
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;
