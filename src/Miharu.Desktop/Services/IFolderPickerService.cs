namespace Miharu.Desktop.Services;

/// <summary>
/// Abstraction over the native OS folder picker so ViewModels stay decoupled from Avalonia windowing types.
/// </summary>
public interface IFolderPickerService
{
    /// <summary>
    /// Opens a native folder picker dialog and returns the selected local directory path,
    /// or <see langword="null"/> if the user cancelled or the selection has no local path.
    /// </summary>
    Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken = default);
}
