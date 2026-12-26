using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Miharu.Desktop.Services;

/// <summary>
/// Native folder picker implementation backed by Avalonia 12's <see cref="TopLevel.StorageProvider"/>.
/// </summary>
public sealed class AvaloniaFolderPickerService : IFolderPickerService
{
    private Func<TopLevel?>? _topLevelProvider;

    /// <summary>
    /// Attaches the resolver used to obtain the active <see cref="TopLevel"/> window.
    /// </summary>
    public void Attach(Func<TopLevel?> topLevelProvider)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        _topLevelProvider = topLevelProvider;
    }

    public async Task<string?> PickFolderAsync(string title, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        TopLevel? topLevel = _topLevelProvider?.Invoke();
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

        if (folders.Count == 0)
        {
            return null;
        }

        return folders[0].TryGetLocalPath();
    }
}
