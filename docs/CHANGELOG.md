# Changelog

All notable changes to Miharu are documented in this file.

## [0.1.3] - 2026-12-27

### Added
- **7-Color Adaptive Accent Palette:** Choose from seven curated accent colors (**Sky** default, **Sage**, **Mint**, **Lavender**, **Blush**, **Peach**, and **Butter**) that automatically adapt between Light and Dark modes, displayed with a double-ring selection indicator.
- **Icon-Only Theme Switcher:** Switch between Auto, Light, and Dark modes in Settings using a compact three-way segmented pill with Monitor, Sun, and Moon icons.
- **Inter Typography & Tabular Numerals:** Switched the interface to the Inter font family with aligned tabular digits across counts, file sizes, release years, version badges, and reader page counters.

### Changed
- **Centered Floating Settings Modal:** Settings now opens as a centered frosted-glass overlay over the main window (closing cleanly via the header close button or `Esc`) while keeping your current library or series view intact underneath.
- **Auto-Hiding Top Bar on Series Details:** Entering a series smoothly hides the top toolbar so the detail view expands upward, with a draggable titlebar and window Minimize, Maximize, and Close buttons beside the Back button.
- **Smooth Progressive Header Blur:** Upgraded the Library, Favorites, and Continue Reading headers to a continuous progressive blur that blends seamlessly into scrolled covers with no hard edges.
- **Bolder, Larger Icons:** Upgraded all interface icons to Phosphor Bold and Fill weights at slightly larger sizes for stronger visual clarity.

### Fixed
- **Toggle Switch Animation:** Fixed toggle switches in Settings so the white oval thumb slides smoothly between Off and On states when clicked or dragged.
- **Smoother Sidebar Collapse & Expand:** Eliminated remaining frame-drop stutter during Sidebar collapse and expand animations by deferring card-grid reflow until the transition settles.

## [0.1.2] - 2026-12-26

### Added
- **Edit Series Metadata:** Edit a series' title, writer, artist, release year, tags, characters, and summary directly from Series Details, with your changes preserved across library rescans and an option to reload from `ComicInfo.xml`.
- **Extended Metadata & Search:** Read release year and character data from `ComicInfo.xml` inside either the series folder or its first CBZ/ZIP archive, and search your library by title, author, tag, character, or year.
- **Integrated Settings Tab:** Configure Appearance, Library & Reader, Storage & Backup, Keyboard Shortcuts, and About from a new Settings tab built directly into the main window, with changes applied immediately.
- **Persistent Preferences & Backup/Restore:** Preferences are now saved across restarts, and you can export or restore library database backups, clear the cover cache, check the cache size, and open your data or logs folders from Settings.
- **Crash & Error Logs:** Unexpected errors are now recorded to timestamped log files under `%LocalAppData%\Miharu\logs` to make troubleshooting easier.

### Changed
- **Refreshed Floating Glass Layout:** Removed the separate top titlebar strip so the Sidebar runs full height beside a clean two-card workspace: Search, Sort, window dragging, and window buttons in the top card, and your active view below.
- **Quick Library Actions & Sidebar Footer:** Moved Rescan and Add Folder to the Library header row, moved the Light/Dark theme toggle next to Settings at the bottom of the Sidebar, and kept the collapsed Sidebar cleanly centered.
- **Compact Folder Cards & Responsive Grids:** Redesigned subfolder category cards into compact horizontal icon cards showing series count and folder size, and switched Library, Favorites, and Continue Reading to auto-fit grids that fill the window width evenly.
- **Updated Glass & Toggle Styling:** Refined Light and Dark frosted glass opacity, rims, and top header blur, and introduced a wider pill toggle switch that uses your chosen accent color with a smooth slide animation.

### Fixed
- **Smoother Sidebar Animation:** Eliminated stutter and flicker when collapsing or expanding the Sidebar.
- **Card, Tooltip & Dropdown Shadows:** Fixed clipped borders and harsh square corners on cards, tooltips, and dropdown menus in both Light and Dark modes.
- **Friendlier Update Messages:** Replaced raw network and HTTP error text with clear status messages when checking for updates.
- **Stability Improvements:** Fixed edge-case crashes when clearing search or metadata fields, during rapid navigation, and when checking for updates.

## [0.1.0] - 2026-12-26

### Added
- **Local Manga Library:** Scan local folders of CBZ/ZIP archives or loose-image chapters, including nested category subfolders, volumes, and `ComicInfo.xml` metadata.
- **Fast Cover Caching & Adaptive Color:** Automatically generate cached cover thumbnails and tint Series Details using each series' dominant cover color while keeping text easy to read.
- **Light & Dark Glass Interface:** Clean frosted-glass desktop UI with full Light and Dark mode support, accent color presets, a collapsible Sidebar, and a custom borderless window frame.
- **Browsing Shelves:** Browse by category folder or all series with instant search and sorting, bookmark Favorites, and jump back in from Continue Reading with saved page progress.
- **Series Details:** View cover art, metadata, tags, summary, and naturally sorted chapters with progress bars and quick Mark Read/Unread toggles.
- **Immersive Manga Reader:** Smooth GPU-accelerated reading with Single Page, Double-Page Spread (RTL/LTR and cover offset), and Webtoon vertical scrolling modes, plus cursor-anchored zoom/pan, keyboard shortcuts, auto-hiding controls, fullscreen mode, and automatic progress saving.
