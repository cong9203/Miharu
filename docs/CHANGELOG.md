# Changelog

All notable changes to Miharu are documented in this file.

## [0.1.0] - 2026-12-26

### Added
- **Local Library & Scanning:** Incremental scanner supporting 2-tier (`Root/Series/Chapter`), 3-tier volume (`Root/Series/Vol/Chapter`), nested category subfolders (`Root/Category/Series/...`), and loose-image chapters for `CBZ`/`ZIP` archives and image folders, with path-traversal and Zip Bomb protection (`ArchiveSecurityGuard`, `BoundedReadStream`) and XXE-safe `ComicInfo.xml` parsing.
- **SQLite Persistence:** Local SQLite database (`Microsoft.Data.Sqlite` + `Dapper`) in WAL mode with versioned migrations, storing library roots, series metadata, chapters, favorites, and per-chapter reading progress in Installed (`%LOCALAPPDATA%\Miharu`) or Portable mode.
- **Cover Pipeline & Adaptive Color:** Off-thread `SkiaSharp` WebP thumbnail caching and 24-bucket HSL dominant color extraction with WCAG AA contrast clamping (`AdaptiveColorCalculator`) for Library global accents and Series Details cover-tinted backdrops.
- **Zero-Theme Internal Floating Glass UI:** Custom Avalonia 12.2.2 design system (`Miharu.Desktop/DesignSystem/`) with Light/Dark parity, native `Visual.BackdropEffect` (`BlurEffect`) on `GlassSurface` panels and cards (live blur automatically disabled when hidden, collapsed, or turned off), zero-dependency `MiharuIcon` backed by `@phosphor-icons/core` SVG paths, borderless custom titlebar (`WindowDecorations="BorderOnly"`), and compact collapsible Sidebar with integrated branding.
- **Library, Category Browsing, Favorites & Continue Reading:** Folder-first `SubFolderCategories` view (`"All Series"` + nested subfolder cards with `"Back to Folders"` breadcrumb), instant title/author/tag search, natural/recent sorting, persistent Favorites shelf, and Continue Reading shelf with page-level progress.
- **Series Details:** Cover-tinted Series Details screen with metadata, tag chips, summary, Favorite sync, primary Continue / Start Reading CTA, and naturally sorted chapter list with progress bars and Mark Read / Unread toggles.
- **Immersive Zero-Copy SkiaSharp Reader:** Custom `ReaderCanvas` rendering ref-counted `SKImage` pages directly onto `SKCanvas` via `ICustomDrawOperation` and `ISkiaSharpApiLeaseFeature`, backed by `Miharu.ReadingEngine` (`ReadingSession`, `PageCacheCoordinator`, ±2 prefetching, stale-load cancellation, 256 MB LRU budget). Supports Single Page, Double-Page Spread (RTL/LTR + cover offset), Webtoon vertical strip with GPU-safe 4096px tiling, cursor-anchored zoom/pan, keyboard/mouse navigation, `ChapterTransitionMode.Interstitial` chapter boundaries, auto-hiding Top/Bottom Glass HUD bars, Settings popover, Fullscreen (`F`/`F11`), and debounced off-thread SQLite progress persistence with safe async flush on window close.
