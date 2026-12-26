using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Miharu.Desktop.Services;

/// <summary>
/// Native folder and file picker implementation backed by Avalonia 12's <see cref="TopLevel.StorageProvider"/>.
/// </summary>
public sealed class AvaloniaFolderPickerService : IFolderPickerService
{
    private Func<TopLevel?>? _primaryTopLevelProvider;
    private Func<TopLevel?>? _secondaryTopLevelProvider;

    /// <summary>
    /// Attaches the primary resolver used to obtain the main <see cref="TopLevel"/> window.
    /// </summary>
    public void Attach(Func<TopLevel?> topLevelProvider)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        _primaryTopLevelProvider = topLevelProvider;
    }

    /// <summary>
    /// Attaches an optional secondary resolver (e.g., an open non-modal <c>SettingsWindow</c>)
    /// preferred when active so OS pickers parent cleanly over it.
    /// </summary>
    public void AttachSecondary(Func<TopLevel?>? topLevelProvider)
    {
        _secondaryTopLevelProvider = topLevelProvider;
    }

    public async Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TopLevel? topLevel = ResolveTopLevel();
        if (topLevel?.StorageProvider is not { CanPickFolder: true } storageProvider)
        {
            return null;
        }

        IReadOnlyList<IStorageFolder> folders = await storageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            }).ConfigureAwait(true);

        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(
        string title,
        string suggestedFileName,
        string defaultExtension,
        string filterName,
        IReadOnlyList<string> patterns,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TopLevel? topLevel = ResolveTopLevel();
        if (topLevel?.StorageProvider is not { CanSave: true } storageProvider)
        {
            return null;
        }

        IStorageFile? file = await storageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedFileName,
                DefaultExtension = defaultExtension,
                ShowOverwritePrompt = true,
                FileTypeChoices =
                [
                    new FilePickerFileType(filterName)
                    {
                        Patterns = patterns
                    }
                ]
            }).ConfigureAwait(true);

        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenFileAsync(
        string title,
        string filterName,
        IReadOnlyList<string> patterns,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TopLevel? topLevel = ResolveTopLevel();
        if (topLevel?.StorageProvider is not { CanOpen: true } storageProvider)
        {
            return null;
        }

        IReadOnlyList<IStorageFile> files = await storageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(filterName)
                    {
                        Patterns = patterns
                    }
                ]
            }).ConfigureAwait(true);

        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private TopLevel? ResolveTopLevel()
    {
        TopLevel? secondary = _secondaryTopLevelProvider?.Invoke();
        if (secondary is Window { IsVisible: true, IsActive: true })
        {
            return secondary;
        }

        return _primaryTopLevelProvider?.Invoke() ?? secondary;
    }
}
