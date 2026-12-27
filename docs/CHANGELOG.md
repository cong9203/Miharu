# Changelog

All notable changes to Miharu are documented in this file.

## [0.1.3] - 2026-12-27

### Added
- **7-color adaptive accent palette:** Added seven accent presets (Sky default, Sage, Mint, Lavender, Blush, Peach, and Butter) with separate Light and Dark variants and a double-ring indicator on the active swatch.
- **Icon-only theme switcher:** Replaced the theme dropdown in Settings with a three-way segmented pill (Auto, Light, and Dark) using Monitor, Sun, and Moon icons.

### Changed
- **Floating 2-card Settings modal:** Changed Settings from an integrated tab to a centered floating modal (about 70% of the window size) with two separate cards over the ambient tint backdrop — categories on the left, content and a close button on the right. Closes only via the header close button or `Esc`.
- **Auto-hiding top bar on Series Details:** Entering a series hides the top toolbar so the detail view expands upward, and places a draggable titlebar and Minimize, Maximize, and Close buttons beside the Back button.
- **Scroll-triggered header blur:** Changed the Library, Favorites, and Continue Reading top header bar to stay transparent at the top of the page and turn on a 20px backdrop blur only after content scrolls underneath.
- **Minor UI polish:** Switched to the Inter font family with tabular numerals for numeric readouts, and updated icons to larger Bold and Fill weights.

### Fixed
- **Toggle switch thumb position and slide:** Fixed toggle switches in Settings so the thumb slides between Off and On states and stops flush inside the track edges instead of clipping outside.
- **Dropdown menu alignment:** Fixed dropdown menus (Library Sort, Settings, and Reader) so their left edge aligns with the trigger button instead of shifting left.
- **Sidebar and Series Details animation performance:** Reduced stutter during Sidebar collapse/expand and Series Details top bar transitions by removing live backdrop blur from static shell cards, enabling 120Hz hardware composition on Windows, keeping primary views mounted, caching sliding cards during transitions, and deferring card-grid reflow until animations finish.

## [0.1.2] - 2026-12-26

### Added
- **Edit series metadata:** Added an editor in Series Details for title, writer, artist, release year, tags, characters, and summary. User edits are preserved across rescans, with an option to reload from `ComicInfo.xml`.
- **Extended metadata and search:** Added reading of release year and character fields from `ComicInfo.xml` inside either the series folder or its first CBZ/ZIP archive, and extended Library search to match title, author, tag, character, and year.
- **Settings tab:** Added a Settings tab inside the main window covering Appearance, Library & Reader, Storage & Backup, Keyboard Shortcuts, and About, with changes applied immediately.
- **Saved preferences and backup/restore:** Added persistent preferences across restarts, database backup export and restore, cover cache size display and clearing, and quick actions to open the data and logs folders.
- **Crash and error logging:** Added timestamped log files under `%LocalAppData%\Miharu\logs` for unexpected errors.

### Changed
- **Two-card shell layout:** Removed the separate top titlebar strip so the Sidebar extends full height beside a top bar card (Search, Sort, window drag area, and window buttons) and a content card below.
- **Library actions and Sidebar footer:** Moved Rescan and Add Folder into the Library header row, moved the Light/Dark theme toggle next to Settings at the bottom of the Sidebar, and centered the collapsed Sidebar icons.
- **Compact folder cards and auto-fit grids:** Changed subfolder category cards to horizontal icon cards showing series count and folder size, and switched Library, Favorites, and Continue Reading to auto-fit grids that fill the window width.
- **Minor UI polish:** Adjusted Light and Dark glass opacity, border rims, and header blur tint; widened the accent-colored pill toggle switch; and added the Sidebar brand card without horizontal dividers.

### Fixed
- **Sidebar animation stutter:** Fixed frame drops and flicker during Sidebar collapse and expand.
- **Shadow clipping and popup corners:** Fixed clipped borders and square corners on cards, tooltips, and dropdown menus in Light and Dark modes.
- **Update error messages:** Replaced raw HTTP and network error text with plain status messages when checking for updates.
- **Crash fixes:** Fixed edge-case crashes when clearing search or metadata fields, during rapid navigation, and when checking for updates.

## [0.1.0] - 2026-12-26

### Added
- **Local manga library:** Added scanning for local folders of CBZ/ZIP archives and loose-image chapters, including nested category subfolders, volumes, and `ComicInfo.xml` metadata.
- **Cover caching and adaptive color:** Added automatic cover thumbnail generation and dominant cover color tinting on Series Details.
- **Light and Dark interface:** Added a desktop UI with Light and Dark modes, accent color presets, a collapsible Sidebar, and a custom borderless window frame.
- **Browsing views:** Added Library browsing (by folder or all series) with search and sorting, Favorites bookmarking, and Continue Reading with saved page progress.
- **Series Details:** Added a detail view showing cover art, metadata, tags, summary, and naturally sorted chapters with progress bars and Mark Read/Unread toggles.
- **Manga reader:** Added GPU-accelerated reading with Single Page, Double-Page Spread (RTL/LTR and cover offset), and Webtoon vertical scroll modes, plus zoom/pan, keyboard shortcuts, auto-hiding controls, fullscreen mode, and automatic progress saving.
- **Auto-updates:** Added Windows release packaging and in-app update checks.
