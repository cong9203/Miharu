# Architecture

Miharu follows a strict **4-layer architecture** designed for fast offline performance in **v0.1.0**, while keeping clean extension seams for **Online Sources (v0.3.0)** and **Self-hosted Servers (v1.0.0)**.

## Dependency Graph

```mermaid
flowchart TD
    Desktop["Miharu.Desktop<br/>(Avalonia UI 12, MVVM, Design System)"]
    Engine["Miharu.ReadingEngine<br/>(UI-agnostic Reading Logic)"]
    Infra["Miharu.Infrastructure<br/>(Scanner, CBZ/ZIP, SkiaSharp, SQLite)"]
    Core["Miharu.Core<br/>(Domain Models & Interfaces)"]
    CoreTests["Miharu.Core.Tests (xUnit v3)"]
    EngineTests["Miharu.ReadingEngine.Tests (xUnit v3)"]
    InfraTests["Miharu.Infrastructure.Tests (xUnit v3)"]
    DesktopTests["Miharu.Desktop.Tests (xUnit v3)"]

    Desktop --> Core
    Desktop --> Engine
    Desktop --> Infra
    Engine --> Core
    Infra --> Core
    CoreTests --> Core
    EngineTests --> Engine
    EngineTests --> Core
    InfraTests --> Infra
    InfraTests --> Core
    DesktopTests --> Desktop
```

## Layer Responsibilities

### 1. `Miharu.Core`
- Pure .NET class library (`net11.0`) with **zero external NuGet dependencies**.
- Owns domain models (Series, Chapter, Volume, Page, ReadingProgress, LibrarySource, Metadata, Shelf, `ChangelogRelease` / `ChangelogSection` / `ChangelogSectionKind` with pure zero-reflection `ChangelogParser`, `ReaderItemSettings` with `PageTransitionMode`, `ReaderColorFilterSettings`, `LastReadState`, `ColorFilterMatrixBuilder`), strictly decoupled Online Pixiv (`PixivArtwork`, `PixivArtistProfile`, `PixivTagInfo`, `PixivUrlParser`, `PixivPreloadWindowCalculator`, `PixivRankingModeMapper`) and Online MangaDex (`MangaDexManga`, `MangaDexChapter`, `MangaDexAtHomeServer`, `MangaDexUrlParser`, `MangaDexLanguage`, `MangaDexContentRating`, `MangaDexPublicationDemographic`, `MangaDexBrowseQuery`, `MangaDexMangaStatistics`, `MangaDexCoverArt`, `MangaDexRelatedMangaLink`, `MangaDexSavedMangaRecord`, `MangaDexReadingProgress`, `MangaDexUpdateEntry`, `MangaDexChapterDeduplicator`, `MangaDexUpdateAutoQueueSelector`) domain models/helpers, and pure Hybrid Downloader domain models/helpers (`DownloadJob` with `QueuePriority`, `DownloadSourceKind`, `DownloadSourceRule`, `DownloadUrlClassifier`, `DownloadPathTemplateResolver`, `DownloadTelemetryFormatter`, `RollingSpeedTracker`).
- Owns core abstraction interfaces (`ISourceProvider`, `IPageProvider`, `IMangaSource`, `ILibraryRepository`, `IReaderSettingsRepository`, `IFileAssociationService`, `IMetadataParser`, `IComicInfoWriter`, `ILibraryFolderWatcher`, decoupled `IPixivAuthService`, `IPixivApiClient`, `IPixivImageClient`, `IPixivStorageRepository`, `IMangaDexApiClient`, `IMangaDexImageClient`, `IMangaDexStorageRepository`, plus `IDownloadQueueRepository`, `IDownloadSourceHandler`, `IDownloadPostProcessor`, and `IGalleryDlToolManager`), `LibraryScanBatch`, `SupportedMediaFormats` (canonical reader vs. downloader image and archive/PDF extension registries), and shared launch/drop classifier (`LaunchTargetClassifier`).
- Contains no UI, SkiaSharp, SQLite, or Windows-specific types.

### 2. `Miharu.ReadingEngine`
- UI-agnostic class library referencing **`Miharu.Core` only**.
- Owns reading session state, pagination (single/double/spread/webtoon modes), RTL/LTR direction logic, viewport zoom/fit math, and lookahead preloading policies.
- Emits UI-independent commands/states consumed by `Miharu.Desktop` ViewModels.
- Zero references to `Avalonia.*`.

### 3. `Miharu.Infrastructure`
- Concrete implementations of `Miharu.Core` interfaces.
- **Local Library Scanner & Auto-Watch:** Discovers series folders, image folders, comic archives (`CBZ`/`ZIP`/`CBR`/`CB7`), and `PDF` documents on disk using bulk chapter snapshotting (`GetChaptersByRootAsync`) and series-boundary chunked SQLite transaction commits (`ApplyScanBatchAsync`, `MaxOperationsPerBatch = 200`), paired with `LibraryFolderWatcherService` (debounced `FileSystemWatcher` filtering temp/system files including `.miharu.tmp`, per-root error isolation, and scoped self-write suppression with post-release grace).
- **Archive, PDF & Metadata Pipeline:** Built-in `System.IO.Compression` (`CBZ`/`ZIP`), pure C# `SharpCompress` (`CBR` RAR/RAR5 and `CB7` 7-Zip, including RAM-bounded sequential `SolidArchiveSession` extracted into its own file for solid archives), direct `.NET 11` `[LibraryImport("pdfium")]` PDFium (`bblanchon.PDFium.Win32`, Apache-2.0) rendering straight into `SKBitmap` buffers via `FPDF_FILEACCESS` (`[UnmanagedCallersOnly]`) and `IDirectSkiaPageProvider`, XXE-safe `ComicInfoXmlParser`, and unknown-element-preserving atomic `ComicInfoXmlWriter` (writing series folders directly and rewriting standalone `.cbz`/`.zip` files via sibling `.miharu.tmp` swaps), strictly blocking path traversal (`../`) and enforcing decompression size limits against Zip Bombs.
- **Image Pipeline & Shared Helpers:** Shared `SkiaSharp` (version-aligned with `Avalonia.Skia` 12.x) for off-thread decoding, off-thread `WhiteMarginCropDetector` bounding-box detection (zero bitmap copy), thumbnailing, deterministic disposal, bounded LRU caching, and dominant cover color extraction, plus internal `FileSystemCleanup` and `SqliteValueConverter` utilities shared across Infrastructure components.
- **Persistence:** Direct `Microsoft.Data.Sqlite` (`SqliteCommand` + `SqliteDataReader`, WAL mode, zero reflection for Native AOT) for library indexing (`SqliteLibraryRepository` decomposed into cohesive `Series`, `Chapters`, `ShelvesAndProgress`, and `ScanBatch` partials), metadata caching, reading history, batched multi-select transactions, virtual custom shelves (`v005_CustomShelves`: `Shelves`, `ShelfSeries` with non-destructive `ON DELETE CASCADE` links; `v009_CustomShelfIcons`: `IconKey TEXT NOT NULL DEFAULT 'BookOpen'`), per-item Reader settings and last-read state (`v006_ReaderItemSettings`: `ReaderItemSettings`, `ReaderLastReadState` via `SqliteReaderSettingsRepository`; `v011_ReaderPageTransition`: `ReaderItemSettings.PageTransition INTEGER NOT NULL DEFAULT 0`), dedicated isolated Pixiv tables (`v004_PixivOnlineStorage`: `PixivSavedArtworks`, `PixivSavedArtists`, `PixivFavoriteTags`) managed by `SqlitePixivStorageRepository`, persistent download queue jobs (`v007_DownloaderQueue`: `DownloadJobs` via `SqliteDownloadQueueRepository` with source-generated `DownloadMetadataJsonContext`), dedicated isolated MangaDex offline-first tables (`v008_MangaDexOnlineStorage`: `MangaDexSavedManga`, `MangaDexReadingProgress`, `MangaDexUpdateFeed`) managed by `SqliteMangaDexStorageRepository`, and Downloader/Auto-Queue upgrades (`v010_DownloaderProAndAutoQueue`: `DownloadJobs.QueuePriority` with `IX_DownloadJobs_StatusPriority`, and `MangaDexSavedManga.AutoDownloadUpdates`).
- **Online Pixiv Subsystem (`Miharu.Infrastructure/Pixiv/`):** Strictly decoupled from local scanning and offline library tables. Provides `PixivAuthService` (OAuth Refresh Token exchange with single-flight automatic access-token renewal), `PixivApiClient` (App API v1/v2 + public Web AJAX tag info endpoints), `PixivImageClient` (`i.pximg.net` Referer streaming and resumable file download), and `PixivOnlinePageProvider` / `PixivOnlineMangaSource` (`SourceType.Online`) feeding Miharu's GPU `ReaderCanvas` with zero local library writes.
- **Online MangaDex Subsystem (`Miharu.Infrastructure/MangaDex/`):** Strictly decoupled zero-reflection REST API v5 client (`MangaDexApiClient` with `User-Agent: Miharu/0.7.0`, session-cached `/manga/tag`, full `/manga` filtering/sorting/batch `ids[]`, `/statistics/manga/{uuid}`, `/cover`, `/manga/random`, polite `<= 4 req/s` general and `/at-home/server` pacing, and `429 Retry-After` backoff), `JsonDocument` `MangaDexJsonParser`, `MangaDexImageClient` (plus bounded `1600px` preview decoding without polluting the thumbnail LRU cache), offline-first `SqliteMangaDexStorageRepository` (`v008_MangaDexOnlineStorage`), and fresh-token `MangaDexOnlinePageProvider` / `MangaDexOnlineMangaSource` (`SourceType.Online`) streaming `data` or `dataSaver` pages into `ReaderCanvas` with per-item Reader settings and startup resume for Saved titles (Global Reader Settings only for unsaved titles).
- **Hybrid Downloader Subsystem (`Miharu.Infrastructure/Downloads/`):** Provider-based queue engine (`DownloadQueueService`, decomposed into core, `Execution`, and `Persistence` partials) with persisted `QueuePriority` (`MoveToTopAsync`, dispatching `QueuePriority DESC, CreatedAtUtc ASC`), serialized `_persistGate` -> `_stateLock` gating (preventing concurrent duplicate enqueues and stale progress ticks from overwriting terminal states), `JobCompleted` / `JobFailed` events driving Desktop's coalescing `AppToastService`, dynamic `1–8` global concurrency, polite per-domain concurrency caps, startup crash recovery (`Downloading`/`Packaging` → `Paused`), and debounced Library Auto-Rescan. Combines native authenticated C# `PixivDownloadHandler`, native C# `MangaDexDownloadHandler` (single chapters, batch chapters with scanlation-group disambiguation, and `/title/{id}` expansion), on-demand `gallery-dl.exe` sidecar (`GalleryDlToolManager` under `%LocalAppData%\Miharu\tools\gallery-dl.exe` via official Codeberg Releases `https://codeberg.org/api/v1/repos/mikf/gallery-dl/releases/latest` + UTF-8 `GalleryDlDownloadHandler` with `-j` pre-probe, concurrent stderr draining, `--` end-of-options guards, staging-root path confinement, and `--download-archive` pause/resume), `SkiaSharp` WebP `DownloadThumbnailHelper`, and unified zero-reflection C# `DownloadPostProcessor` (`Original`/`Number`/`Number + Original` naming, `XmlWriter` `ComicInfo.xml`, per-source subfolder templates with collision disambiguation, and Store-mode `ZIP`/`CBZ` packaging).
- **Platform Integration (`Miharu.Infrastructure/Platform/`):** Zero-reflection binary length-prefixed `SingleInstanceIpcProtocol` (consumed by Desktop's per-user Mutex + `PipeOptions.CurrentUserOnly` Named Pipe `SingleInstanceCoordinator`) and non-admin per-user `WindowsFileAssociationService` (`HKCU\Software\Classes` ProgIds `Miharu.CBZ`/`CBR`/`CB7`/`PDF`, `OpenWithProgids`, `Applications\Miharu.exe`, optional folder `"Open with Miharu"` verb, safe `UnregisterCurrentUserAssociations()` cleanup preserving unrelated apps, and `[LibraryImport("shell32.dll")]` `SHChangeNotify`, strictly respecting `UserChoice`). Also exposes `ISolidArchiveCacheProbe` so thumbnail strips never advance or thrash sequential solid `.cb7`/`.cbr` streams.

### 4. `Miharu.Desktop`
- Avalonia UI 12 desktop executable (`WinExe`, `<AssemblyName>Miharu</AssemblyName>` publishing `Miharu.exe` with `<RootNamespace>Miharu.Desktop</RootNamespace>` and `avares://Miharu/...` resource URIs) compiled with **Native AOT** (`PublishAot=true`, `StripSymbols=true`, `OptimizationPreference=Speed`) targeting Windows 10/11 (`win-x64`).
- **Zero-Theme Base:** No `Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`, or `Material.Icons.Avalonia`. All control templates and tokens live under `src/Miharu.Desktop/DesignSystem/`.
- MVVM presentation layer using `CommunityToolkit.Mvvm` with compiled bindings enabled (`AvaloniaUseCompiledBindingsByDefault=true`), `System.Text.Json` source generation (`AppSettingsJsonContext`), and explicit compile-time `DataTemplate` mappings (zero reflection fallback).
- Houses the Design System resource dictionaries (Light/Dark tokens, Internal Floating Glass styles, adaptive dynamic color services).
- Renders manga pages using **zero-copy SkiaSharp leasing** via `ISkiaSharpApiLeaseFeature` inside a custom reader control, paired with a separate bounded LRU `ReaderThumbnailCache` (`Bgra8888` premultiplied `WriteableBitmap`, ref-pinned visible tiles, UI-thread disposal) feeding the virtualized horizontal Reader thumbnail strip.
- Composition root wiring `Core`, `ReadingEngine`, and `Infrastructure`, bundling `LICENSE` and `THIRD-PARTY-NOTICES.md` alongside published Windows binaries.
- **Security & Platform Helpers (`Miharu.Desktop/Services/`):** Zero-NuGet `[LibraryImport("crypt32.dll")]` `WindowsDpapiProtector` encrypts `AppSettings.PixivRefreshToken` at rest (`dpapi:<base64>`, automatic transparent plaintext migration on load, `LocalFree` + `ZeroMemory` cleanup); `CrashLogger` applies compiled `[GeneratedRegex]` redaction for tokens, `Authorization` headers, and cookies; `DesktopShellLauncher` centralizes validated `http`/`https` external launches and quote/control-char-safe `explorer.exe` invocation; `IAppUpdateService` / `AppUpdateService` coordinates Velopack updates and bounded (`256 KiB`), SemVer-validated GitHub Releases API notes retrieval alongside embedded `docs/CHANGELOG.md` (`Miharu.Desktop.Assets.CHANGELOG.md`); `DragDropSessionCoordinator` encapsulates per-drag-session classification and memoization; `LibraryOrchestrator` coordinates reference-counted shutdown lifetime for `_scanGate` and `_shutdownCts` so rapid close cancels active scans without `ObjectDisposedException`.
- **Shared Controls & ViewModel Architecture (`Miharu.Desktop/`):** All 5 Pixiv browse ViewModels (`PixivRankingsViewModel`, `PixivFollowingViewModel`, `PixivFavoriteTagsViewModel`, `PixivSavedViewModel`, `PixivSearchViewModel`) share `PixivBrowseViewModelBase` (with disposal-safe `CancellationToken` capture in `ResetLoadCts()`); oversized Desktop classes are decomposed into cohesive `partial class` files (`MainWindowViewModel` → `Navigation`, `Toolbars`, `LibraryAndShelves`, `ReaderLaunch`, `ModalsAndUpdates`; `ReaderViewModel` → `Navigation`, `SettingsAndColor`, `Thumbnails`, `Persistence`; `SettingsViewModel` → `GeneralAndStorage`, `AppearanceAndReader`, `OnlineAndDownloads`, `UpdatesAndAbout`; `MangaDexViewModel` → `BrowseAndFilters`, `SavedAndUpdates`; `MangaDexDetailViewModel` → `MetadataAndCovers`, `Chapters`, `Downloads`; `MainWindow` → `Animations`, `WindowChromeAndDragDrop`; `ReaderCanvas` → `Rendering`, `InputAndTransitions`, plus standalone `ReaderDrawOperation.cs`); `SettingsView.axaml` hosts modular compiled-binding tab and dialog sub-views under `Views/Settings/` (`MainWindow.axaml` and `ReaderView.axaml` remain intact to preserve `PART_*` animation and popup `NameScope` hooks); `EditMetadataModal` (`IMetadataEditorViewModel`) unifies single-series and batch metadata editing; `ShelfPickerPopupContent` (`IShelfPickerOption`) unifies all 4 shelf picker popups; `WindowCaptionButtons` consolidates custom titlebar caption handlers across detail views; `SeriesDetailsView` and `MangaDexDetailView` use height-constrained `Grid (Auto, Auto, *)` layouts with adaptive Hero `MaxHeight`, `VirtualizingStackPanel` chapter lists, and a `Chapters | Related (N)` `SegmentPill` switcher on MangaDex.

## Testing Strategy

| Project | Framework | Scope |
| :--- | :--- | :--- |
| `tests/Miharu.Core.Tests` | xUnit v3 (`OutputType=Exe`) | Domain models, value invariants, core contracts. |
| `tests/Miharu.ReadingEngine.Tests` | xUnit v3 (`OutputType=Exe`) | Spread pairing (RTL/LTR, cover offset, wide spreads), webtoon tiling/windowing, viewport fit math, ref-counted LRU cache & preload cancellation, reading session transitions. |
| `tests/Miharu.Infrastructure.Tests` | xUnit v3 (`OutputType=Exe`) | Scanner, CBZ/ZIP extraction, `ComicInfo.xml` parsing, SkiaSharp pipeline, direct `Microsoft.Data.Sqlite` repositories. |
| `tests/Miharu.Desktop.Tests` | xUnit v3 (`OutputType=Exe`) | Source-generated `AppSettingsJsonContext` and `AppSettingsService` round-trip persistence and sanitization. |

## Extensibility Boundaries (v0.1.0 → v0.3.0 → v1.0.0)

| Version | Capability | How It Plugs In |
| :--- | :--- | :--- |
| **v0.1.0** (Lean MVP) | Local folders, `CBZ`/`ZIP`, `ComicInfo.xml`, SQLite | Local filesystem `IMangaSource` + archive reader in `Miharu.Infrastructure`. |
| **v0.2.0** (Online Pixiv) | Decoupled Online Pixiv browsing, app-local Saved/Tags, Direct Stream Reader | Dedicated `Miharu.Core/Pixiv`, `Miharu.Infrastructure/Pixiv`, `v004_PixivOnlineStorage` tables, and `PixivOnlineMangaSource` streaming into `ReaderView` without touching local library tables; structured with an `Online` seam ready for future `Downloads`. |
| **v0.3.0** (Additional Online Sources) | External manga source connectors, caching, downloads | Additional `IMangaSource` implementations behind `Miharu.Core` contracts; `Miharu.ReadingEngine` remains unchanged. |
| **v1.0.0** (Self-hosted Servers) | Komga / Kavita / Miharu server sync & multi-device progress | Remote `IMangaSource` + sync adapter implementing repository/progress contracts; Desktop views reuse the same ViewModels and Reader HUD. |

## Non-Negotiable Constraints

1. `Miharu.Core` and `Miharu.ReadingEngine` must never reference `Avalonia.*`.
2. `SkiaSharp` version is pinned centrally in `Directory.Packages.props` and matched to `Avalonia.Skia`'s major/minor baseline.
3. Heavy decoding, archive extraction, and database I/O stay off the UI thread at all times.
