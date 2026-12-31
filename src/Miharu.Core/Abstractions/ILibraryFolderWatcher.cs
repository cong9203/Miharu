using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Event payload emitted when one or more watched library root folders detect relevant filesystem changes.
/// </summary>
public sealed class LibraryFoldersChangedEventArgs : EventArgs
{
    public LibraryFoldersChangedEventArgs(IReadOnlyList<Guid> rootIds)
    {
        RootIds = rootIds;
    }

    public IReadOnlyList<Guid> RootIds { get; }
}

/// <summary>
/// Off-thread, debounced filesystem watcher for configured local library roots.
/// </summary>
public interface ILibraryFolderWatcher : IDisposable
{
    /// <summary>
    /// Raised after burst filesystem events have been coalesced across the debounce window.
    /// </summary>
    event EventHandler<LibraryFoldersChangedEventArgs>? FoldersChanged;

    /// <summary>
    /// Enables or disables live filesystem monitoring across all configured roots.
    /// </summary>
    bool IsEnabled { get; set; }

    /// <summary>
    /// Reconciles active watchers against the current set of registered library roots.
    /// </summary>
    void UpdateRoots(IReadOnlyList<LibraryRoot> roots);

    /// <summary>
    /// Temporarily suppresses watcher events for <paramref name="directoryOrFilePath"/> (including
    /// a post-release grace window) so self-triggered writes never cause rescan loops.
    /// </summary>
    IDisposable SuppressPath(string directoryOrFilePath, TimeSpan? postReleaseGrace = null);
}
