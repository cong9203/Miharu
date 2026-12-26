# Changelog

All notable changes to Miharu are documented in this file.

## [0.1.2] - 2026-12-26

### Added
- **Series Metadata Editor & `ComicInfo.xml` Fields:** Extended `Series` and `ComicInfo.xml` parsing (`ComicInfoXmlParser`, `LocalLibraryScanner`) with `Year` and `Characters`, plus an idempotent SQLite v2 migration (`v002_SeriesMetadataFields`) adding `Year`, `Characters`, and `IsMetadataUserEdited`. `LocalLibraryScanner` now falls back to reading `ComicInfo.xml` from the first `.cbz`/`.zip` archive when not present in the series folder, and preserves user-edited metadata across rescans.
- **In-View Metadata Editor Modal:** Added an **Edit Metadata** button and `GlassSurface` modal overlay on `SeriesDetailsView` (`EditMetadataViewModel`) to edit Title, Writer, Penciller, Release Year, Tags, Characters, and Summary off-thread via `LibraryOrchestrator.UpdateSeriesMetadataAsync`, with a **Reload from ComicInfo.xml** action and immediate refresh across Series Details, Library cards, and Search (now also matching `Characters` and `Year`).
- **Responsive Auto-Fit Card Grids:** Added `ResponsiveAutoFitPanel` and `AspectRatioBox` (2:3 cover aspect ratio) across Library, Favorites, and Continue Reading so every row fills 100% of available width with zero trailing right gap.

### Changed
- **Unified Floating Glass Workspace Card & True Progressive Blur:** Consolidated Library, Favorites, and Continue Reading into a single unified `GlassSurface` card beside the Sidebar with a floating single-row header inside the card, `OpacityMask` top/bottom alpha fade on the `ScrollViewer`, and transparent stepped `BackdropEffect` progressive blur strips (`ProgressiveBlurStrip`) so cards dissolve smoothly with zero opaque rectangular seams. Individual manga and folder cards inside the grid use lightweight rounded borders (`Brush.Surface.Card`) with no per-card `BackdropEffect`.

### Fixed
- **Velopack Update Error Handling:** Replaced raw HTTP `404 (Not Found)` / network error strings in Settings → **Check for Updates** (`AppUpdateService`) with concise user-facing messages while keeping `GithubSource` download and restart-to-apply intact.
- **Square White Corners on `ComboBox` & `ToolTip`:** Added transparent `PopupRoot` and `OverlayPopupHost` templates, enabled `Win32PlatformOptions.OverlayPopups = true` and `ShouldUseOverlayLayer="True"` on `ComboBox` popups, and added outer shadow padding so rounded popups and tooltips render cleanly in Light and Dark modes.
- **Collapsed Sidebar Alignment:** Centered the app icon, expand toggle, navigation icons, and Settings icon horizontally when the Sidebar is collapsed.

## [0.1.0] - 2026-12-26

### Added
- **Local Library & Scanning:** Incremental scanner supporting 2-tier (`Root/Series/Chapter`), 3-tier volume (`Root/Series/Vol/Chapter`), nested category subfolders (`Root/Category/Series/...`), and loose-image chapters for `CBZ`/`ZIP` archives and image folders, with path-traversal and Zip Bomb protection (`ArchiveSecurityGuard`, `BoundedReadStream`) and XXE-safe `ComicInfo.xml` parsing.
- **SQLite Persistence:** Local SQLite database (`Microsoft.Data.Sqlite` + `Dapper`) in WAL mode with versioned migrations, storing library roots, series metadata, chapters, favorites, and per-chapter reading progress in Installed (`%LOCALAPPDATA%\Miharu`) or Portable mode.
- **Cover Pipeline & Adaptive Color:** Off-thread `SkiaSharp` WebP thumbnail caching and 24-bucket HSL dominant color extraction with WCAG AA contrast clamping (`AdaptiveColorCalculator`) for Library global accents and Series Details cover-tinted backdrops.
- **Zero-Theme Internal Floating Glass UI:** Custom Avalonia 12.2.2 design system (`Miharu.Desktop/DesignSystem/`) with Light/Dark parity, native `Visual.BackdropEffect` (`BlurEffect`) on `GlassSurface` panels and cards (live blur automatically disabled when hidden, collapsed, or turned off), zero-dependency `MiharuIcon` backed by `@phosphor-icons/core` SVG paths, borderless custom titlebar (`WindowDecorations="BorderOnly"`), and compact collapsible Sidebar with integrated branding.
- **Library, Category Browsing, Favorites & Continue Reading:** Folder-first `SubFolderCategories` view (`"All Series"` + nested subfolder cards with `"Back to Folders"` breadcrumb), instant title/author/tag search, natural/recent sorting, persistent Favorites shelf, and Continue Reading shelf with page-level progress.
- **Series Details:** Cover-tinted Series Details screen with metadata, tag chips, summary, Favorite sync, primary Continue / Start Reading CTA, and naturally sorted chapter list with progress bars and Mark Read / Unread toggles.
- **Immersive Zero-Copy SkiaSharp Reader:** Custom `ReaderCanvas` rendering ref-counted `SKImage` pages directly onto `SKCanvas` via `ICustomDrawOperation` and `ISkiaSharpApiLeaseFeature`, backed by `Miharu.ReadingEngine` (`ReadingSession`, `PageCacheCoordinator`, ±2 prefetching, stale-load cancellation, 256 MB LRU budget). Supports Single Page, Double-Page Spread (RTL/LTR + cover offset), Webtoon vertical strip with GPU-safe 4096px tiling, cursor-anchored zoom/pan, keyboard/mouse navigation, `ChapterTransitionMode.Interstitial` chapter boundaries, auto-hiding Top/Bottom Glass HUD bars, Settings popover, Fullscreen (`F`/`F11`), and debounced off-thread SQLite progress persistence with safe async flush on window close.
