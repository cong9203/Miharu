using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Represents a top-level subfolder category card (or the built-in "All Series" card)
/// displayed in the compact horizontal folder-first Library view.
/// </summary>
public sealed partial class SubFolderCategoryViewModel : ObservableObject
{
    private readonly Action<SubFolderCategoryViewModel> _openCategory;

    [ObservableProperty]
    private string? _totalSizeLabel;

    [ObservableProperty]
    private bool _isGlassTransparencyEnabled = true;

    public SubFolderCategoryViewModel(
        string name,
        string categoryKey,
        bool isAllSeries,
        int seriesCount,
        bool isGlassTransparencyEnabled,
        Action<SubFolderCategoryViewModel> openCategory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryKey);
        ArgumentNullException.ThrowIfNull(openCategory);

        Name = name;
        CategoryKey = categoryKey;
        IsAllSeries = isAllSeries;
        SeriesCount = seriesCount;
        SeriesCountLabel = seriesCount == 1 ? "1 Series" : $"{seriesCount} Series";
        _isGlassTransparencyEnabled = isGlassTransparencyEnabled;
        _openCategory = openCategory;
    }

    public string Name { get; }

    public string CategoryKey { get; }

    public bool IsAllSeries { get; }

    public int SeriesCount { get; }

    public string SeriesCountLabel { get; }

    public bool HasTotalSize => !string.IsNullOrWhiteSpace(TotalSizeLabel);

    partial void OnTotalSizeLabelChanged(string? value) => OnPropertyChanged(nameof(HasTotalSize));

    /// <summary>
    /// Computes the combined on-disk byte size of the provided category directories off the UI thread.
    /// </summary>
    public async Task LoadTotalSizeAsync(IReadOnlyList<string> directoryPaths, CancellationToken cancellationToken)
    {
        if (directoryPaths.Count == 0 || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            long totalBytes = await Task.Run(() =>
            {
                long sum = 0;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string rawPath in directoryPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(rawPath) || !Directory.Exists(rawPath))
                    {
                        continue;
                    }

                    string normalized = Path.GetFullPath(rawPath);
                    if (!seen.Add(normalized))
                    {
                        continue;
                    }

                    try
                    {
                        var options = new EnumerationOptions
                        {
                            RecurseSubdirectories = true,
                            IgnoreInaccessible = true
                        };

                        foreach (string file in Directory.EnumerateFiles(normalized, "*", options))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            try
                            {
                                sum += new FileInfo(file).Length;
                            }
                            catch
                            {
                                // Skip transient/inaccessible files.
                            }
                        }
                    }
                    catch
                    {
                        // Skip inaccessible directories.
                    }
                }

                return sum;
            }, cancellationToken).ConfigureAwait(false);

            if (totalBytes <= 0 || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            string formatted = FormatByteSize(totalBytes);
            Dispatcher.UIThread.Post(() =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    TotalSizeLabel = formatted;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer snapshot.
        }
    }

    [RelayCommand]
    private void Open() => _openCategory(this);

    private static string FormatByteSize(long bytes)
    {
        if (bytes < 1024L * 1024L)
        {
            return $"{bytes / 1024.0:0.0} KB";
        }

        double mb = bytes / (1024.0 * 1024.0);
        if (mb < 1024.0)
        {
            return $"{mb:0.1} MB";
        }

        double gb = mb / 1024.0;
        return $"{gb:0.1} GB";
    }
}
