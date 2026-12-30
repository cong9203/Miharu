using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Thumbnail item inside the lazy-loaded MangaDex Volume Covers Gallery modal.
/// </summary>
public sealed partial class MangaDexCoverGalleryItemViewModel : ObservableObject
{
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private int _coverRequested;

    [ObservableProperty]
    private Bitmap? _thumbnailBitmap;

    public MangaDexCoverGalleryItemViewModel(
        MangaDexCoverArt cover,
        MangaDexRemoteImageLoader imageLoader,
        Action<MangaDexCoverArt> openPreview)
    {
        ArgumentNullException.ThrowIfNull(cover);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openPreview);

        Cover = cover;
        _imageLoader = imageLoader;
        OpenPreviewCommand = new RelayCommand(() => openPreview(Cover));
    }

    public MangaDexCoverArt Cover { get; }
    public string VolumeLabel => Cover.VolumeLabel;
    public string LocaleLabel => Cover.LocaleDisplayLabel;
    public bool HasLocale => !string.IsNullOrWhiteSpace(Cover.Locale);
    public bool HasThumbnail => ThumbnailBitmap is not null;
    public IRelayCommand OpenPreviewCommand { get; }

    partial void OnThumbnailBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasThumbnail));

    public void EnsureThumbnailLoaded()
    {
        if (Interlocked.Exchange(ref _coverRequested, 1) == 1)
        {
            return;
        }

        string? url = Cover.ThumbnailUrl ?? Cover.MediumUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        _ = LoadThumbnailAsync(url);
    }

    private async Task LoadThumbnailAsync(string url)
    {
        Bitmap? bitmap = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bitmap is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => ThumbnailBitmap = bitmap);
    }
}
