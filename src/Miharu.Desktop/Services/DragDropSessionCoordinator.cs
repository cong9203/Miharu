using Miharu.Core.Models;

namespace Miharu.Desktop.Services;

/// <summary>
/// Pure, testable per-drag-session coordinator that memoizes <see cref="LaunchTargetClassifier"/>
/// results so repeated <c>DragOver</c> pointer moves never re-probe disk or re-read clipboard/transfer data.
/// </summary>
public sealed class DragDropSessionCoordinator
{
    private LaunchBatchClassification? _cachedClassification;

    public bool HasCachedClassification => _cachedClassification is not null;

    /// <summary>
    /// Classifies the active drag session once and caches the result until <see cref="Reset"/> or
    /// <see cref="ResolveDrop"/> is called.
    /// </summary>
    public LaunchBatchClassification ClassifyDragOver(
        Func<IReadOnlyList<string>> getFilePaths,
        Func<string?> getFallbackText)
    {
        ArgumentNullException.ThrowIfNull(getFilePaths);
        ArgumentNullException.ThrowIfNull(getFallbackText);

        if (_cachedClassification is not null)
        {
            return _cachedClassification;
        }

        LaunchBatchClassification classification = ClassifyBatch(getFilePaths(), getFallbackText);
        _cachedClassification = classification;
        return classification;
    }

    /// <summary>
    /// Clears cached drag-session state and classifies the dropped payload using file-first,
    /// text-URL-fallback resolution.
    /// </summary>
    public LaunchBatchClassification ResolveDrop(
        IReadOnlyList<string> filePaths,
        Func<string?> getFallbackText)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        ArgumentNullException.ThrowIfNull(getFallbackText);

        Reset();
        return ClassifyBatch(filePaths, getFallbackText);
    }

    public void Reset() => _cachedClassification = null;

    private static LaunchBatchClassification ClassifyBatch(
        IReadOnlyList<string> filePaths,
        Func<string?> getFallbackText)
    {
        LaunchBatchClassification? fileClassification = null;
        if (filePaths.Count > 0)
        {
            fileClassification = LaunchTargetClassifier.ClassifyArguments(filePaths);
            if (fileClassification.HasAnySupported)
            {
                return fileClassification;
            }
        }

        string? fallbackText = getFallbackText();
        if (!string.IsNullOrWhiteSpace(fallbackText))
        {
            return LaunchTargetClassifier.ClassifyArguments([fallbackText]);
        }

        return fileClassification ?? new LaunchBatchClassification([], [], 0);
    }
}
