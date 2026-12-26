namespace Miharu.Desktop.Services;

/// <summary>
/// Abstraction over native OS folder and file pickers so ViewModels stay decoupled from Avalonia windowing types.
/// </summary>
public interface IFolderPickerService
{
    /// <summary>
    /// Opens a native folder picker dialog and returns the selected local directory path,
    /// or <see langword="null"/> if the user cancelled or the selection has no local path.
    /// </summary>
    Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a native save file picker dialog and returns the chosen local file path,
    /// or <see langword="null"/> if the user cancelled.
    /// </summary>
    Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        string defaultExtension,
        string filterName,
        IReadOnlyList<string> patterns,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a native open file picker dialog and returns the selected local file path,
    /// or <see langword="null"/> if the user cancelled.
    /// </summary>
    Task<string?> PickOpenFileAsync(
        string title,
        string filterName,
        IReadOnlyList<string> patterns,
        CancellationToken cancellationToken = default);
}
