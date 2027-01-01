# Changelog

All notable changes to Miharu are documented in this file.

## [0.7.0] - 2027-01-01

### Added
- Added an in-app Release Notes viewer in Settings (About) showing the current and previous releases, plus incoming update notes before downloading.

### Changed
- Streamlined the Settings update flow with a one-click Download & Restart action and an inline update notice with changelog preview.
- Virtualized chapter lists on series detail pages for faster opening and lower memory usage on large series.
- Improved local library scan performance by loading existing chapters in bulk and committing updates in batched transactions.
- Minor UI polish and under-the-hood cleanup.

### Fixed
- Fixed the Pixiv Feed dropdown clipping "Recommended" before the dropdown arrow.
- Fixed a rare cancellation error when rapidly switching Pixiv tabs or closing the app during an active load.
- Fixed a shutdown error that could occur when closing the app immediately while a startup library scan was running.

## [0.6.5] - 2027-01-01

### Added
- Added a Pixiv Recommended feed as the default Browse view.
- Added a Smooth page transition option in the Reader and Settings.
- Added a toggle in General settings to register or remove Windows file associations.

### Changed
- Redesigned the Reader top toolbar with direct zoom, reading mode, and fit mode controls, removing duplicate options from the Reader settings menu.
- Synced Reader direction with Webtoon mode automatically so switching between vertical and horizontal layouts preserves your preferences.
- Improved Webtoon scrolling and Reader rendering performance by caching layout calculations and reducing per-frame memory overhead.
- Reduced disk activity while dragging files onto the window by caching drag detection per session.
- Encrypted stored Pixiv refresh tokens with Windows DPAPI (automatically migrating existing sessions) and scrubbed sensitive credentials from diagnostic logs.
- Hardened security across archive ComicInfo.xml updates, MangaDex image downloads (enforcing a 50 MB per-image cap), external link/folder launches, and gallery-dl execution.
- Added Inter font notices in Settings and bundled license files with Windows builds.
- Minor UI polish and general under-the-hood cleanup.

### Fixed
- Fixed desynchronized library card reflow animations when collapsing or expanding the sidebar.
- Fixed uneven text rendering on 1080p displays.
- Fixed toggle switch slide animations not playing on Settings tabs outside General.
- Fixed Original fit mode not persisting across reading sessions.
- Fixed a save race condition and silently swallowed errors during Reader progress saving, Webtoon decoding, and thumbnail loading.
- Fixed settings changes sometimes being lost when closing the app immediately or overwritten by rapid consecutive edits.
- Fixed ComicInfo.xml write-back failures caused by invalid XML control characters or interrupted writes.
- Fixed potential hangs when running gallery-dl (output pipe deadlocks and version-check timeouts) and thumbnail cleanup race conditions as downloads finish.
- Fixed download progress updates occasionally reverting completed, paused, or failed jobs back to Downloading.
- Fixed malformed local file paths in the Downloader potentially causing UI errors.
- Fixed a background crash hazard when opening titles from MangaDex Updates and a race condition where an in-flight Pixiv token refresh could restore signed-out credentials.
- Fixed timer, control lifecycle, and failed image-download stream leaks.

## [0.6.0] - 2026-12-31

### Added
- Added single-instance startup forwarding and direct opening of local files and folders.
- Added per-user Windows file association registration in General settings.
- Added window-wide drag-and-drop for local comics, PDFs, image folders, and links.
- Added a horizontal page thumbnail strip in the Reader with keyboard toggle (`T`).
- Added multi-select and batch actions for shelves, read status, favorites, and metadata.
- Added automatic background monitoring for library folder changes.
- Added ComicInfo.xml write-back for series folders and standalone CBZ archives.
- Added custom icon choices for user shelves.
- Added status and source filters to the Downloader queue.
- Added queue priority control to move pending downloads to the top.
- Added in-app notifications when downloads finish or fail.
- Added one-click downloading and per-title auto-download for MangaDex updates.

### Changed
- Upgraded metadata editing to chip-based inputs for Series, Author, Tags, and Characters.
- Improved text clarity and sharpness on Windows displays across Light and Dark themes.
- Eliminated the brief false "not installed" flash when checking gallery-dl status.
- Consolidated Pixiv navigation into a single sidebar entry with tabbed browsing.
- Replaced online loading badges with animated placeholders across Pixiv and MangaDex.
- Moved update check status messages inside the Check for Updates button in Settings.
- Renamed chapter transition options to "Chapter Break Screen" and "Seamless".
- Added smooth animations when collapsing the sidebar and navigating inside Library.

## [0.5.0] - 2026-12-30

### Added
- Added offline-first Saved MangaDex titles with unread badges and quick save controls.
- Added a MangaDex Updates tab to check saved titles for new chapters.
- Added reading progress tracking, resume actions, and mark read/unread controls on MangaDex.
- Added language, scanlation group, external-chapter, and deduplication filters for MangaDex chapters.
- Added per-title Reader settings and startup resume support for saved MangaDex titles.
- Added status, demographic, content rating, tag, and sort controls for MangaDex browsing.
- Added direct MangaDex title and chapter URL opening from the search bar.
- Added Random Manga discovery, clickable tags and creators, ratings, and follows on MangaDex.
- Added Related Manga browsing and a volume covers gallery with preview on MangaDex.

### Changed
- Merged MangaDex Latest, Popular, and Search feeds into a single Browse tab.
- Swapped Sidebar footer positions with Downloader on the left and Settings on the right.
- Migrated gallery-dl downloads and update checks from GitHub to Codeberg.
- Updated MangaDex browsing and detail views with offline filtering and fallback handling.
- Added inline update checking and download progress in About settings.
- Added animated loading and refresh feedback across Library, Pixiv, and MangaDex.
- Updated menus, popovers, and dialogs with solid surfaces and smoother open transitions.

## [0.4.0] - 2026-12-30

### Added
- Added `.cbr`, `.cb7`, and `.pdf` reading and library scanning support.
- Added live Reader color filters for grayscale, brightness, saturation, contrast, sepia, and hue.
- Added automatic white-margin cropping in the Reader and global preferences.
- Added independent Reader settings saved per manga and per saved Pixiv artwork.
- Added startup options to launch maximized, resume the last read item, or open chapters fullscreen.
- Added a dedicated Downloader view with persistent queue, pause, resume, and retry controls.
- Added native Pixiv and MangaDex downloading from cards, detail views, and pasted links.
- Added on-demand gallery-dl support for Hitomi.la and other supported sites.
- Added per-source output formats (folder, ZIP, CBZ), subfolder templates, file naming, and ComicInfo.xml generation.
- Added automatic library rescanning when downloads save inside a library folder.
- Added a Downloader tab in Settings to manage download preferences and gallery-dl.
- Added MangaDex browsing for Latest, Popular, and Search, plus detail pages and direct Reader streaming.
- Added sidebar visibility toggles for Pixiv and MangaDex in Settings.

### Changed
- Renamed the Pixiv settings tab to Online Sources with Pixiv and MangaDex preferences.
- Redesigned the Reader menu into a docked side panel with settings and color filter tabs.
- Enabled view switching across all Pixiv tabs and defaulted Pixiv search to tags.
- Replaced the Reader RAM cache selector with a four-step slider up to 1024 MB.
- Moved Reset Settings into General and reordered Reader preferences.
- Replaced the sidebar theme shortcut with equal Settings and Downloader footer buttons.
- Minor UI, hover feedback, and layout polish.

### Fixed
- Fixed rapid consecutive page clicks stalling in the Reader.
- Fixed vertical alignment of status and page badges in List view.
- Fixed slider hover feedback and sidebar parent highlight behavior on Pixiv.

## [0.3.0] - 2026-12-29

### Added
- Added custom shelves to group local library series without moving files on disk.
- Added shelf renaming, reordering, deletion, and filtering from the sidebar.
- Added shelf assignment on Series Details and library cards.
- Added Author, Tag, and Reading Status filtering across Library, Favorites, and Pixiv.
- Added Large, Small, and List view modes with persistent layout preferences.
- Added sort field and direction controls, including default order on Pixiv.
- Added quick reading launch directly from Library and Pixiv cards.

### Changed
- Unified search, filter, view, and sort controls across Library and Pixiv toolbars.
- Redesigned Library and Pixiv cards with status, page counts, progress, and quick actions.
- Added a placeholder Download action on Pixiv cards for an upcoming release.

### Fixed
- Expanded Series Details to use the full window width when maximized.
- Fixed Pixiv Related Artworks failing to load on artwork detail pages.
- Cleared input and dropdown focus highlights when clicking outside.

## [0.2.5] - 2026-12-28

### Added
- Added smooth mouse-wheel scrolling across library and Pixiv grids.

### Changed
- Aligned Series Details action buttons with the bottom of the cover art.
- Unified corner rounding across panels, cards, controls, and navigation items.
- Updated Settings, About, and Add Folder icons and sidebar submenu styling.

### Fixed
- Fixed startup window flash before the initial frame renders.
- Fixed Settings modal open stutter and close flicker.
- Fixed sliding switch animations on Pixiv views.
- Fixed scrolling and Settings animation lag.

## [0.2.0] - 2026-12-28

### Added
- Added a Series metadata field for grouping related titles.
- Added saved metadata suggestions when editing manga details.
- Added clickable tags, authors, characters, and series to filter the library.
- Added chapter count, reading status, and total size on series details.
- Added online Pixiv browsing for Saved, Following Artist, Favorite Tag, and Rankings.
- Added Pixiv search and direct artwork, artist, and tag URL opening.
- Added Pixiv artwork details, artist profiles, related artworks, and tag info.
- Added direct online streaming of Pixiv artworks in the Reader.
- Added Pixiv account authentication, reading quality, and page preloading settings.
- Added GitHub, release notes, and third-party license links in About.

### Changed
- Switched Windows builds to Native AOT for faster startup.
- Tightened spacing around the main layout panels.
- Removed the windowed titlebar in Reader mode; drag beside the top bar.
- Simplified the Settings layout by placing content directly on the modal canvas.
- Unified writer and artist fields into Author and removed Summary.
- Improved readability of the metadata editor.
- Moved series details actions below the metadata section.
- Updated form controls and buttons across Light and Dark modes.
- Added open and close animations for Settings and the Pixiv sidebar group.
- Updated the About section and version display.

### Fixed
- Added spacing between items in dropdown menus.
- Fixed a stray highlight artifact and improved contrast on Reader HUD bars.
- Restored smooth Windows minimize, maximize, and restore animations.
- Fixed an empty window flash on Windows startup.
- Fixed clipped labels on toggle controls.
- Removed the redundant search submit button on Pixiv tabs.

## [0.1.3] - 2026-12-27

### Added
- Added a 7-color adaptive accent palette.

### Changed
- Redesigned Settings as a centered floating modal.
- Updated theme switcher in Settings.
- Auto-hide the top bar when viewing series details.
- Show header blur only after scrolling down in grid views.
- Minor UI and typography polish.

### Fixed
- Fixed toggle switch thumb sliding out of bounds.
- Fixed dropdown menus shifting left of their buttons.
- Reduced animation stutter when collapsing the sidebar or opening series details.

## [0.1.2] - 2026-12-26

### Added
- Added series metadata editing with edits preserved across rescans.
- Added release year and character metadata support and search.
- Added a Settings section for appearance, library, reader, storage, and shortcuts.
- Added persistent preferences, database backup and restore, and cache clearing.
- Added local crash and error logs.

### Changed
- Switched to a two-card main layout with a full-height sidebar.
- Moved Rescan and Add Folder into the Library header.
- Moved the theme toggle to the bottom of the sidebar.
- Changed folder cards to a compact layout with item counts and sizes.
- Switched grid views to auto-fit the window width.
- Minor UI polish.

### Fixed
- Reduced sidebar collapse and expand animation stutter.
- Fixed clipped shadows and square corners on menus and tooltips.
- Replaced raw update error text with plain status messages.
- Fixed edge-case crashes during search, navigation, and update checks.

## [0.1.0] - 2026-12-26

### Added
- Added local manga library scanning for archives, image folders, and metadata.
- Added cached cover thumbnails and adaptive series detail tinting.
- Added Light and Dark modes with accent presets and a collapsible sidebar.
- Added Library browsing, search, sorting, Favorites, and Continue Reading.
- Added Series Details with chapter progress and read/unread toggles.
- Added GPU-accelerated reading with Single, Double-Page, and Webtoon modes.
- Added zoom, pan, keyboard shortcuts, fullscreen mode, and auto-saved progress.
- Added Windows release packaging and in-app update checks.
