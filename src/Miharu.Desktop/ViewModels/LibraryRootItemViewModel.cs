using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.Models;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Displays a configured local manga root directory in Settings and Library management lists.
/// </summary>
public sealed class LibraryRootItemViewModel : ObservableObject
{
    public LibraryRootItemViewModel(LibraryRoot root, IAsyncRelayCommand removeCommand)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(removeCommand);

        Id = root.Id;
        Name = root.Name;
        Path = root.Path;
        LastScannedLabel = root.LastScannedAtUtc is { } scanned
            ? $"Last scanned {scanned.ToLocalTime().ToString("MMM d, HH:mm", CultureInfo.CurrentCulture)}"
            : "Not scanned yet";
        RemoveCommand = removeCommand;
    }

    public Guid Id { get; }

    public string Name { get; }

    public string Path { get; }

    public string LastScannedLabel { get; }

    public IAsyncRelayCommand RemoveCommand { get; }
}
