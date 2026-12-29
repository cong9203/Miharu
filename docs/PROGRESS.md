# Progress — Miharu

## Current Status

- **Milestone:** v0.3.0 (Bug Fixes, Custom Shelves, Unified Pill Toolbars & Redesigned Cards) — **Complete** (release-ready; `git tag v0.3.0` manual)
- **Active Brief:** Fix Brief #17.1 (`v0.3.0` UI Alignment, Visibility Scope, Pill Unification & Glass-on-Glass Surface Polish)
- **Overall State:** Brief #1 through Fix Brief #17.1 (`v0.3.0` complete) implemented and verified

## Fix Brief #17.1 (`v0.3.0` UI Alignment, Visibility Scope, Pill Unification & Glass-on-Glass Surface Polish) Checklist

- [x] **Popup Positioning & Pill Search Padding (`MainWindow.axaml`, `Inputs.axaml`, `Spacing.axaml`):** Centered `PART_ViewPopup` horizontally beneath `PART_ViewButton` (`Placement="Bottom"`, `HorizontalOffset="0"`, `6px` visual gap), aligned `PART_FilterPopup` flush left-to-left with `PART_FilterButton` (`Placement="BottomEdgeAlignedLeft"`, `HorizontalOffset="-14"` compensating `14px` shadow gutter, `6px` visual gap) opening to the right underneath `Filter | View | Sort`, moved `TextBox` `Padding` onto `PART_Border` with sibling `CharacterEllipsis` `PART_Watermark` and `ClipToBounds="True"` inner `ScrollViewer`, and applied dynamic `.search-pill` (`36,0,16,0`) / `.search-pill.has-clear` (`36,0,36,0`) horizontal padding on both Library and Pixiv search bars
- [x] **Library Root & Pixiv Toolbar Visibility Scope (`MainWindowViewModel.cs`):** Subscribed to `LibrarySection.PropertyChanged` (`IsShowingFolderGrid`, `ShowEmptyLibraryState`, `ShowEmptyRootsState`) and updated `IsShowingBrowseToolbarRightControls` so `Filter | View | Sort` and the vertical divider are hidden on the Library root folder picker (`IsShowingFolderGrid == true`) and on `PixivFollowing`, `PixivFavoriteTags`, `PixivRankings`, and `PixivSearch` (which stay in `Large` grid mode), while remaining visible inside `All Series`, subfolders, Custom Shelves, `Favorites`, and strictly `Pixiv → Saved` (with `Reading Status` hidden on Pixiv)
- [x] **Library & Pixiv Header Action Buttons (`LibraryView.axaml`, `PixivSavedView.axaml`, `PixivFollowingView.axaml`, `PixivFavoriteTagsView.axaml`, `PixivRankingsView.axaml`):** Gave the `Rescan`/`Refresh` circular buttons a frosted Glass-on-Glass circular pill surface (`36×36`) and converted `LibraryView`'s `Add Folder` button into an elongated primary accent pill (`Radius.Capsule`) pairing the Bold `FolderPlus` icon (`IsFilled="False"`) with the `"Add Folder"` label
- [x] **Global Pill (`999px`) Corner Radius Unification (`Buttons.axaml`, `Inputs.axaml`, `CardsAndProgress.axaml`, `ScrollAndOverlays.axaml`, `SeriesDetailsView.axaml`, `SettingsView.axaml`):** Unified `CornerRadius="{StaticResource Radius.Capsule}"` across all standard action buttons, `ToggleButton`, `GhostButtonTheme`, `IconButtonTheme`, `TopCardCaptionButtonTheme`, `NavItemButtonTheme`, `NavSubItemButtonTheme`, `AddShelfButtonTheme` (including `RadiusX="18" RadiusY="18"` on the dashed capsule `Rectangle`), `SegmentedToggleTheme`, all `TextBox` inputs, and all `ComboBox` triggers, while keeping structural containers cleanly concentric (`16px` outer shell/modals, `12px` inner cards/popups, `10px` dropdown/menu rows)
- [x] **Glass-on-Glass Translucent Surfaces (`Colors.axaml`, `Buttons.axaml`, `Inputs.axaml`, `CardsAndProgress.axaml`, `MangaCardView.axaml`, `MangaListRowView.axaml`, `PixivArtworkCardView.axaml`, `PixivArtworkListRowView.axaml`, `MainWindow.axaml`, `LibraryView.axaml`, `SeriesDetailsView.axaml`, `SettingsView.axaml`):** Replaced opaque `#FFFFFF` fills with GPU-free alpha fills (zero extra `BlurEffect` layers): recessed glass pills on `TopCard` (Light `#0D000000`/`#1A000000` -> `#B8FFFFFF`; Dark `#14FFFFFF`/`#1FFFFFFF` -> `#24FFFFFF`), frosted Glass-on-Glass cards & surface buttons on `BottomCard` (Light `#B3FFFFFF`/`#1F000000` -> `#D9FFFFFF`; Dark `#16FFFFFF`/`#24FFFFFF` -> `#22FFFFFF`), and high-opacity frosted popups/dropdowns (`#F0FFFFFF` Light / `#EB181C24` Dark) with full Light/Dark and Glass ON/OFF parity
- [x] Synced `docs/DESIGN_SYSTEM.md` and `docs/PROGRESS.md` (left `docs/CHANGELOG.md` untouched)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (209/209 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`FileVersion=0.3.0.0`, `Ready=True`, `Responding=True`, `Title='Miharu'`, `DwmCloaked=0`, `CornerPref=2`, temporary `artifacts/` deleted)

## Brief #17 (`v0.3.0` Part 2: Unified Pill Toolbars, Filter Popup, View Modes & Redesigned Cards) Checklist

- [x] **Pure Core Filter/Sort Models & Enriched SQLite Progress (`BrowseModels.cs`, `SeriesProgressSummary.cs`, `SqliteLibraryRepository.cs`):** Added `BrowseViewMode` (`Large`, `Small`, `List`), `ReadingStatus`, `ReadingStatusFilter`, `SortDirection`, `LibrarySortField`, `PixivSortField`, `LibraryFilterCriteria`, `PixivFilterCriteria`, and `BrowseSortHelper` in `Miharu.Core`, and enriched `GetSeriesProgressSummariesAsync` in a single `GROUP BY` SQL query with `TotalPages`, `ReadPages`, and `StartedChapters`
- [x] **Unified Pill Toolbars, 2-Section Sort, View Switcher & Dynamic Filter Popup (`MainWindow.axaml` / `.cs`, `MainWindowViewModel.cs`, `AppSettings.cs`, `Inputs.axaml`, `Buttons.axaml`, `Colors.axaml`, `MiharuIconKind.cs`, `PhosphorIconData.cs`):** Built responsive pill-shaped (`999px`) toolbars across Library (including Custom Shelves and Favorites) and Pixiv (`Saved`, `Following`, `Favorite Tag`, `Rankings`, `Search`) with right-aligned `Filter | View | Sort | 1px divider | captions`; added exact-width (`164px`) 2-section Sort dropdown (Field + `Ascending`/`Descending`, Pixiv defaulting to `Default`), persisted `BrowseViewMode` (`Large` / `Small` / `List`) via `AppSettingsJsonContext`, dynamic Filter popup (`Author/Artist`, `Tag`, plus `Reading Status` hidden on Pixiv) with nested-`ComboBox`-safe `MainWindow` tunnel light-dismiss (`IsLightDismissEnabled="False"` + `Esc` + `Deactivated`), and official `@phosphor-icons/core@2.1.1` Bold & Fill paths (`Funnel`, `SquaresFour`, `DotsNine`, `Play`, `DownloadSimple`)
- [x] **Virtualized Large/Small/List Modes & Incremental Shelf Sync (`ResponsiveAutoFitPanel.cs`, `LibraryOrchestrator.cs`, `LibraryViewModel.cs`, `FavoritesViewModel.cs`, `IPixivBrowseToolbarTarget.cs`, all 5 Pixiv Browse ViewModels & Views):** Added `IsListMode` to `ResponsiveAutoFitPanel` for 100% virtualized container-recycled `List` rows alongside `Large` (`196–248px`) and `Small` (`144–176px`) grids; added incremental `SeriesShelfMembershipChanged` event on `LibraryOrchestrator` so toggling custom shelves from cards never tears down cards or closes open Shelf Picker popups; wired client-side filtering, 2-part sorting, and quick-read launch across Library, Favorites, and all 5 Pixiv browse views
- [x] **Redesigned 60+ FPS Manga & Pixiv Cards + List Rows (`SeriesCardViewModel.cs`, `PixivArtworkCardViewModel.cs`, `MangaCardView.axaml`, `PixivArtworkCardView.axaml`, `MangaListRowView.axaml`, `PixivArtworkListRowView.axaml`, `CardsAndProgress.axaml`):** Implemented zero-shadow `-3px` hover lift + accent border highlight (with non-clipping top padding), top-left status / red `R-18` pills, top-right total-page pills (`56p` / `12p`), fade-in center `Read` pill button, conditional flush bottom-edge progress bar, strictly click-isolated equal-width footer buttons (`Favorite`/`Add to` shelf picker on Library; `Save`/disabled `Download` wrapped for guaranteed `"Coming in v0.3.5"` tooltip on Pixiv; compact icon-only buttons in `Small` mode), and virtualized horizontal `List` rows
- [x] Added 12 new xUnit v3 tests across `BrowseFilterAndSortTests` (Core), `SqliteLibraryRepositoryTests` (Infrastructure), and new `tests/Miharu.Desktop.Tests` (`AppSettingsSerializationTests`)
- [x] Finalized `docs/CHANGELOG.md` under `## [0.3.0] - 2026-12-29` consolidating Brief #16 + #17 user-facing entries strictly obeying `AGENTS.md` Section 6
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (209/209 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`FileVersion=0.3.0.0`, `Ready=True`, `Responding=True`, `Title='Miharu'`, `DwmCloaked=0`, `CornerPref=2`, `CompositorCommit (311ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Brief #16 (`v0.3.0` Part 1: Version Bump, 3 Core Bug Fixes & Custom Shelves) Checklist

- [x] **Version Bump (`0.3.0`):** Updated `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` in `Directory.Build.props` to `0.3.0` / `0.3.0.0`, `AppUpdateService` fallback label to `"0.3.0"`, and `.github/workflows/release.yml` default `workflow_dispatch` version to `'0.3.0'`
- [x] **Bug Fix 1 — Series Details Responsive Width on Maximize (`SeriesDetailsView.axaml`):** Removed the narrow `MaxWidth="1040"` cap on the content `StackPanel` inside `ScrollViewer` so the hero header, metadata column, action row, and `Chapters` list smoothly expand across full window widths up to maximized 1080p/2K+ monitors
- [x] **Bug Fix 2 — Pixiv Related Artworks (`PixivApiClient.cs`, `PixivArtworkDetailViewModel.cs`, `PixivArtworkDetailView.axaml`):** Switched `GetRelatedArtworksAsync` from the deprecated `/v1/illust/related` endpoint to `/v2/illust/related?illust_id={id}&filter=for_ios`, replaced silent exception swallowing with `CrashLogger` logging plus `RelatedErrorMessage` / `RetryRelatedArtworksCommand` and graceful `ShowEmptyRelated` empty-state UI
- [x] **Bug Fix 3 — Outside-Click Focus Ring Dismissal (`FocusDismissHelper.cs`, `MainWindow.axaml.cs`, `SettingsView.axaml.cs`):** Added window-level tunnel `PointerPressed` focus dismissal (`IFocusManager.Focus(null)`) for `TextBox` and `ComboBox` controls (preserving text selection, button clicks, scrollbar drags, open popups/menus, and keyboard `:focus-visible` navigation) plus a `ComboBox.IsDropDownOpenProperty` hook so both outside-click light-dismiss and pointer selection clear stuck accent focus rings on the very first click
- [x] **Custom Shelves Persistence (`Shelf.cs`, `ILibraryRepository.cs`, `SqliteDatabaseInitializer.cs`, `SqliteLibraryRepository.cs`, `LibraryOrchestrator.cs`):** Added pure `.NET 11` `Shelf` model (`MaxCustomShelves = 4`), idempotent SQLite migration `v005_CustomShelves` (`Shelves` + `ShelfSeries` with composite PK and non-destructive `ON DELETE CASCADE` links), direct AOT-safe `Microsoft.Data.Sqlite` CRUD/ordering/membership methods, and off-thread `LibraryOrchestrator` APIs (`CreateShelfAsync`, `RenameShelfAsync`, `ReorderShelvesAsync`, `DeleteShelfAsync`, `ToggleSeriesInShelfAsync`, `GetShelfIdsForSeriesAsync`)
- [x] **Sidebar Custom Shelves, Zero-Theme ContextMenu, Library Filtering & Series Details Shelves Picker (`Buttons.axaml`, `ScrollAndOverlays.axaml`, `MiharuIconKind.cs`, `PhosphorIconData.cs`, `ShelfNavItemViewModel.cs`, `MainWindow.axaml` / `.cs`, `MainWindowViewModel.cs`, `LibraryViewModel.cs`, `LibraryView.axaml`, `SeriesDetailsViewModel.cs`, `SeriesDetailsView.axaml`):** Added Zero-Theme Light/Dark `ContextMenu` (`12px` outer radius) / `MenuItem` (`8px` row radius + `.danger`) / `Separator` templates, dashed accent `AddShelfButtonTheme` (`+ Add Shelf`, automatically hidden at 4 shelves), thin horizontal divider separating Library/Shelves from Pixiv, lightweight solid Shelf Name modal (`Enter` submit, `Esc` dismiss), right-click management (`Rename Shelf`, `Move Up`, `Move Down`, `Delete Shelf` returning safely to `Library` when active), Library shelf filtering + empty-shelf state + Brief #17-ready `GetShelvesForSeries`/`ToggleSeriesInShelfAsync` methods, and a responsive wrapping action row with a concentric `12px`/`8px` `Shelves` checklist popup on `SeriesDetailsView`
- [x] Added 5 new xUnit v3 tests across `SqliteLibraryRepositoryTests` (shelf CRUD/reordering/membership, max-4 limit & blank-name validation, non-destructive shelf deletion preserving series and disk files, cascade on series delete) and `PixivJsonAndStorageTests` (`/v2/illust/related` endpoint, `next_url` pagination, invisible filtering, multi-page & `ugoira` parsing)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (197/197 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.3.0.0`, `Title='Miharu'`, `DwmCloaked=0`, `CornerPref=2`, `CompositorCommit (269ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Fix Brief #15.4 (`v0.2.5` Performance Fix: 256 MB Skia GPU Cache, Opaque Swapchain & Lightweight Shadows) Checklist

- [x] **Diagnose 10–15 FPS Lag (Glass OFF):** Verified GPU hardware rendering was active (`GPU (OpenGL)` via ANGLE `av_libGLESv2.dll` / `d3d11.DLL` / `dcomp.dll`), virtualization (`ResponsiveAutoFitPanel`) was healthy (`25–35` realized containers), and decoded covers were compact (`400x400` local, `540x540` Pixiv max). Isolated 3 real bottlenecks: default `28.1 MB` Skia GPU resource cache (`29,491,200` bytes), unnecessary `ActualTransparencyLevel=Transparent` swapchain on an opaque `MainWindow`, and expensive double-pass `36px`/`18px` `BoxShadow` blurs on `Shadow.GlassPanel` and `Shadow.Popover`
- [x] **Raise Skia GPU Resource Cache (`Program.cs`):** Configured `.With(new SkiaOptions { MaxGpuResourceSizeBytes = 256L * 1024 * 1024 })` (`268,435,456` bytes) to eliminate texture, mipmap, and render-target eviction thrashing
- [x] **Force Opaque Swapchain (`MainWindow.axaml`):** Set `TransparencyLevelHint="None"` so `ActualTransparencyLevel` resolves to `None` while preserving Windows 11 `DWMWCP_ROUND` (`CornerPref=2`) outer corners
- [x] **Replace Double-Blur Elevation Shadows (`Elevation.axaml`):** Replaced double-pass `Shadow.GlassPanel` (`36px`) and `Shadow.Popover` (`18px`) with lightweight single-pass `12–14px` shadows in Light and Dark themes while keeping live `HeaderBlurBackdrop` blur, `GlassSurface.axaml`, `SmoothScrollBehavior`, and virtualization intact
- [x] **Verified Before vs. After (Zero-I/O Profiler, Then Stripped):** Library scroll jumped to `58.5 FPS` (`P50=16.7ms`), Pixiv scroll to `57.5–59.8 FPS` (`P50=16.7ms`, even with Glass ON + live `HeaderBlurBackdrop`), Settings Open to `56.4–62.7 FPS` (`P50=16.6–16.7ms`), and Settings Close to `66.6–67.2 FPS` (`P50=16.6ms`); noted active display is `120 Hz` (`Intel Iris Xe Graphics`, `1920x1080`) while `P50` sits at `16.6–16.7ms` (60Hz render pacing) — no risky timer hacks added
- [x] **Stripped All Temporary Diagnostic Probes:** Reverted `RendererDiagnostics.DebugOverlays`, `SkiaBackendProbeControl`, and all `[DIAG]` / in-memory frame loggers cleanly across `MainWindow.axaml.cs`, `ResponsiveAutoFitPanel.cs`, `SmoothScrollBehavior.cs`, `AsyncCoverImageLoader.cs`, and `PixivRemoteImageLoader.cs`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.5.0`, `Title='Miharu'`, `DwmCloaked=0`, `CornerPref=2`, `CompositorCommit (510ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Fix Brief #15.3 (`v0.2.5` Hotfix: Zero-Flash Settings Fade In/Out & Restore Live `HeaderBlurBackdrop`) Checklist

- [x] **Eliminate 100%-Opacity Flash on Settings Modal Open (`MainWindow.axaml`, `MainWindow.axaml.cs`):** Kept `PART_SettingsOverlay` at `Opacity="0"` by default (including off-screen pre-warm) and drove pure Fade In / Fade Out with Avalonia's deterministic UI-synchronized `DoubleTransition` on `Opacity` — clearing `Transitions = null` and setting `Opacity = 0`, `IsHitTestVisible = true`, `IsVisible = true` before deferring `160ms` `CubicEaseOut` Fade In (`Opacity = 1`) to the next `RequestAnimationFrame` tick (generation-guarded), and fading out (`140ms` `CubicEaseIn`) before clearing `Transitions = null`, keeping `Opacity = 0`, hiding `PART_SettingsOverlay`, and calling `NotifySettingsCloseAnimationCompleted()` after `155ms`
- [x] **Restore Real Live Blur in `HeaderBlurBackdrop` (`HeaderBlurBackdrop.cs`):** Restored native `Visual.BackdropEffect` (`BlurEffect`, `BackdropEffectBoundsSource.Layout`, `ClipToBounds = true`) across all manga and Pixiv list headers, reusing a single cached `BlurEffect` instance and shared `Transitions` (zero per-frame allocations), respecting `IsGlassTransparencyEnabled` in Light and Dark modes, and disabling live blur at `VerticalOffset <= 0`, during startup deferral, and during shell transitions
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.5.0`, `Title='Miharu'`, `DwmCloaked=0`, `CompositorCommit (296ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Fix Brief #15.2 (`v0.2.5` Performance & Motion Fix: Virtualized Grids, Scroll Optimization & Pure Fade Settings Modal) Checklist

- [x] **Virtualize All Manga & Pixiv Card Grids (`ResponsiveAutoFitPanel.cs`):** Upgraded `ResponsiveAutoFitPanel` from `Panel` to Avalonia 12's native zero-dependency `VirtualizingPanel` with container recycling (`ItemContainerGenerator` + `_recyclePool`), `EffectiveViewportChanged` buffered row windowing (`BufferRows = 1`), zero intra-row layout invalidation, and tail-append preservation for Pixiv infinite scroll — automatically virtualizing all 10+ Library, Favorites, Continue Reading, and Pixiv grids with 100% Native AOT compatibility
- [x] **Eliminate Scroll Blur & Per-Card Shadow Overhead (`HeaderBlurBackdrop.cs`, `MangaCardView.axaml`, `PixivArtworkCardView.axaml`, `CardsAndProgress.axaml`, `SmoothScrollBehavior.cs`):** Replaced per-frame live `BlurEffect` in `HeaderBlurBackdrop` with a lightweight frosted translucent tint surface, removed resting `BoxShadow` from grid cards (keeping crisp `1px` borders + lightweight hover surface highlight), and tuned `SmoothScrollBehavior` to browser-like `104px` wheel steps with mild acceleration (`+8%`/notch) and `lambda = 11.5` exponential damping (`0.25px` snap)
- [x] **Pure Fade In / Fade Out Settings Modal (`MainWindow.axaml`, `MainWindow.axaml.cs`):** Removed on-click `BitmapCache` toggling (eliminating the ~100ms Frame-0 stall) and removed vertical `Offset.Y` sliding; animated `Opacity` only on the single top-level `PART_SettingsOverlay` compositor visual (`0 -> 1` in `150ms` `CubicEaseOut`, `1 -> 0` in `110ms` `CubicEaseIn`) with generation-guarded close cleanup
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.5.0`, `Title='Miharu'`, `DwmCloaked=0`, `CompositorCommit (319ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Fix Brief #15.1 (`v0.2.5` Hotfix: Smooth Scroll Fix, True 120Hz Settings Animation & Bold Add Folder Icon) Checklist

- [x] **Fix Crawling / Self-Cancelling Smooth Scroll (`SmoothScrollBehavior.cs`):** Replaced the synchronous `_isApplyingOffset` flag with `_lastAppliedY` tolerance checking (`> 2.5px`) so asynchronous pixel-snapped `ScrollChanged` callbacks never cancel in-flight wheel glides; added explicit `ScrollBar` `PointerPressed` and keyboard (`PageUp`/`PageDown`/`Home`/`End`/`Up`/`Down`) cancellation; increased per-notch wheel distance to `132px` with gentle rapid-scroll acceleration (`< 120ms` window, up to `1.44x`), responsive exponential damping (`lambda = 17.0`), and scaled non-integer Windows mouse-wheel delta support (`>= 0.25`) while still passing through horizontal and micro-delta precision-touchpad gestures
- [x] **True 120Hz Settings Modal Open / Close Animation (`MainWindow.axaml`, `MainWindow.axaml.cs`, `MainWindowViewModel.cs`):** Named the background shell container `PART_NormalShellHost`, applied temporary GPU `BitmapCache` to `PART_NormalShellHost` and `PART_SettingsCard` alongside `GlassSurface.SetTransitionBlurPaused(true)` during the ~180ms open and ~145ms close transitions (strictly cleared and guarded by `_settingsAnimationGeneration`), and deferred `SettingsSection.OnActivated()` to `DispatcherPriority.Background` so zero background re-rasterization or I/O runs on open/close frames
- [x] **Bold `FolderPlus` Icon Everywhere (`LibraryView.axaml`, `SettingsView.axaml`):** Switched all 3 `MiharuIconKind.FolderPlus` usages (Library empty state, Library header, and Settings → Library) to `IsFilled="False"` (Bold outline)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.5.0`, `Title='Miharu'`, `DwmCloaked=0`, `CompositorCommit (310ms)`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Brief #15 (`v0.2.5` Polish, Smooth Scroll, Corner Radius Unification & Critical Motion/Startup Fixes) Checklist

- [x] **Version Bump (`0.2.5`):** Updated `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` in `Directory.Build.props` to `0.2.5` / `0.2.5.0`, `AppUpdateService` fallback label to `"0.2.5"`, and `.github/workflows/release.yml` default `workflow_dispatch` version to `'0.2.5'`
- [x] **Fix Settings Modal Open Stall & Close Ghost Flicker (`MainWindow.axaml.cs`, `MainWindowViewModel.cs`, `SettingsView.axaml`):** Added one-time post-uncloak background layout pre-warm for `PART_SettingsOverlay` (at `Opacity=0` with zero ViewModel side-effects), awaited `CompositionBatch.Rendered` before launching synchronized 120Hz `Opacity` + `Offset.Y` open transitions, kept Settings sidebar `GlassSurface` (`UseLiveBackdrop="False"`) visually stable during close, persisted close `Offset` until hide, and guarded the hide timer + deferred `SettingsSection.IsModalOpen = false` with an incrementing animation generation counter
- [x] **Fix Cold-Startup Hollow Transparent Window Flash (`Win32WindowAnimationHelper.cs`, `MainWindow.axaml.cs`):** Reinforced `DWMWA_CLOAK` on `WM_WINDOWPOSCHANGING` (`SWP_SHOWWINDOW`) in addition to constructor + `WM_SHOWWINDOW`, waited for layout + `Compositor.RequestCompositionBatchCommitAsync().Rendered` + post-commit animation frame, and invoked `DwmFlush()` immediately before uncloaking (with safe `450ms` fallback guard)
- [x] **Fix `SegmentPill` Sliding Animation on Pixiv Views (`SegmentPill.cs`):** Guarded initial snap on non-zero `Bounds.Width > 0.5 && Bounds.Height > 0.5` and kept `_thumbTransitions` attached after the initial snap so `Bounds` changes from active `FontWeight` shifts on `TextPillSegmentButtonTheme` never cancel in-flight 120Hz thumb glides
- [x] **120Hz Smooth Mouse-Wheel Scrolling & Scroll Optimization (`SmoothScrollBehavior.cs`, Library/Favorites/ContinueReading/SeriesDetails/Settings/Pixiv views):** Added AOT-safe `SmoothScrollBehavior` (`TopLevel.RequestAnimationFrame` exponential-decay interpolation for discrete mouse-wheel input while passing through precision-touchpad, horizontal wheel, `Ctrl+wheel`, non-scrollable regions, and manual scrollbar drag), switched `ContinueReadingView` card covers to `MediumQuality`, and verified zero per-frame `HeaderBlurBackdrop` invalidations during scrolling
- [x] **Series Details Alignment, Pixiv L-Curve Guide & Phosphor Icon Swaps (`SeriesDetailsView.axaml`, `MainWindow.axaml`, `MiharuIconKind.cs`, `PhosphorIconData.cs`, `MainWindowViewModel.cs`, `SettingsViewModel.cs`):** Bottom-aligned Series Details action buttons flush with the `276px` cover thumbnail via a `RowDefinitions="*,Auto"` hero metadata grid; replaced the straight Pixiv submenu guide with a rounded L-curve (`╰`) aligned under the parent Pixiv icon; updated official `@phosphor-icons/core@2.1.1` Bold & Fill paths for `Info` (About), `GearSix` (Settings), and verified `FolderPlus` (Add Folder)
- [x] **Global 4-Tier Corner Radius Unification (`Buttons.axaml`, `CardsAndProgress.axaml`, `ScrollAndOverlays.axaml`, all Library/Pixiv views):** Enforced `16px` outer shell/modals, `12px` inner cards/popups/cover thumbnails/empty cards, `10px` standard interactive controls (`NavSubItemButtonTheme`, `Back to Folders`, `Back`, `IconButtonTheme`, `TopCardCaptionButtonTheme`, `.size-lg`) with `8px` compact controls/rows (`SettingsLinkRowButtonTheme`, `SegmentedToggleTheme`, `ToolTip`), and `999px` strictly restricted to capsules/badges/chips (unifying `SeriesDetailsView` Character chips to `Radius.Capsule`)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.5.0`, `Title='Miharu'`, `DwmCloaked=0`, uncloaked via `CompositorCommit (309ms)` + `DwmFlush()`, `OverlayLayer=True`, zero runtime log errors; temporary `artifacts/` deleted)

## Brief #14 (`v0.2.0` Full Native AOT Migration & CI/Release Workflow Update) Checklist

- [x] **Enable Native AOT Across the Solution (`Directory.Packages.props`, `Miharu.Core.csproj`, `Miharu.ReadingEngine.csproj`, `Miharu.Infrastructure.csproj`, `Miharu.Desktop.csproj`):** Added `<IsAotCompatible>true</IsAotCompatible>` to all 4 source projects, enabled `<PublishAot>true</PublishAot>`, `<StripSymbols>true</StripSymbols>`, `<OptimizationPreference>Speed</OptimizationPreference>`, and `<BuiltInComInteropSupport>false</BuiltInComInteropSupport>` on `Miharu.Desktop`, and removed `Dapper` centrally
- [x] **Eliminate Reflection & AOT Blockers (`SqliteCommandHelpers.cs`, `SqliteDatabaseInitializer.cs`, `SqliteLibraryRepository.cs`, `SqlitePixivStorageRepository.cs`, `AppSettingsService.cs`, `SettingsViewModel.cs`):** Replaced reflection-based `Dapper` with direct parameterized `Microsoft.Data.Sqlite` commands and typed `SqliteDataReader` mappers preserving exact ISO-8601 `DateTimeOffset` round-trip parsing, nullable column handling, and SQLite integer boolean mapping; migrated `AppSettingsService` to `[JsonSerializable]` `AppSettingsJsonContext` (`UseStringEnumConverter = true`, `WriteIndented = true`, `PropertyNameCaseInsensitive = true`); removed `Dapper` from About Third-Party Licenses; verified all XAML bindings/DataTemplates use compiled bindings with explicit `x:DataType` and Pixiv uses pure `JsonDocument` parsing
- [x] **CI & Release Workflows (`.github/workflows/ci.yml`, `.github/workflows/release.yml`):** Added `.github/workflows/ci.yml` running format, build, test, and real `win-x64` Native AOT publish checks on `windows-latest`; updated `.github/workflows/release.yml` to publish Native AOT `win-x64`, strip `*.pdb` symbols before packing, and run `vpk pack --noPortable` for standalone `.exe` installer + Velopack update feed assets
- [x] **Documentation Sync (`AGENTS.md`, `docs/ARCHITECTURE.md`, `README.md`, `docs/PROGRESS.md`, `docs/CHANGELOG.md`):** Updated architecture, Native AOT publish verification expectations, and user-facing `v0.2.0` changelog
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64` passes (0 `IL2xxx`/`IL3xxx` warnings, 0 errors; 5-file 49.89 MB PDB-stripped payload)
- [x] Published Native AOT `Miharu.Desktop.exe` smoke test passed (`Ready=True`, `Responding=True`, `FileVersion=0.2.0.0`, `Title='Miharu'`, first-frame uncloak `7ms`, `e_sqlite3.DLL` / `libSkiaSharp.DLL` / `av_libGLESv2.dll` / `libHarfBuzzSharp.DLL` loaded, `miharu.db` + `settings.json` verified, zero runtime log errors)

## Fix Brief #13.1 (`v0.2.0` UI Overhaul Hotfix: Flat Nav/Caption Buttons, Compositor Settings Modal & Sliding `SegmentPill`) Checklist

- [x] **Remove Leaked Box-Shadow / Border from Flat Chrome & Nav Buttons (`Buttons.axaml`):** Moved `Shadow.Control` from a local attribute on `PART_Border` to a style setter on standalone `{x:Type Button}` only, and gave `GhostButtonTheme`, `IconButtonTheme` (plus all caption/toolbar icon descendants), and `NavItemButtonTheme` (plus `NavSubItemButtonTheme` and Settings category buttons) dedicated zero-shadow, zero-border flat templates with clean `:pointerover` / `:pressed` / `.active` fills
- [x] **True 120Hz Compositor Settings Modal Animation (`MainWindow.axaml`, `MainWindow.axaml.cs`):** Removed `BitmapCache` toggling and `ScaleTransform` over the live Settings modal; drove `PART_SettingsScrim` (`Opacity`) and `PART_SettingsCard` (`Opacity` + subtle `Offset.Y` `+10px -> 0px` open in `160ms` `CubicEaseOut`, `0px -> +8px` close in `120ms` `CubicEaseIn`) directly via `ElementComposition.GetElementVisual` / `Compositor`
- [x] **Working 120Hz Sliding `SegmentPill` Thumb (`SegmentPill.axaml`, `SegmentPill.cs`):** Hosted `PART_SlidingThumb` inside a `<Canvas>` layer under `PART_ItemsHost` driven by concrete `Canvas.Left` and `Width` `DoubleTransition`s (`200ms`, `CubicEaseOut`) and coalesced `.active` class changes via `DispatcherPriority.Render` so deselection never clears `_lastActiveSegment` before selection, ensuring smooth 120Hz thumb gliding across all segmented pills while snapping cleanly on initial layout
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `Title='Miharu'`, `DwmCloaked=0`, `OverlayLayer=True`, uncloaked via `RequestAnimationFrame`, zero runtime log errors)

## Brief #13 (`v0.2.0` UI Overhaul: Control Redesign, Settings/About Polish, 120Hz Animations & Startup Flash Fix) Checklist

- [x] **Design System Control Redesign & Accent/Monochrome Discipline (`Colors.axaml`, `Elevation.axaml`, `ThemeService.cs`, `Inputs.axaml`, `Buttons.axaml`, `SegmentPill.cs`, `SegmentPill.axaml`):** Added Light/Dark semantic tokens and dynamic `Shadow.FocusRing` in `ThemeService`; redesigned `ComboBox` (Accent focus ring, rotating chevron, elevated monochrome selected item + right-aligned `Check` icon), `TextBox` & Search Box (Accent focus ring, inline circular `SearchClearButtonTheme`, `.error` red validation ring wired to Pixiv Refresh Token), `Button` hierarchy (`PrimaryButtonTheme`, Secondary, `GhostButtonTheme`, `DestructiveButtonTheme`, `.size-sm`/`28px`, `.size-md`/`36px`, `.size-lg`/`42px`, `.icon-square`), and created reusable 120Hz `SegmentPill` with a monochrome sliding glass thumb (snapping cleanly on initial display without `X=0` slide-in and fixing `TextPillSegmentButtonTheme` `PART_Border` horizontal padding clipping) across Settings and all Pixiv browse views
- [x] **Settings, About, Solid Licenses Dialog & Accent `0.2.0` Badges (`SettingsView.axaml`, `SettingsViewModel.cs`, `MainWindow.axaml`, `MainWindowViewModel.cs`, `AppUpdateService.cs`, `MiharuIconKind.cs`, `PhosphorIconData.cs`):** Tightened Settings sidebar-to-content gap to `8px`; enlarged all Settings section titles to `Font.Size.Subtitle`; stripped leading `v` from `AppUpdateService.CurrentVersionLabel` (`0.2.0`) and styled both Sidebar and About version badges with active Accent fill + WCAG `Brush.Text.OnAccent`; added 5 official `@phosphor-icons/core@2.1.1` Bold & Fill icons (`GithubLogo`, `ArrowSquareOut`, `FileText`, `Scales`, `WarningCircle`); redesigned About with tech stack badges, dedicated **Reset Settings** card (`Reset to Defaults` using `DestructiveButtonTheme`), grouped links card (**GitHub Repo**, **Release Notes**, **Acknowledgments / Third-Party Licenses**), and a solid opaque `Brush.Surface.Primary` Licenses dialog (no `GlassSurface` / blur) dismissible via `Close` or `Esc`
- [x] **Smooth 120Hz Animations & Bug Fixes (`MainWindow.axaml`, `MainWindow.axaml.cs`, `Win32WindowAnimationHelper.cs`):** Added 120Hz fade + scale open/close animation for the Settings modal (clearing `CacheMode = null` immediately after open completes), 120Hz expand/collapse + rotating caret animation for the Sidebar Pixiv group, removed the redundant standalone Pixiv search submit button in the Top Card (keeping `Enter` submit, leading icon, and inline clear `×`), and eliminated the empty transparent startup window flash via `DWMWA_CLOAK` (`13`) uncloaked after Avalonia's first rendered frames via `RequestAnimationFrame`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `Title='Miharu'`, `DwmCloaked=0`, `OverlayLayer=True`, uncloaked via `RequestAnimationFrame`, zero runtime log errors)

## Fix Brief #12.1 (`v0.2.0` Part 2: `All | R-18` Filter for Favorite Tag & Search) Checklist

- [x] **Favorite Tag & Search Filter (`IPixivContracts.cs`, `PixivApiClient.cs`, `PixivFavoriteTagsViewModel.cs`, `PixivFavoriteTagsView.axaml`, `PixivSearchViewModel.cs`, `PixivSearchView.axaml`):** Switched the 2-way segmented pill from `All-age | R-18` to **`All` | `R-18`** (defaulting to `All` via `PixivAgeFilter?` = `null`), returning both SFW and R-18 artworks without filtering `x_restrict > 0` and keeping `mode=all` for `/ajax/search/artworks/{tag}` total counts; `R-18` continues enforcing `R-18` query + `x_restrict > 0` + `mode=r18`
- [x] **Rankings Kept As-Is (`PixivRankingsView` / `PixivRankingsViewModel`):** Retained `All-age | R-18` filter matching Pixiv's `/v1/illust/ranking` chart separation
- [x] Updated `PixivJsonAndStorageTests` (`SearchAndTagInfo_AllIncludesSfwAndR18_R18FiltersToR18Only` and `BuildSearchWord` assertions for `null` = `All`)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (192/192 passed)

## Brief #12 (`v0.2.0` Part 2: Online Pixiv Integration) Checklist

- [x] **Strict Architectural Decoupling (`Miharu.Core/Pixiv`, `Miharu.Infrastructure/Pixiv`, `v004_PixivOnlineStorage`):** Added pure `.NET 11` Pixiv domain models, `PixivUrlParser`, `PixivPreloadWindowCalculator`, `PixivRankingModeMapper`, and contracts; added idempotent SQLite migration `v004_PixivOnlineStorage` (`PixivSavedArtworks`, `PixivSavedArtists`, `PixivFavoriteTags`) and `SqlitePixivStorageRepository` strictly isolated from local library tables (`LibraryRoots`, `Series`, `Chapters`, `ReadingProgress`)
- [x] **Pixiv OAuth, App API v1/v2, Public AJAX Tag Info & CDN Streaming (`PixivAuthService`, `PixivApiClient`, `PixivJsonParser`, `PixivImageClient`, `PixivOnlinePageProvider`):** Implemented single-flight OAuth Refresh Token exchange (`X-Client-Time` / `X-Client-Hash`), automatic access-token renewal with 401 retry and rotated token persistence (zero crash-log token exposure), `Referer` image streaming, strict All-age (`x_restrict == 0`) / R-18 (`R-18` query + `x_restrict > 0`) filtering, `ugoira` static preview frame fallback, and resilient public Web AJAX Tag Info parsing (`/ajax/search/tags/{tag}` + `/ajax/search/artworks/{tag}`)
- [x] **Design System Icons, `TickDotsBar` & `TickSliderTheme` (`MiharuIconKind`, `PhosphorIconData`, `TickDotsBar`, `Inputs.axaml`, `Buttons.axaml`):** Added 12 official `@phosphor-icons/core@2.1.1` Bold & Fill icons, built custom `[GeneratedStyledProperty]` `TickDotsBar` + `TickSliderTheme` (oval thumb, accent active track, 6 aligned discrete tick dots `0`–`5`), `TextPillSegmentButtonTheme`, and `NavSubItemButtonTheme`
- [x] **Collapsible Pixiv Sidebar Group, Pixiv Settings & Top Card Search (`MainWindow`, `MainWindowViewModel`, `SettingsView`, `SettingsViewModel`, `AppSettings`):** Added collapsible Sidebar **Pixiv** group (`Saved`, `Following Artist`, `Favorite Tag`, `Rankings`) with subtle vertical guide line and collapsed-rail smart routing to the most recently used Pixiv sub-section (defaulting to `Saved`); added **Pixiv → Online** Settings category (masked Refresh Token + reveal + **Check** button with live status, 3-way **Reading Quality** pill `Fast | Good | Original`, and `0`–`5` **Preload Next Pages** `TickSlider`) cleanly structured for future Downloads; added Pixiv Top Card search (`Tags` / `Title` / `Artist`) and direct Artwork/Artist/Tag URL opening
- [x] **Multi-Source Pixiv Views, Detail, Artist Profile & Direct Online Stream Reader (`PixivSavedView`, `PixivFollowingView`, `PixivFavoriteTagsView`, `PixivRankingsView`, `PixivSearchView`, `PixivArtworkDetailView`, `PixivArtistProfileView`, `PixivRemoteImageLoader`, `ReaderViewModel`):** Implemented all 4 Pixiv browsing sources (with `All Saved Artists` capped at 3 concurrent artist requests to avoid `429` throttling, Rankings disabling Monthly + stepping to Weekly on R-18, and Favorite Tag Info Card), Artwork Detail (auto-hidden Top Card, adaptive cover tint, clickable Author → Artist Profile, clickable Tags + Favorite heart, Related Artworks, no Edit Metadata), Artist Profile, and Direct Online Stream Reading on Miharu's GPU `ReaderCanvas` honoring `PixivReadingQuality` and `PixivPreloadNextPages` (`0`–`5`) with zero local library/progress writes
- [x] Added 33 new xUnit v3 tests across `PixivCoreTests` and `PixivJsonAndStorageTests` covering URL parsing, quality-to-URL mapping, `ugoira` fallback, `0`–`5` preload windows, ranking mode mapping, All-age/R-18 enforcement, Tag AJAX JSON parsing, `v004_PixivOnlineStorage` idempotency, and Saved Artworks/Artists/Favorite Tags CRUD
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (191/191 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `Title='Miharu'`, `OverlayLayer=True`, zero runtime log errors)

## Fix Brief #11.2 (`v0.2.0` Part 1) Checklist

- [x] **Eliminate Exposed 8px Win32/DWM Non-Client Window Frame (`Win32WindowAnimationHelper.cs`, `MainWindow.axaml.cs`):** Hooked `WM_NCCALCSIZE` (zeroing all 4 non-client frame sides in Normal state and insetting by DPI-scaled `SM_CXSIZEFRAME + SM_CXPADDEDBORDER` in Maximized state) + `WM_NCHITTEST` (6px outer edge resize handles) via `Win32Properties.AddWndProcHookCallback`, alongside `DWMWA_BORDER_COLOR (34) = DWMWA_COLOR_NONE (0xFFFFFFFE)` and `DWMWA_USE_IMMERSIVE_DARK_MODE (20)`, eliminating the 8px translucent border around the left/right/bottom edges (`WinRectDelta(L=0 T=0 R=0 B=0)`, `DwmExtDelta(L=0 T=0 R=0 B=0)`) while keeping Windows 11 `DWMWCP_ROUND` rounded corners, 8px shell spacing, and smooth Minimize/Restore/Maximize DWM animations
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (158/158 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `Corner=2`, `WinRectDelta(L=0 T=0 R=0 B=0)`, `DwmExtDelta(L=0 T=0 R=0 B=0)` in Normal/Restored, `(8,8,8,8)` in Maximized)

## Fix Brief #11.1 (`v0.2.0` Part 1) Checklist

- [x] **8px Shell Spacing & Outer Margins (`Spacing.axaml`, `MainWindow.axaml` / `.cs`, `MainWindowViewModel.cs`):** Updated outer window margins and inter-card gaps across Sidebar, Top Card, and Bottom Card from `6px` to `8px` (`Margin.Sidebar = 8,8,0,8`, `ExpandedLeftMargin = 220`, `CollapsedLeftMargin = 80`, `TopCardVisibleMargin = 72`, `TopCardHiddenMargin = 8`, right/bottom `8,8`)
- [x] **Native Windows 11 Rounded Corners & Full Minimize / Restore / Maximize DWM Animations (`Win32WindowAnimationHelper.cs`, `MainWindow.axaml.cs`):** Hooked Avalonia 12's official `Win32Properties.AddWindowStylesCallback` so `WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX` are never stripped across state updates (except Fullscreen), explicitly applied `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND (2)` and `DWMWA_TRANSITIONS_FORCEDISABLED = 0` on open and state changes, and verified `Style=0x16CF0000`/`0x17CF0000`/`0x36CF0000`, `CornerPref=2`, and `TopDelta=0` across Normal, Maximized, Restored, and Minimized transitions
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (158/158 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `CornerPref=2`, `WS_CAPTION | WS_SYSMENU` preserved across all transitions)

## Brief #11 (`v0.2.0` Part 1) Checklist

- [x] **Version Bump (`0.2.0`):** Bumped `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` to `0.2.0` / `0.2.0.0` in `Directory.Build.props` (tag deferred until Part 2)
- [x] **Dropdown Menu Item Spacing (`Inputs.axaml`):** Added `StackPanel Spacing="{StaticResource Space.1}"` (`4px`) `ItemsPanel` and `Padding="5"` on all `ComboBox` dropdown popups while preserving flush left alignment (`HorizontalOffset="-18"`, inner `MinWidth` bound to trigger width)
- [x] **Reader HUD Pill Artifact & Legibility Fix (`GlassSurface.axaml`, `Colors.axaml`, `ReaderView.axaml`):** Replaced `PART_TopInnerHighlight`'s non-uniform `0,1,0,0` border with a flat `1px` top strip clipped inside `PART_ClipHost` (eliminating the stray white curved stroke across capsule pills), and added Light/Dark `Brush.ReaderHud.Fill`, `Brush.ReaderHud.Border`, and `Brush.ReaderHud.TextSecondary` tokens via `.reader-hud` for crisp legibility over both white and dark manga pages
- [x] **Tighter 6px Shell Spacing (`Spacing.axaml`, `MainWindow.axaml` / `.cs`, `MainWindowViewModel.cs`):** Tightened all outer window margins and inter-card gaps across Sidebar, Top Card, and Bottom Card to `6px` (`Margin.Sidebar = 6,6,0,6`, `ExpandedLeftMargin = 216`, `CollapsedLeftMargin = 76`, `TopCardVisibleMargin = 68`, `TopCardHiddenMargin = 6`)
- [x] **Smooth Native Windows Minimize / Maximize / Restore Animations (`Win32WindowAnimationHelper.cs`, `MainWindow.axaml.cs`, `SeriesDetailsView.axaml.cs`):** Restored `WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX` + `DWMWA_TRANSITIONS_FORCEDISABLED = 0` on `MainWindow.OnOpened` and routed caption buttons through `WM_SYSCOMMAND` (`SC_MINIMIZE`, `SC_MAXIMIZE`, `SC_RESTORE`) with verified `0px` non-client top delta across Normal, Maximized, and Restored states
- [x] **Titlebar-Less Reader Mode (`MainWindow.axaml`, `ReaderView.axaml`):** Removed the windowed Reader titlebar strip and window caption buttons completely; placed Back, Title, Fullscreen, and Reader Settings on the top HUD pill with transparent draggable `WindowDecorationProperties.ElementRole="TitleBar"` spaces to the left and right of the top pill in windowed mode
- [x] **Settings Modal Ambient Tint Canvas (`SettingsView.axaml`):** Removed the outer `GlassSurface` wrapper around the right panel so the category header, `X` close button, and grouped setting cards sit directly on the modal's Ambient Tint canvas beside the floating glass category sidebar
- [x] **Metadata Overhaul & Reusable Saved Chips (`Miharu.Core`, `Miharu.Infrastructure`, `LibraryOrchestrator.cs`, `EditMetadataViewModel.cs`, `SeriesDetailsView.axaml`):** Unified `Writer`/`Penciller` into `Author`, removed `Summary`, added `SeriesName` (UI label "Series") with idempotent SQLite migration `v003_MetadataOverhaul` (backfilling `Author` from `Writer`/`Penciller` while preserving legacy columns), switched Edit Metadata to a solid opaque surface, and added off-thread library-wide selectable saved chips for Series, Authors, Release Years, Tags, and Characters
- [x] **Clickable Metadata Filtering & Series Details Header Re-Layout (`MetadataFilter.cs`, `ByteSizeFormatter.cs`, `SeriesDetailsViewModel.cs`, `SeriesDetailsView.axaml`, `LibraryViewModel.cs`, `LibraryView.axaml`, `MainWindowViewModel.cs`):** Made every Tag, Author, Character, and Series on Series Details clickable to open a filtered Library view with an active-filter header and one-click Back navigation; placed compact Chapter Count, Reading Status (`Unread` / `Reading` / `Completed`), and Total Size badges directly beneath the title and positioned the 3 action buttons below the metadata/chips block
- [x] Added xUnit v3 tests covering `v003_MetadataOverhaul` backfill migration, `ComicInfoMetadata.GetResolvedAuthor()`, `MetadataFilter.Matches`, and `ByteSizeFormatter.Format`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (158/158 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.2.0.0`, `NormalTopDelta=0`, `MaxTopDelta=0`, `RestoreTopDelta=0`, `OverlayLayer` active, zero runtime log errors)

## Fix Brief #10.3 (v0.1.3) Checklist

- [x] **120Hz Windows Compositor Pacing (`Program.cs`):** Configured explicit `Win32PlatformOptions` prioritizing `Win32RenderingMode.AngleEgl` + `Win32CompositionMode.WinUIComposition` (with `DirectComposition` and `RedirectionSurface` fallbacks) and `PerMonitorDpiAware` for native 120Hz display VSync
- [x] **Static-Background Glass Fill-Rate Optimization (`GlassSurface.cs`, `MainWindow.axaml`, `SettingsView.axaml`):** Added `GlassSurface.UseLiveBackdrop` (`bool`, default `true`) and set `UseLiveBackdrop="False"` on the static-background shell cards (`PART_Sidebar`, `PART_TopCard`, `PART_BottomCard`, and Settings Modal's 2 cards over the flat Ambient Tint canvas), preserving identical Light/Dark translucent tint, sheen, and specular/hairline borders with zero per-frame GPU `BackdropEffect` blur cost while keeping live `BackdropEffect` active on dynamic overlays (`HeaderBlurBackdrop`, Reader HUD, Confirmation/Metadata modals)
- [x] **Deliberate Fluid `280ms` 120Hz Compositor-Thread Animations (`Motion.axaml`, `MainWindow.axaml` / `.cs`, `MainWindowViewModel.cs`):** Added `Duration.Shell` (`280ms`) with `QuinticEaseOut` across Sidebar (`Width`), Top Card (`Margin`, `RenderTransform`, `Opacity`), and `PART_BottomCard`'s native compositor-thread `CompositionVisual.ImplicitAnimations["Offset"]`; promoted sliding `PART_BottomCard` / `PART_TopCard` to GPU `BitmapCache` textures during the 310ms transition window (turning each 120Hz frame into a single texture blit instead of re-rasterizing 20+ card shadows and the 36px `GlassPanel` shadow), deferred `ResponsiveAutoFitPanel` layout before margin updates to eliminate Frame-0 stalls, and kept primary section views (`LibraryView`, `FavoritesView`, `ContinueReadingView`) mounted persistently so `Library ↔ Series Details` transitions never tear down or rebuild 50+ manga cards
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (150/150 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.3.0`, `OverlayLayer` active, zero stdout/stderr or runtime log errors)

## Fix Brief #10.2 (v0.1.3) Checklist

- [x] **Compositor-Driven 60fps Shell Animations (`MainWindow.axaml` / `.cs` & `GlassSurface.cs`):** Decoupled the Sidebar, Top Card, and Bottom Content Card into a root `<Panel>` so the Bottom Card (hosting 50+ manga covers) uses GPU compositor FLIP `TranslateTransform` animations (`Avalonia.Animation.Animation.RunAsync`) with zero per-frame layout reflow during both Sidebar collapse/expand and Series Details Top Card hide/show; switched Top Card hide/show to pure compositor `RenderTransform` (`translateY(-20px)`) + `Opacity` via `Classes.top-card-hidden`, added `Opacity > 0.01` gating in `GlassSurface.IsEffectiveBlurActive`, and coordinated `GlassSurface.SetTransitionBlurPaused` across every transition
- [x] **Scroll-Triggered Single-Layer 20px `HeaderBlurBackdrop`:** Replaced the multi-band progressive blur with a clean single-layer `Border` `BackdropEffect` (`BlurRadius="20"`, `Height="58"`) + light translucent `Brush.HeaderBlur.Tint` (`#9EFAFBFD` Light / `#A61A1E27` Dark); wired `ScrollViewer.ScrollChanged` across `LibraryView` (both Folder and Series grids), `FavoritesView`, and `ContinueReadingView` so `HeaderBlurBackdrop` remains completely transparent with `BackdropEffect = null` at `VerticalOffset <= 0` and fades in smoothly (`140ms`) only when cards scroll underneath
- [x] **2-Card Floating Glass Settings Modal over Ambient Tint:** Redesigned the centered ~70% Settings modal in `MainWindow.axaml` + `SettingsView.axaml` with a rounded Ambient Tint outer frame hosting 2 separate floating `GlassSurface` cards (`12px` margins/gap) — Left Category Sidebar card and Right Content card (with top-right **`X`** close button and scrollable body) — gated by `SettingsViewModel.IsModalOpen` so blur stays off when closed
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (150/150 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.3.0`, `OverlayLayer` active, zero stdout/stderr or runtime log errors)

## Fix Brief #10.1 (v0.1.3) Checklist

- [x] **Smooth 60fps Sidebar & Series Details Top Card Animations:** Added zero-flicker `GlassSurface.SetTransitionBlurPaused` (pauses GPU `BackdropEffect` recomposition and `RectangleGeometry` clip mutations during the 230ms shell transition window while keeping glass tint, sheen, and borders visible), unified `MainWindow.BeginShellTransitionDeferral` across both `IsSidebarCollapsed` and `IsTopCardVisible` (coordinating `GlassSurface` blur pause + `ResponsiveAutoFitPanel.SetGlobalLayoutDeferred`), kept Top Card translucent with `ClipToBounds="True"` during collapse, and switched `MangaCardView` cover thumbnails to `MediumQuality` mipmapped bilinear filtering
- [x] **Fix `ToggleSwitch` Thumb Overshoot Bounds (`Inputs.axaml`):** Corrected `Canvas#PART_SwitchKnob` to `Width="20" HorizontalAlignment="Left" Margin="3,0,0,0"` (matching Avalonia's `0..PART_SwitchKnob.Bounds.Width` travel contract) so the `30×20` oval thumb stops cleanly flush at `3px` inner inset on both Off (`3..33`) and On (`23..53`) ends of the `56×26` track
- [x] **Slim True Progressive Header Blur (`HeaderBlurBackdrop` & `Colors.axaml`):** Slimmed `HeaderBlurBackdrop` from `Height="76"` to `Height="60"` across `LibraryView`, `FavoritesView`, and `ContinueReadingView` (tight around the `58px` header row), wrapped each of 3 progressive `BlurEffect` layers (`14px` / `7px` / `3px`) inside a parent `Panel` carrying a 6-stop smoothstep `OpacityMask` (so Avalonia's Skia `PushOpacityMask` feathers blurred output to `0%` alpha before the bottom edge with zero hard cutoff), refined Light/Dark `Brush.HeaderBlur.Tint` / `OpaqueFallback` curves, and hooked `HeaderBlurBackdrop` into `GlassSurface.TransitionBlurPausedChanged`
- [x] **Fix Left-Shifted `ComboBox` Dropdown Popups (`Inputs.axaml`):** Set `Placement="BottomEdgeAlignedLeft"` and `WindowManagerAddShadowHint="False"` on `ComboBox` `PART_Popup` with `HorizontalOffset="-18"` matching the `18px` left shadow padding, and moved `MinWidth` binding onto the inner visible dropdown `Border` so all dropdowns (Library Sort, Settings, Reader Settings) align flush with the trigger button's left edge and width
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (150/150 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.3.0`, `OverlayLayer` active, zero stdout/stderr or runtime log errors)

## Brief #10 (v0.1.3) Checklist

- [x] **Version Bump & Inter Typography (`0.1.3`):** Bumped `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` to `0.1.3` / `0.1.3.0` in `Directory.Build.props`; added `Avalonia.Fonts.Inter 12.2.2` centrally in `Directory.Packages.props` and `Miharu.Desktop.csproj`, chained `.WithInterFont()` in `Program.cs`, switched `Font.Family.Primary` to `fonts:Inter#Inter, Segoe UI Variable, Segoe UI, sans-serif`, and applied OpenType tabular numerals (`FontFeatures="+tnum"`) across numeric readouts (version badges, series/folder counts, folder sizes, release year, stats, chapter volumes/pages, progress, cover cache size, zoom percentage, and reader page counter)
- [x] **Fix `ToggleSwitch` Sliding Thumb (`Inputs.axaml`):** Fixed the `ToggleSwitch` `ControlTemplate` to use Avalonia 12's required `Canvas#PART_SwitchKnob` + `Grid#PART_MovingKnobs` hierarchy so the `30×20` white oval thumb slides smoothly across the `56×26` track (`Canvas.Left` `DoubleTransition`) on both click and drag
- [x] **Centered Floating Settings Modal (~70% Window Size):** Replaced the integrated Settings tab with a centered floating `GlassSurface` overlay in `MainWindow` dynamically sized to `70%` of window bounds (clamped `660×460`–`1120×820`) over a non-dismissing dimmed scrim; closes exclusively via the dedicated header **`X`** button or pressing **`Esc`** (cancelling an open confirmation dialog first) while keeping all 5 categories, instant-apply persistence, and confirmation dialogs intact
- [x] **Sidebar Collapse / Expand Lag Elimination:** Added `ResponsiveAutoFitPanel.SetGlobalLayoutDeferred` with a `220ms` deferral window during Sidebar collapse/expand so card grids settle in 1 single clean layout pass instead of re-measuring/resampling covers on every animation tick, and removed duplicate `PART_ClipHost` `RectangleGeometry` mutations in `GlassSurface.cs`
- [x] **7-Color Adaptive Accent Palette & Icon-Only Theme Mode Segmented Pill:** Added `AdaptiveColorCalculator.BuildCuratedPalette` (preserving exact curated Light/Dark hexes) and upgraded `AccentPreset` + `ThemeService` with paired Light/Dark variants for **Sky** (Default, `#5B9BD5` / `#94C2EE`, with automatic legacy `#6366F1` migration), **Sage**, **Mint**, **Lavender**, **Blush**, **Peach**, and **Butter**; rendered Sky left of a subtle vertical divider from the other 6 colors with a crisp double-ring active indicator; replaced the Theme Mode dropdown with a 3-way icon-only segmented pill (`Monitor` / `Sun` / `Moon`)
- [x] **Phosphor Bold & Fill Icon Upgrade:** Added `MiharuIconKind.Monitor`, replaced all 35 icon paths in `PhosphorIconData.cs` with official `@phosphor-icons/core@2.1.1` **Bold** and **Fill** SVG paths (zero `Regular` paths remaining), and bumped icon size tokens (`Sm=16`, `Md=20`, `Lg=26`, `Hero=48`)
- [x] **Smooth Progressive Header Blur (`HeaderBlurBackdrop`):** Upgraded `HeaderBlurBackdrop` (`Height="76"`) to 4 overlapping feathered `Visual.BackdropEffect` (`BlurEffect`) layers with smooth vertical `LinearGradientBrush` `OpacityMask`s and matching vertical `Brush.HeaderBlur.Tint` / `Brush.HeaderBlur.OpaqueFallback` gradients across Library, Favorites, and Continue Reading (strictly disabling live blur when hidden, startup-deferred, or glass transparency is off)
- [x] **Auto-Hide Top Card on Series Details:** Animated the Right Pane Top Card (`Height`, `Margin`, `Opacity`, `IsBlurEnabled`) smoothly out of view when entering `SeriesDetailsView` and back in on return; added a pinned `56px` top header bar inside `SeriesDetailsView` with `← Back to Library`, draggable `TitleBar` surface, and right-aligned Minimize / Maximize-Restore / Close caption buttons
- [x] Added 14 new xUnit v3 tests in `AdaptiveColorCalculatorTests` covering `BuildCuratedPalette` across all 7 Light/Dark presets
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (150/150 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.3.0`, `OverlayLayer` active, zero stdout/stderr or runtime log errors)

## Brief #9.4 (v0.1.2) Checklist

- [x] **Full-Height Sidebar & 2-Card Right Pane (`MainWindow.axaml`):** Removed the standalone top titlebar strip in normal shell mode so the Sidebar `GlassSurface` extends full height (`Margin.Sidebar = 12,12,0,12`) flush with a 2-card right pane — **Top Card** (`56px`, Library Search + Sort on the left when on Library, native OS `TitleBar` drag & double-click-maximize space in the middle, rounded `TopCardCaptionButtonTheme` / `TopCardCloseCaptionButtonTheme` buttons on the far right) and persistent **Bottom Card** hosting all section views; added a slim draggable titlebar only in windowed Reader mode (`IsInReaderMode && !IsFullscreen`)
- [x] **Bottom Card Header Actions & Sidebar Footer:** Kept **Rescan** and **Add Folder** on the right side of the Bottom Card header row in `LibraryView.axaml` (on the same line as `Library` / `← Back to Folders · <Folder>` and item count); moved the Light/Dark theme toggle to the bottom of the Sidebar next to **Settings** separated by a subtle vertical divider (no horizontal divider above it), with a centered vertical stack in collapsed mode
- [x] **Integrated Settings Tab (`SettingsView` / `SettingsViewModel`):** Removed `SettingsWindow.axaml`, `SettingsWindow.axaml.cs`, `SettingsWindowViewModel.cs`, and `AvaloniaFolderPickerService.AttachSecondary`; integrated Settings directly as a tab inside `MainWindow`'s shared Bottom Card with left category rail, all 5 categories (**General**, **Library & Reader**, **Storage & Backup**, **Keyboard Shortcuts**, **About**), instant-apply behavior, and in-view `GlassSurface` confirmation dialog
- [x] **Smooth Sidebar Collapse / Expand Optimization:** Eliminated per-frame `new BlurEffect` reallocations and `InvalidateVisual()` calls during resize/width transitions in `GlassSurface.cs` and `HeaderBlurBackdrop.cs`, cached and updated `RectangleGeometry` clips in place (removing redundant `OnSizeChanged` duplicate updates), reused `ResponsiveAutoFitPanel._rowBuffer`, and clipped Sidebar inner content cleanly during width transitions
- [x] **Wider Accent-Colored Animated `ToggleSwitch`:** Widened `ToggleSwitch` from `50×26` to `56×26` (`30×20` oval thumb, `20px` travel) in `Inputs.axaml`, replaced hardcoded green `Brush.Toggle.TrackOn` with dynamic `{DynamicResource Brush.Accent.Primary}` (removing unused tokens from `Colors.axaml`), and wired Avalonia's `ToggleSwitch.KnobTransitions` (`DoubleTransition` on `Canvas.Left`) + `BrushTransition` on track `Background`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (136/136 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## Brief #9.3 (v0.1.2) Checklist

- [x] **iOS/macOS 26 Oval `ToggleSwitch`:** Added Zero-Theme `ToggleSwitch` template (`PART_SwitchKnobBounds` + `PART_MovingKnobs`, elongated horizontal white oval thumb, smooth slide + track color transitions, Light/Dark `Brush.Toggle.TrackOff`/`TrackOn`/`Thumb` tokens) in `Inputs.axaml` and replaced all 7 boolean pill toggles in `SettingsWindow.axaml`
- [x] **Compact Horizontal SubFolder Category Cards:** Replaced cover-thumbnail folder cards in `LibraryView.axaml` with horizontal cards (left 52×52 rounded-square accent-tinted folder icon badge; right bold folder name, accent series count, and off-thread computed folder size via `SubFolderCategoryViewModel.LoadTotalSizeAsync`)
- [x] **Sidebar Brand Header Card & Divider Removal:** Removed top/bottom horizontal divider lines inside the Sidebar and placed app branding (`34px` `miharu.png` with soft drop shadow, `"Miharu"` + version pill, `"by Cong Tran"`) inside an elevated rounded card layer (with centered unclipped collapsed layout)
- [x] **Toolbar Blur Tint & `GlassSurface` Even Rim Border:** Added Light/Dark `Brush.HeaderBlur.Tint` tokens (`#99FAFBFD` Light / `#A61A1E27` Dark) on `HeaderBlurBackdrop` across Library, Favorites, and Continue Reading; layered `PART_SpecularBorder` and `PART_HairlineBorder` above `PART_ContentPresenter` in `GlassSurface.axaml` with an even vertical specular gradient so all four sides and corners render crisply
- [x] **Unclipped Card, ToolTip & Dropdown Shadows:** Enabled explicit `ClipToBounds="False"` on `ItemsControl`, `FolderCardButtonTheme`, and `ContinueCardButtonTheme`; softened `Shadow.Popover` and added `Shadow.Tooltip` with generous transparent outer breathing room (`16,12,16,18` on `ToolTip`, `18,10,18,24` on `ComboBox` `PART_Popup`) so shadows fade completely with zero rectangular cutoff
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (136/136 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## Brief #9 (v0.1.2) Checklist

- [x] **Single-Layer Top Header Blur & Divider Removal:** Deleted `ProgressiveBlurStrip.cs` and `Brush.Scroll.OpacityMask`; replaced stepped multi-strip blur with a single uniform `HeaderBlurBackdrop` (`Visual.BackdropEffect` `BlurEffect`, strictly gated by `IsGlassTransparencyEnabled`, startup deferral, and visibility) behind the 58px pinned top toolbar in `LibraryView`, `FavoritesView`, and `ContinueReadingView`; removed bottom blur/fade and the toolbar hairline divider so scrollable grids extend cleanly to the bottom inner edge
- [x] **Final Light & Dark Glass / Ambient Tokens & `GlassTunerPanel` Removal:** Locked Light (`Blur 35`, `#FAFBFD` @ `0.15` → `#26FAFBFD`, `Specular 0.70`, `Hairline 0.50`, `Ambient 0.20`) and Dark (`Blur 30`, `#1A1E27` @ `0.40` → `#661A1E27`, `Specular 0.50`, `Hairline 0.40`, `Ambient 0.40`) tokens in `Colors.axaml` and `ThemeService.cs`, and deleted `GlassTunerPanel.axaml`, `GlassTunerPanel.axaml.cs`, `GlassTunerViewModel.cs`, and all temporary tuner code
- [x] **Global Crash Logging & v0.1.2 Exception Audit:** Added thread-safe non-throwing `CrashLogger` writing timestamped stack traces to `%LocalAppData%\Miharu\logs\miharu-YYYYMMDD.log`; wired `AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`, `Program.Main` catch, and `Dispatcher.UIThread.UnhandledException`; fixed `NullReferenceException` guards on cleared Avalonia `TextBox` bindings (`LibraryViewModel`, `EditMetadataViewModel`), `CancellationTokenSource` disposal races (`MainWindowViewModel`, `SeriesDetailsViewModel`, `LibraryOrchestrator`), finite bounds checks (`GlassSurface`), and `AppUpdateService` initialization
- [x] **JSON `AppSettings` Persistence & SQLite Backup/Restore:** Added off-thread atomic `AppSettings` / `AppSettingsService` (`settings.json` alongside `miharu.db`) wired into `ThemeService`, `LibraryViewModel`, `ReaderViewModel`, `ReaderView`, and `MainWindowViewModel`; added `SqliteDatabaseBackupService` (WAL-safe online `SqliteConnection.BackupDatabase` export and validated restore with `PRAGMA quick_check`, required table verification, pool clearing, and migration re-run), plus disk cover cache sizing/clearing and `StorageProvider` save/open file pickers
- [x] **Dedicated Non-Modal `SettingsWindow` (2 Floating Glass Cards):** Replaced embedded `SettingsView` / `SettingsSectionViewModel` with a non-modal `SettingsWindow` (`SettingsWindow.axaml`, `SettingsWindowViewModel`) featuring 2 floating `GlassSurface` cards (Left Category Sidebar + Right Content Card), custom slim Titlebar, instant-apply controls across all 5 categories (**General**, **Library & Reader**, **Storage & Backup**, **Keyboard Shortcuts**, **About**), and an in-window `GlassSurface` confirmation overlay for Restore Backup and Reset Settings
- [x] Added xUnit v3 tests in `SqliteDatabaseBackupServiceTests` covering backup export/restore round-trips and corrupt-file rejection
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (136/136 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## Fix Brief #8.2 (v0.1.2) Checklist

- [x] **Unified Single `GlassSurface` Workspace Card:** Merged the Library Toolbar and Content Card into 1 unified `GlassSurface` card (`Radius.GlassPanel`, `12px` margin matching the Sidebar) across `LibraryView`, `FavoritesView`, and `ContinueReadingView`, with a floating 58px top header row (`← Back to Folders · <Folder>` or `Library` + inline count + scan pill on the left; Search, Sort, Rescan, Add Folder on the right) and `ScrollViewer` content scrolling smoothly underneath
- [x] **True Transparent Progressive Blur & `OpacityMask` Soft Fade:** Added `Brush.Scroll.OpacityMask` (`LinearGradientBrush` fading alpha `0.0 -> 1.0` at top 0–9% and `1.0 -> 0.0` at bottom 93–100%) on the `ScrollViewer` plus transparent `ProgressiveBlurStrip` (`14 -> 6 -> 2` top, `2 -> 6 -> 14` bottom, zero opaque canvas color fill, live `BackdropEffect` strictly gated by `IsGlassTransparencyEnabled` and visibility)
- [x] **Restored Temporary Glass & Ambient Tint Tuning Panel:** Restored removable `GlassTunerPanel` / `GlassTunerViewModel` + `ThemeService` per-theme live overrides (`BlurRadius`, `TintOpacity`, `SpecularBorderOpacity`, `HairlineBorderOpacity`, `IsAmbientTintEnabled`, `AmbientTintOpacity`) with **Reset Defaults**, **Copy Values** (XAML snippet to clipboard), and a subtle titlebar toggle in `MainWindow`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (134/134 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## Fix Brief #8.1 (v0.1.2) Checklist

- [x] **Removed `ScrollEdgeFadeOverlay`:** Deleted `ScrollEdgeFadeOverlay.cs`, removed unused `Brush.ScrollFade.Top` / `Brush.ScrollFade.Bottom` tokens from `Colors.axaml`, and stripped all scroll edge fade overlays from `LibraryView`, `FavoritesView`, `ContinueReadingView`, and `SeriesDetailsView`
- [x] **3-Card Floating Glass Layout:** Refactored `LibraryView`, `FavoritesView`, and `ContinueReadingView` into two stacked floating `GlassSurface` cards (`Radius.GlassPanel` = `16`, `12px` outer/inter-card gap matching the Sidebar) beside the Sidebar `GlassSurface`: Top Toolbar Card (Search, Sort, Rescan, Add Folder, scan status pill) and Main Content Card (`← Back to Folders` + section/folder header + `ScrollViewer` + `ResponsiveAutoFitPanel`)
- [x] **Lightweight Per-Card Styling (Zero Per-Card Blur):** Replaced per-card `GlassSurface` wrappers in `MangaCardView.axaml` and `SubFolderCategories` (`FolderCardButtonTheme`) with lightweight rounded borders (`Brush.Surface.Card`, hairline border, hover shadow elevation) while keeping responsive stretching and exact 2:3 `AspectRatioBox` covers
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (134/134 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## Brief #8 (v0.1.2) Checklist

- [x] **Version & Velopack Update Hardening (`v0.1.2`):** Bumped `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` to `0.1.2` / `0.1.2.0` in `Directory.Build.props`; hardened `AppUpdateService` (`GithubSource` -> `https://github.com/cong9203/Miharu`) and `SettingsSectionViewModel` with `FormatUpdateError` so HTTP `404 (Not Found)`, GitHub rate limits, network errors, and unpacked dev runs show concise user-friendly status messages instead of raw HTTP error text while keeping download + restart-to-apply intact
- [x] **Responsive Auto-Fit Card Grid & 2:3 Aspect Ratio:** Added `ResponsiveAutoFitPanel` (`MinItemWidth="164"`, `MaxItemWidth="216"`, even full-width stretching) and `AspectRatioBox` (`2:3` dynamic height) under `DesignSystem/Controls/`, replacing fixed-width `WrapPanel` layouts across `LibraryView` (`SubFolderCategories` + `SeriesCards`), `FavoritesView`, and `ContinueReadingView` to eliminate trailing right gaps
- [x] **Progressive Blur & Soft Fade Scroll Edges:** Added reusable non-interactive `ScrollEdgeFadeOverlay` (stepped `Visual.BackdropEffect` blur strips strictly gated by `IsGlassTransparencyEnabled` and visibility, layered under Light/Dark `Brush.ScrollFade.Top` / `Brush.ScrollFade.Bottom` gradients) across `LibraryView`, `FavoritesView`, `ContinueReadingView`, and `SeriesDetailsView`
- [x] **Compact Single-Row Library Top Toolbar:** Replaced the stacked Library header + subtitle + action rows with a single ~46px floating toolbar row (`Library` or `← Back to Folders · <Folder>` pill breadcrumb + inline item count + scan status pill on the left; compact Search, Sort `ComboBox`, Rescan icon button, and Add Folder primary icon button on the right)
- [x] **Transparent Popups, ToolTips & Collapsed Sidebar Alignment:** Added Zero-Theme `PopupRoot` and `OverlayPopupHost` `ControlTheme` templates (`Background="Transparent"`, `TransparencyLevelHint="Transparent"`), enabled `Win32PlatformOptions.OverlayPopups = true` and `ShouldUseOverlayLayer="True"` on `ComboBox` `PART_Popup` with outer shadow padding on `ToolTip` and `ComboBox` dropdowns (eliminating square white corners in Light & Dark modes), and centered all collapsed Sidebar icons via `NavItemButtonTheme.collapsed`
- [x] **Metadata Model, SQLite v2 Migration & `ComicInfo.xml`:** Extended `Series` and `ComicInfoMetadata` with `Year`, `Characters`, and `IsMetadataUserEdited`; added idempotent SQLite migration `v002_SeriesMetadataFields` and `ILibraryRepository.UpdateSeriesMetadataAsync` (with `ON CONFLICT` protection for user-edited series); enhanced `ComicInfoXmlParser` and `LocalLibraryScanner` to read `ComicInfo.xml` from both series folders and the first `.cbz`/`.zip` archive while preserving user edits across rescans
- [x] **Metadata Editor Modal & Extended Search:** Added `PencilSimple` icon, `Year` badge and `Characters` chips on `SeriesDetailsView`, an in-view `GlassSurface` **Edit Metadata** modal (`EditMetadataViewModel`) with **Reload from ComicInfo.xml** support and off-thread `LibraryOrchestrator.UpdateSeriesMetadataAsync`, and extended Library search to match `Characters` and `Year`
- [x] Added xUnit v3 tests covering `ComicInfoXmlParser` (`Year`, `Characters`, invalid year), `LocalLibraryScanner` (folder + archive `ComicInfo.xml` and `IsMetadataUserEdited` preservation across rescans), and `SqliteLibraryRepository` (idempotent v2 migration and `UpdateSeriesMetadataAsync`)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (134/134 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `FileVersion=0.1.2.0`, zero stdout/stderr errors)

## v0.1.0 Release Audit Checklist

- [x] **Velopack & Automated GitHub Actions Release:** Added `Velopack 1.2.161` to `Directory.Packages.props` and `Miharu.Desktop.csproj`, wired `VelopackApp.Build().Run()` at the top of `Program.Main`, added `AppUpdateService` (`GithubSource` -> `https://github.com/cong9203/Miharu`) with Settings **About & Updates** (`v0.1.0` badge + "Check for Updates" / "Install & Restart" buttons), and created `.github/workflows/release.yml` (automated `windows-latest` format/build/test, ReadyToRun self-contained `win-x64` publish, `vpk pack`, and `softprops/action-gh-release@v2` GitHub Release on `v*` tags)
- [x] **Codebase Hygiene Sweep:** Verified zero `TODO`/`FIXME`/`HACK` comments, zero temporary tuner or `ExperimentalAcrylic` remnants, and cleaned stale Brief #7 doc comments across ViewModels
- [x] **Version & Assembly Metadata:** Set `<Version>0.1.0</Version>`, `<AssemblyVersion>0.1.0.0</AssemblyVersion>`, `<FileVersion>0.1.0.0</FileVersion>`, `<Product>Miharu</Product>`, `<Authors>Miharu Contributors</Authors>`, and `<Copyright>` in `Directory.Build.props`, plus `<AssemblyTitle>Miharu</AssemblyTitle>` and `<Description>` in `Miharu.Desktop.csproj`
- [x] **Documentation Sync:** Updated `README.md` (v0.1.0 features, `Avalonia 12.2.2` / `SkiaSharp 3.119.4` / native `BackdropEffect` stack, complete layout including `Miharu.ReadingEngine.Tests`, build/test/publish commands), created `docs/CHANGELOG.md` for `v0.1.0`, and finalized `docs/PROGRESS.md`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (131/131 passed)
- [x] `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 --self-contained false` succeeds (0 warnings, 0 errors)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, `FileVersion=0.1.0.0`, zero stdout/stderr errors)

## Fix Brief #7.2 Checklist

- [x] `Miharu.Infrastructure.Scanning`: Updated `LocalLibraryScanner` with `DiscoverSeriesDirectories` / `IsCategorySubFolder` so nested `Root/CategoryFolder/SeriesName/...` directories emit multi-segment `Series.ExternalId` values (`CategoryFolder/SeriesName`) while preserving direct 2-tier and 3-tier volume (`Series/Vol 1/Ch 1.cbz`) layouts
- [x] `Miharu.Core.Library`: Added pure `.NET 11` `LibraryCategoryHelper` (`ExtractCategoryFolder`, `ComputeVisibilityState`, `MatchesCategory`) normalizing root/series paths and computing `HasCategoryFolders`, `IsShowingFolderGrid`, `IsShowingSeriesGrid`, and `IsShowingBackToFolders`
- [x] `Miharu.Desktop`: Wired `LibraryViewModel` and `LibraryView.axaml` to `LibraryCategoryHelper` with guaranteed `OnPropertyChanged` notifications across all 4 visibility booleans and a clear `← Back to Folders · [FolderName]` breadcrumb bar
- [x] Added 12 xUnit v3 unit tests across `LibraryCategoryHelperTests` (path extraction, folder-first initial state, subfolder/All Series selection, Back to Folders reset, search override) and `LocalLibraryScannerTests` (nested category subfolder scanning)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (131/131 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #7.1 Checklist

- [x] **Compact Sidebar Width (~10% Narrower):** Reduced `Sidebar.ExpandedWidth` / `MainWindowViewModel.ExpandedSidebarWidth` from `228` to `204` DIPs for a sleeker floating rail with more Library grid width
- [x] **Live `MiharuIcon` Theme Color Sync:** Registered `TextElement.ForegroundProperty` in `AffectsRender<MiharuIcon>(...)` and hooked `ActualThemeVariantChanged` + `OnPropertyChanged` invalidation in `MiharuIcon.cs` so every vector icon repaints instantaneously on Light/Dark theme switch without needing hover or click
- [x] **Sidebar Header Branding & Toggle:** Moved App Icon (`miharu.png`), `"Miharu"` title, and Sidebar Collapse/Expand toggle inside the floating `GlassSurface` Sidebar header (with clean expanded horizontal and collapsed vertical layouts), leaving the top custom Titlebar clean and draggable with right-aligned theme toggle and window caption buttons
- [x] **SubFolder Category Navigation (`SubFolderCategories`):** Added `SubFolderCategoryViewModel` and folder-first browsing in `LibraryViewModel` / `LibraryView.axaml` (extracting `segments[0]` when series sit under a subfolder, prepending `"All Series"`, hiding the Series grid until a folder is clicked or search is active, and providing a `"Back to Folders"` breadcrumb button)
- [x] **Glass Card Containers:** Wrapped `MangaCardView.axaml` and `SubFolderCategories` folder cards in `GlassSurface` containers matching the Sidebar's frosted glass aesthetic (with live `IsGlassTransparencyEnabled` sync across `LibraryViewModel` and `FavoritesViewModel` and unclipped elevation shadows)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (119/119 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #7 Checklist

- [x] `Miharu.ReadingEngine`: Exposed `PageLease<TPage>.AcquireDuplicate()` as `public` for crash-proof ref-counted render-thread page ownership across LRU eviction, with dedicated xUnit v3 test coverage in `PageCacheCoordinatorTests`
- [x] `Miharu.Desktop.DesignSystem`: Added official `@phosphor-icons/core` SVG icons (`ArrowLeft`, `ArrowsIn`, `Check`, `CheckCircle`, `BookOpenText`, `Columns`, `Rows`, `SkipBack`, `SkipForward`, `ArrowsDownUp`), Light & Dark reader/Series Details tokens in `Colors.axaml`, and `ChapterRowButtonTheme` + `SegmentedToggleTheme` in `CardsAndProgress.axaml`
- [x] `Miharu.Desktop.Services`: Extended `LibraryOrchestrator` with off-thread `LoadSeriesDetailsAsync`, `SaveReadingProgressAsync`, and `SetChapterCompletedAsync` (Mark Read / Unread), and wired `IMangaSource` + `SkiaPageDecoder` through `AppServices`
- [x] **Series Details (`SeriesDetailsViewModel` + `ChapterItemViewModel` + `SeriesDetailsView`):** Implemented cover-extracted Adaptive Dynamic Color (`ThemeService.SetDynamicOverride(series.DominantColorHex)` on enter, cleared on exit), 2:3 cover art, metadata, tag chips, summary, Favorite sync, primary Continue / Start Reading CTA, and naturally sorted chapter list with progress bars and Mark Read / Unread toggle
- [x] **Zero-Copy Immersive SkiaSharp Reader (`DecodedPage` + `ReaderCanvas` + `ReaderViewModel` + `ReaderView`):** Built custom `ICustomDrawOperation` + `ISkiaSharpApiLeaseFeature` rendering wired to `ReadingSession`, `PageCacheCoordinator<DecodedPage>` (±2 prefetching, stale-load cancellation, 256 MB budget), Single Page, Double-Page Spread (RTL/LTR + cover offset), Webtoon vertical strip with GPU-safe 4096px tiling, cursor-anchored zoom/pan, keyboard/mouse input with automatic canvas focus, `ChapterTransitionMode.Interstitial` boundary overlay, and debounced off-thread SQLite progress persistence
- [x] **Floating Glass Reader HUD & Shell Integration:** Auto-hiding Top/Bottom capsule `GlassSurface` bars (live `BackdropEffect` strictly disabled when hidden), Reader Settings popover (Mode, Direction, Cover Offset, Fit Mode, Background Tone, Chapter Switcher), Fullscreen chrome toggle (`F`/`F11`), and re-entrancy-guarded async reader flush/disposal in `MainWindow.OnClosing`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (119/119 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Fix Brief #6.6 Checklist

- [x] Isolated `PART_ShadowHost` (`BoxShadow="{DynamicResource Shadow.GlassPanel}"`, `ClipToBounds="False"`) as a dedicated sibling behind `PART_GlassHost` inside an unclipped root `<Grid ClipToBounds="False">` in `GlassSurface.axaml`, preventing `BackdropEffect` and rounded `ClipToBounds` from hard-clipping the outer drop shadow
- [x] Set `ClipToBounds="False"` across the entire Sidebar ancestor chain (`GlassSurface` theme, `MainWindow.axaml` `PART_RootShell`, body `Grid`, and Sidebar `GlassSurface`) and added `OnSizeChanged` rounded `RectangleGeometry` clip refresh in `GlassSurface.cs`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Fix Brief #6.5 Checklist

- [x] Locked finalized Light & Dark glass and ambient tint tokens in `Colors.axaml` and `ThemeService`:
  - **Light:** `Blur.Glass.Radius` = `35.0`, `Brush.Glass.Fill` = `#80FAFBFD` (`#FAFBFD` @ `0.50`), `Opacity.Glass.SpecularBorder` = `1.0`, `Opacity.Glass.HairlineBorder` = `1.0`, `Opacity.AmbientTint` = `0.15`
  - **Dark:** `Blur.Glass.Radius` = `30.0`, `Brush.Glass.Fill` = `#261A1E27` (`#1A1E27` @ `0.15`), `Opacity.Glass.SpecularBorder` = `0.0`, `Opacity.Glass.HairlineBorder` = `1.0`, `Opacity.AmbientTint` = `0.30`
- [x] Fixed square-corner backdrop/shadow artifact in `GlassSurface.cs` / `GlassSurface.axaml`: kept outer `BoxShadow` border unclipped (`ClipToBounds="False"`) with matching `CornerRadius` and applied explicit rounded `RectangleGeometry` `Clip` on `PART_ClipHost` and `PART_BackdropLayer` so `BackdropEffect` (`BackdropEffectBoundsSource="Layout"`) never bleeds outside rounded corners
- [x] Removed temporary Glass & Ambient Tuning Panel (`GlassTuningOptions.cs`, `GlassTunerViewModel.cs`, `GlassTunerPanel.axaml`, `GlassTunerPanel.axaml.cs`) and all dead references in `MainWindow`, `MainWindowViewModel`, `App.axaml.cs`, `GlassSurface.cs`, and `ThemeService.cs`, preserving the permanent Glass Transparency toggle in `SettingsView`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Fix Brief #6.4 Checklist

- [x] Kept Sidebar in its dedicated `Column 0` next to the content host without overlapping scrollable content
- [x] Upgraded `Elevation.axaml` (`Shadow.GlassPanel` 2-layer physical elevation shadows for Light & Dark) and `Colors.axaml` (diagonal `Brush.Glass.SpecularBorder`, vertical `Brush.Glass.Sheen`, and crisp `Brush.Glass.InnerHighlight`)
- [x] Updated `GlassSurface.axaml` with unclipped outer shadow border (`ClipToBounds="False"`), internal vertical glass sheen, crisp `1px` top inner highlight, and directional specular rim
- [x] Updated `GlassSurface.cs` to reassign `new BlurEffect { Radius = ... }` and call `InvalidateVisual()` on `PART_BackdropLayer` so live `BlurRadius` changes from the temporary tuning panel apply immediately without stale compositor state
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Fix Brief #6.3 Checklist

- [x] Removed `ExperimentalAcrylicBorder` / `ExperimentalAcrylicMaterial` completely; `MainWindow` remains 100% opaque (`Background="{DynamicResource Brush.Canvas.Base}"`) with zero OS desktop bleed-through
- [x] `GlassSurface` (`GlassSurface.cs` / `GlassSurface.axaml`): Switched to native Avalonia 12.2 `Visual.BackdropEffect` (`BlurEffect`, `BackdropEffectBoundsSource="Layout"`, selectable `BackdropEffectCache` `Default`/`Retained`/`Volatile`) on the rounded `ClipToBounds` backdrop layer; sets `BackdropEffect = null` and falls back to `Brush.Glass.FillOpaque` when hidden, collapsed, startup-deferred, or glass transparency is off
- [x] Temporary Tuning Panel (`GlassTunerPanel` / `GlassTunerViewModel` / `GlassTuningOptions`): Updated to control `BlurEffect.Radius`, `BackdropEffectCache` (`Default`/`Retained`/`Volatile`), glass tint color/opacity, specular & hairline border opacities, and **Ambient Tint** (`IsAmbientTintEnabled`, `AmbientTintOpacity`) live with **Reset Defaults** and **Copy Values**
- [x] Updated `AGENTS.md` and `docs/DESIGN_SYSTEM.md` to document native Avalonia 12.2 `Visual.BackdropEffect` (`BlurEffect`)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #6.2 Checklist

- [x] Removed third-party glass package from `Directory.Packages.props`, `Miharu.Desktop.csproj`, `Program.cs`, source code, and documentation (zero third-party glass or theme dependencies)
- [x] Native Avalonia 12.2.2 `GlassSurface` (`GlassSurface.cs` / `GlassSurface.axaml`): Implemented frosted glass using `ExperimentalAcrylicBorder` + `ExperimentalAcrylicMaterial` (`BackgroundSource="Digger"`) with crisp `CornerRadius` clipping, specular/hairline rims, Frame 1 startup deferral, and clean `Brush.Glass.FillOpaque` fallback when hidden/collapsed/disabled
- [x] `ThemeService`: Added live `IsAmbientTintEnabled`, `AmbientTintOpacity`, `DefaultAmbientTintOpacity`, `SetAmbientTintEnabled`, `SetAmbientTintOpacity`, and `ResetAmbientTintDefaults`; normalized `Brush.AmbientTint.Primary` stops so `Opacity.AmbientTint` directly controls peak wash intensity (`0.00..1.00`, defaulting to `0.10` Light / `0.14` Dark) in both Light and Dark modes
- [x] Temporary Removable Tuning Panel (`GlassTunerPanel` / `GlassTunerViewModel` / `GlassTuningOptions`): Exposes all native `ExperimentalAcrylicMaterial` properties (`BackgroundSource`, `TintColor`, `TintOpacity`, `MaterialOpacity`, `PlatformTransparencyCompensationLevel`, `FallbackColor`), surface rim opacities (`SpecularBorderOpacity`, `HairlineBorderOpacity`), and **Ambient Tint** controls (`IsAmbientTintEnabled`, `AmbientTintOpacity`) live with **Reset Defaults** and **Copy Values** (XAML to clipboard)
- [x] Updated `AGENTS.md` and `docs/DESIGN_SYSTEM.md` to document native Avalonia `ExperimentalAcrylicBorder` / `ExperimentalAcrylicMaterial`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #6.1 Checklist

- [x] Crisp Taskbar & Titlebar Icons: Wired `MainWindow.Icon` to `avares://Miharu.Desktop/Assets/miharu.ico` (`<AvaloniaResource>` + `<ApplicationIcon>`) for DPI-exact Windows Taskbar rendering and set `UseLayoutRounding="True"` alongside `RenderOptions.BitmapInterpolationMode="HighQuality"` on the Titlebar `miharu.png` image
- [x] `LruPageCache.cs` Cleanup: Resolved `IDE0028` (collection expression `[]`), `IDE0059` (removed redundant `= null` on `out` variable `removed`), and `IDE0340` (`nameof(LruPageCache<>)`)
- [x] Added Frame 1 startup glass deferral (`GlassSurface.SetStartupGlassDeferral`) and temporary removable glass tuning drawer scaffolding (upgraded to native Avalonia acrylic in Brief #6.2)
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #6 Checklist

- [x] `Miharu.Core` & `Miharu.Infrastructure`: Added pure `.NET 11` `SeriesProgressSummary` record and single-query indexed `ILibraryRepository.GetSeriesProgressSummariesAsync` in `SqliteLibraryRepository` (eliminating N+1 queries for card completion bars and Recently Read sorting) plus xUnit v3 test coverage in `SqliteLibraryRepositoryTests`
- [x] `Miharu.Desktop.DesignSystem`: Added official `@phosphor-icons/core` `Folder` and `Trash` icons, Light & Dark Manga Card tokens (`Brush.Card.Placeholder`, `Brush.Card.FavoriteBackdrop`, `Brush.Status.Favorite`, `Shadow.CardHover`, 2:3 card dimensions), Zero-Theme `ProgressBar` and card/favorite/danger `ControlTheme` templates in `CardsAndProgress.axaml`, and updated `TextBox` template to Avalonia 12 `PlaceholderText`
- [x] `Miharu.Desktop.Services`: Implemented `IFolderPickerService` / `AvaloniaFolderPickerService` (`TopLevel.StorageProvider.OpenFolderPickerAsync`), `LibraryOrchestrator` (off-thread `Task.Run` SQLite + deduplicated background scanning + `CoverSyncService` cover sync + change broadcasts), and `AsyncCoverImageLoader` (bounded LRU off-thread WebP `Bitmap` cache with safe GC-based eviction to prevent `ObjectDisposedException` during scrolling)
- [x] `Miharu.Desktop.ViewModels` & `Views`: Replaced all placeholder views with real data-driven `LibraryView`, `MangaCardView`, `ContinueReadingView`, `FavoritesView`, and Settings **Library Folders** management; wired instant client-side search (title/author/tag), natural/recent sorting, persistent favorite toggling, subtle floating glass scan status pill, and startup async snapshot loading
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (118/118 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #5 Checklist

- [x] `Miharu.Core.Theming`: Implemented pure `.NET 11` `RgbColor`, `AdaptiveAccentPalette`, and `AdaptiveColorCalculator` (HSL clamping, WCAG 2.1 AA >= 4.5:1 contrast enforcement against canvas and text-on-accent, hover/pressed & ambient tint derivation) plus 24 new unit tests in `Miharu.Core.Tests`
- [x] `Miharu.Desktop.DesignSystem`: Created Light & Dark `ThemeDictionaries` tokens (`Colors`, `Typography`, `Spacing`, `Radii`, `Elevation`, `Motion`), runtime `ThemeService` (System/Light/Dark switching, global accent presets + dynamic cover override hook, global glass transparency toggle), zero-dependency `MiharuIcon` backed by `@phosphor-icons/core` 256x256 Regular/Fill SVG paths using Avalonia 12.2.2 `[GeneratedStyledProperty]`, `GlassSurface` with automatic live-blur gating when hidden/collapsed/disabled, and Zero-Theme `ControlTheme` templates (`Window` with `VisualLayerManager`, `ContentControl`, `ItemsControl`, `UserControl`, `GlassSurface`, `Button`, `ToggleButton`, `TextBox`, `Slider`, `ComboBox`, `ScrollViewer`, `ScrollBar`, `ToolTip`)
- [x] App Icon & Assets: Wired `src/Miharu.Desktop/Assets/miharu.ico` via `<ApplicationIcon>` and `src/Miharu.Desktop/Assets/miharu.png` via `<AvaloniaResource>` into `Window.Icon` and Custom Titlebar branding
- [x] Desktop Shell & Composition Root: Implemented zero-dependency `AppServices` Composition Root with async off-thread SQLite WAL initialization, `MainWindow` with `WindowDecorations="BorderOnly"` + `ExtendClientAreaToDecorationsHint="True"` + `ExtendClientAreaTitleBarHeightHint="-1"` + `WindowDecorationProperties.ElementRole="TitleBar"` + `OffScreenMargin` maximize compensation, collapsible floating glass Sidebar (`Library`, `Continue Reading`, `Favorites`, bottom-pinned `Settings`), and interactive Settings appearance controls
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (117/117 passed)
- [x] Release `Miharu.Desktop.exe` smoke test passed (`Responding=True`, `Title='Miharu'`, zero stdout/stderr errors)

## Brief #4 Checklist

- [x] `Miharu.ReadingEngine.Layout`: Implemented `PageDimensions`, `SpreadLayoutOptions`, `SpreadSlot`, `SpreadLayout`, `SpreadLayoutEngine` (Single Page, Double Page RTL/LTR with toggleable `OffsetFirstPage` cover handling and wide/landscape solo spread detection, Webtoon), `WebtoonLayoutCalculator` (vertical stacking, placeholder ratios, `O(log N)` binary-search viewport/buffer range, GPU-safe tall-image tile slicing), and `ViewportCalculator` (`FitWidth`, `FitHeight`, `FitPage`, `Original` + zoom)
- [x] `Miharu.ReadingEngine.Caching`: Implemented `PageCacheKey`, `PageCacheOptions`, `LoadedPage<TPage>`, ref-counted `PageLease<TPage>` / `CacheEntry<TPage>`, thread-safe `LruPageCache<TPage>` (item count + optional byte budget, disposal outside lock), and `PageCacheCoordinator<TPage>` (deduplicated in-flight loading, bounded concurrency, priority-ordered preload window, stale-load cancellation during rapid scrubbing, safe `DisposeAsync`)
- [x] `Miharu.ReadingEngine.Session`: Implemented `ChapterTransitionMode` (`Interstitial` default, `Seamless` optional), `SessionViewState`, `InterstitialState`, `NavigationResult`, `ReadingSessionOptions`, and `ReadingSession` (navigation, chapter boundary transitions, dynamic page/dimension re-layout preserving `PageIndex`, zoom clamping, `ReadingProgress` snapshots & `ProgressChanged` event)
- [x] Verified strict layer boundary: `Miharu.ReadingEngine` references `Miharu.Core` only (zero `Avalonia.*`, zero `SkiaSharp`, zero `Microsoft.Data.Sqlite`)
- [x] Added dedicated xUnit v3 test project `tests/Miharu.ReadingEngine.Tests` to `Miharu.slnx` (`SpreadLayoutEngineTests`, `WebtoonAndViewportTests`, `PageCacheCoordinatorTests`, `ReadingSessionTests`) — 35 new tests
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (93/93 passed)

## Brief #3 Checklist

- [x] `Miharu.Core`: Added pure `.NET 11` cover/color models and abstractions (`CoverMetadataResult`, `CoverSyncResult`, `ICoverCacheService`, `IDominantColorExtractor`) plus `ILibraryRepository.UpdateSeriesCoverAsync` with zero external package references
- [x] `Miharu.Infrastructure.Imaging`: Implemented `ICachePathProvider`, `DefaultCachePathProvider` (Installed & Portable modes aligned with `DefaultDatabasePathProvider`), `CoverPipelineOptions`, `SkiaPageDecoder` (`SKCodec.GetScaledDimensions`, EXIF origin handling, modern `SKSamplingOptions` with zero obsolete APIs), `SkiaDominantColorExtractor` (24-bucket circular HSL clustering, contrast clamping, `#64748B` monochrome fallback), `SkiaCoverPipeline` (`cover.*` priority over chapter 1 page 0, atomic `.tmp` → move WebP caching, cache-hit dominant color extraction when DB hex is missing), and `CoverSyncService` (`SemaphoreSlim` bounded concurrency with resilient warning capture)
- [x] `Miharu.Infrastructure.Persistence`: Implemented targeted `SqliteLibraryRepository.UpdateSeriesCoverAsync` without disturbing `IsFavorite` or `ReadingProgress`
- [x] Added xUnit v3 tests using programmatic in-memory `SKBitmap` fixtures (`SkiaDominantColorExtractorTests`, `SkiaCoverPipelineTests`, `CoverSyncServiceTests`) — zero binary image blobs checked into Git
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (58/58 passed)

## Brief #2 Checklist

- [x] `Miharu.Core`: Added pure `.NET 11` domain models (`LibraryRoot`, `Series`, `Chapter`, `ReadingProgress`, `ContinueReadingItem`, `ComicInfoMetadata`, `PageEntry`, `ScanResult`, `SourceType`, `ChapterStorageType`, `ReadingMode`, `ReadingDirection`), source-agnostic interfaces (`IMangaSource`, `IPageProvider`, `IMetadataParser`, `ILibraryRepository`, `ILibraryScanner`), and overflow-safe `NaturalStringComparer` with zero external package references
- [x] `Miharu.Infrastructure.Persistence`: Implemented `StorageMode`, `IDatabasePathProvider`, `DefaultDatabasePathProvider` (Installed & Portable modes), `SqliteConnectionFactory` (`PRAGMA foreign_keys = ON`, busy timeout), `SqliteDatabaseInitializer` (WAL mode + versioned transactional migrations), and Dapper-based `SqliteLibraryRepository` (parameterized queries, internal row DTOs, idempotent upserts preserving user flags/progress, and `GetContinueReadingAsync`)
- [x] `Miharu.Infrastructure.Archives` & `Metadata`: Implemented `ArchiveSecurityOptions`, `ArchiveSecurityException`, `ArchiveSecurityGuard` (path traversal, drive/ADS, entry count, size, and compression ratio checks), `BoundedReadStream`, XXE-safe `ComicInfoXmlParser` (`System.Xml.Linq`), `LocalArchiveReader`, `LocalPageProvider`, and `LocalMangaSource`
- [x] `Miharu.Infrastructure.Scanning`: Implemented incremental 3-tier (`Root > Series > Volume > Chapter`) and 2-tier (`Root > Series > Chapter`, plus loose-image fallback) `LocalLibraryScanner` with forward-slash-normalized `ExternalId` values, non-fatal warning capture for unsafe/corrupt archives, and full preservation of `ReadingProgress`, `IsFavorite`, `CoverPath`, and `DominantColorHex`
- [x] Added comprehensive xUnit v3 tests in `Miharu.Core.Tests` and `Miharu.Infrastructure.Tests` covering `NaturalStringComparer`, `ComicInfoXmlParser`, archive security guards & readers, SQLite migrations/CRUD/cascade/Continue Reading, and incremental 3-tier/2-tier scanning
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (44/44 passed)

## Brief #1.1 Checklist

- [x] Moved `ARCHITECTURE.md`, `DESIGN_SYSTEM.md`, and `PROGRESS.md` into `docs/` (root retains only `AGENTS.md`, `README.md`, and `LICENSE`)
- [x] Updated relative links in `README.md` and `docs/*.md`
- [x] Rewrote root `AGENTS.md` with all 8 mandatory engineering, Zero-Theme, rendering, security, layer, testing, MCP lookup, and Git workflow rules
- [x] Removed `Avalonia.Themes.Fluent` from `Directory.Packages.props`, `Miharu.Desktop.csproj`, and `App.axaml` (Zero-Theme base verified)
- [x] Removed legacy `xunit.runner.visualstudio` VSTest adapter; verified `xunit.v3` runs natively on `Microsoft.Testing.Platform` via `global.json`
- [x] `dotnet format Miharu.slnx --verify-no-changes` passes (exit code 0)
- [x] `dotnet build Miharu.slnx -c Release` passes (0 warnings, 0 errors)
- [x] `dotnet test --solution Miharu.slnx -c Release` passes (3/3 passed)
- [x] Release `Miharu.Desktop.exe` launches cleanly with Zero-Theme base (`Responding=True`, `Title='Miharu'`)

## Brief #1 Scaffolding Checklist

- [x] Git repository initialized on `main` with `.gitignore` and MIT `LICENSE`
- [x] `Miharu.slnx`, `Directory.Build.props`, `Directory.Packages.props` (Central Package Management, xUnit v3), and `global.json` (Microsoft Testing Platform runner)
- [x] 4 source projects under `src/` (`Miharu.Core`, `Miharu.ReadingEngine`, `Miharu.Infrastructure`, `Miharu.Desktop`)
- [x] 2 xUnit v3 test projects under `tests/` (`Miharu.Core.Tests`, `Miharu.Infrastructure.Tests`)
- [x] Initial documentation created and subsequently organized under `docs/`

## Confirmed Architectural & UI Decisions

- **Runtime & UI:** C# / `.NET 11` (`net11.0`, SDK `11.0.101`) + `Avalonia UI 12` (`12.2.2`), Windows 10/11 (`win-x64`).
- **UI Base:** Zero-Theme base (`Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`, `Material.Icons.Avalonia` strictly forbidden); all control templates and tokens live under `src/Miharu.Desktop/DesignSystem/`.
- **Solution Format:** `Miharu.slnx`.
- **Image Pipeline:** Shared `SkiaSharp` (`3.119.4`, matching `Avalonia.Skia 12.2.2`) for zero-copy rendering via `ISkiaSharpApiLeaseFeature`.
- **Archive & Metadata (v0.1.0):** Built-in `System.IO.Compression` (`CBZ`/`ZIP`) + `System.Xml.Linq` (`ComicInfo.xml`), with strict path traversal and Zip Bomb safeguards.
- **Database:** SQLite (`Microsoft.Data.Sqlite 11.0.1`) + `Dapper 2.1.100`.
- **Testing:** xUnit v3 (`xunit.v3 4.0.4`, `OutputType=Exe`) running natively on `Microsoft.Testing.Platform` (configured via `global.json`) + `Microsoft.NET.Test.Sdk 18.13.0`. No `xunit.runner.visualstudio` fallback.
- **UI/UX Direction:** Internal Floating Glass (Win 10/11 consistent), `WindowDecorations="BorderOnly"` with extended client area, Light/Dark mode, Adaptive Dynamic Color (global accent in Library; cover dominant color in Series Details), collapsible floating glass sidebar, clean manga cards, immersive reader HUD (Top/Bottom capsule Floating Pills + compact Popovers).
- **License:** MIT (`Copyright (c) 2026 Miharu Contributors`).

## Active Tasks

- **v0.1.3 (Brief #10) complete and verified** (150/150 xUnit v3 tests passing, 0 warnings, 0 errors, Release smoke test verified). Ready for manual `v0.1.3` release tag.

## Risks & Watchlist

- **SkiaSharp / Avalonia ABI alignment:** Any future upgrade to `Avalonia` must be paired with checking `Avalonia.Skia`'s transitive `SkiaSharp` dependency.
- **Win 10 vs Win 11 glass consistency:** Internal Floating Glass must rely on Avalonia/Skia rendering rather than Win 11-only Mica APIs; live blur must be disabled when hidden/collapsed/disabled.
- **Zero-Theme control coverage:** Every built-in Avalonia control used in future UI briefs will need custom templates under `src/Miharu.Desktop/DesignSystem/`.
