using Miharu.Core.Models;

namespace Miharu.Core.Abstractions;

/// <summary>
/// Scans a <see cref="LibraryRoot"/> and synchronizes discovered series and chapters with the repository.
/// </summary>
public interface ILibraryScanner
{
    /// <summary>
    /// Incrementally scans the specified library root, preserving existing reading progress and user flags.
    /// </summary>
    Task<ScanResult> ScanAsync(LibraryRoot root, CancellationToken cancellationToken = default);
}
