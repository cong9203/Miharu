using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Miharu.Core.MangaDex;
using Miharu.Desktop.Services;

namespace Miharu.Desktop.ViewModels;

/// <summary>
/// Lightweight card ViewModel for Related Manga displayed in <c>MangaDexDetailView</c>.
/// </summary>
public sealed partial class MangaDexRelatedCardViewModel : ObservableObject
{
    private readonly MangaDexRemoteImageLoader _imageLoader;
    private readonly Action<MangaDexManga> _openDetail;
    private int _coverRequested;

    [ObservableProperty]
    private Bitmap? _coverBitmap;

    public MangaDexRelatedCardViewModel(
        MangaDexRelatedMangaItem item,
        MangaDexRemoteImageLoader imageLoader,
        Action<MangaDexManga> openDetail)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(imageLoader);
        ArgumentNullException.ThrowIfNull(openDetail);

        Manga = item.Manga;
        RelationshipLabel = item.RelationshipDisplayLabel;
        _imageLoader = imageLoader;
        _openDetail = openDetail;

        OpenCommand = new RelayCommand(() => _openDetail(Manga));
    }

    public MangaDexManga Manga { get; }
    public string Title => Manga.Title;
    public string RelationshipLabel { get; }
    public bool HasCover => CoverBitmap is not null;
    public IRelayCommand OpenCommand { get; }

    partial void OnCoverBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasCover));

    public void EnsureCoverLoaded()
    {
        if (Interlocked.Exchange(ref _coverRequested, 1) == 1)
        {
            return;
        }

        string? url = Manga.CoverThumbnailUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        _ = LoadCoverAsync(url);
    }

    private async Task LoadCoverAsync(string url)
    {
        Bitmap? bitmap = await _imageLoader.LoadAsync(url).ConfigureAwait(false);
        if (bitmap is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => CoverBitmap = bitmap);
    }
}
