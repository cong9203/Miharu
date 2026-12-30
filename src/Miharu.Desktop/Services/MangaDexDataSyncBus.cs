namespace Miharu.Desktop.Services;

/// <summary>
/// Lightweight in-process change bus synchronizing saved MangaDex titles, chapter reading progress,
/// and cached update feed changes across <c>MangaDexView</c>, <c>MangaDexDetailView</c>, and <c>ReaderView</c>.
/// </summary>
public sealed class MangaDexDataSyncBus
{
    public event EventHandler<string?>? SavedMangaChanged;
    public event EventHandler<string?>? ReadingProgressChanged;
    public event EventHandler? UpdatesFeedChanged;

    public void NotifySavedMangaChanged(string? mangaId = null) =>
        SavedMangaChanged?.Invoke(this, mangaId);

    public void NotifyReadingProgressChanged(string? mangaId = null) =>
        ReadingProgressChanged?.Invoke(this, mangaId);

    public void NotifyUpdatesFeedChanged() =>
        UpdatesFeedChanged?.Invoke(this, EventArgs.Empty);
}
