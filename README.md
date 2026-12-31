<div align="center">

<img src="src/Miharu.Desktop/Assets/miharu.png" alt="Miharu icon" width="112" height="112" />

# Miharu

A local manga and comic reader with built-in Pixiv, MangaDex, and download support for Windows.

[![Latest Release](https://img.shields.io/github/v/release/cong9203/Miharu?style=plastic&logo=github)](https://github.com/cong9203/Miharu/releases/latest)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D4?style=plastic&logo=windows11&logoColor=white)](#download--install)
[![Total Downloads](https://img.shields.io/github/downloads/cong9203/Miharu/total?style=plastic)](https://github.com/cong9203/Miharu/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=plastic)](LICENSE)

[Features](#features) · [Screenshots](#screenshots) · [Download](#download--install) · [Notes](#notes) · [Build from Source](#build-from-source) · [License](#license--credits)

</div>

<a id="notes"></a>

> [!NOTE]
> Miharu is a personal project built around my own reading habits and needs. I'm sharing it publicly in case it's useful to anyone else. Updates are added based on my own workflow and free time.

> [!WARNING]
> Because Miharu is a free personal app without a paid digital code-signing certificate, Windows Defender SmartScreen will likely show a *"Windows protected your PC"* popup the first time you run it.
>
> To open the app, click **`More info`** and then click **`Run anyway`**.

## Screenshots

<div align="center">
  <img src="docs/screenshots/library.png" alt="Miharu Library view" width="100%" />
  <br />
  <sub><strong>Library</strong></sub>
</div>

<br />

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/series-details.png" alt="Miharu Series Details view" width="100%" />
      <br />
      <sub><strong>Series Details</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/reader.png" alt="Miharu Reader Mode" width="100%" />
      <br />
      <sub><strong>Reader Mode</strong></sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/pixiv.png" alt="Miharu Pixiv view" width="100%" />
      <br />
      <sub><strong>Pixiv</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/settings.png" alt="Miharu Settings modal" width="100%" />
      <br />
      <sub><strong>Settings</strong></sub>
    </td>
  </tr>
</table>

## Features

### Local Library
- Scan local folders containing **CBZ**, **ZIP**, **CBR**, **CB7**, **PDF**, or loose image folders (**JPG**, **JPEG**, **PNG**, **WebP**), with automatic background folder monitoring.
- Drag and drop local comics, PDFs, or image folders onto the window to read immediately, or register Miharu under **Open with** in Windows from **Settings → General**.
- Browse by subfolder or view all series together with item counts and folder sizes.
- Pick up where you left off from **Continue Reading**, and mark titles as **Favorites**.
- Group series into up to **4 custom shelves** with custom icons — create, rename, reorder, delete, and assign titles without moving files on disk.
- Search by title, series, author, tag, character, or release year, and click metadata chips on Series Details to filter the library.
- Filter by **Author**, **Tag**, and **Reading Status**, sort by title, recently added, or recently read (ascending or descending), and switch between **Large**, **Small**, and **List** views.
- Select multiple items with **Select**, **Ctrl + Click**, or **Shift + Click** to batch-update shelves, read status, favorites, or metadata.
- Edit series metadata (title, series, author, release year, tags, characters) using chips with saved suggestions, and optionally write changes back to `ComicInfo.xml` for series folders and standalone CBZ files.

### Reader
- Read **CBZ**, **ZIP**, **CBR**, **CB7**, and **PDF** files as well as folders of **JPG**, **JPEG**, **PNG**, and **WebP** images.
- Choose **Single Page**, **Double-Page Spread** (right-to-left or left-to-right, with an optional solo cover page), or vertical **Webtoon** scrolling.
- Use the floating top toolbar for quick zoom (`-` / `100%` / `+`), **Reading Mode**, **Fit Mode** (**Fit Width**, **Fit Height**, **Fit Page**, or **Original**), **Reader Settings**, and fullscreen controls.
- Adjust reading direction (synced automatically with **Webtoon**), **Page Transition** (**Default** or **Smooth**), background (**Theme**, **Dark**, or **Pure Black**), automatic white-margin cropping, and live color filters (grayscale, brightness, saturation, contrast, sepia, and hue).
- Switch chapters directly (**Seamless**) or with a prompt (**Chapter Break Screen**), toggle fullscreen, browse pages from the thumbnail strip (**`T`**), and hide or show the floating controls automatically.
- Zoom with **Ctrl + mouse wheel**, double-click, or **`+` / `-` / `0`**.
- Navigate with **`←` / `→`**, **`A` / `D`**, **`↑` / `↓`**, **`W` / `S`**, **`Space`**, **`PgUp` / `PgDn`**, and **`Home` / `End`**; press **`F`** or **`F11`** for fullscreen, **`H`** to toggle controls, and **`Esc`** to go back.
- Reading progress is saved automatically.

### Pixiv
- Browse **Recommended** (default), **Daily**, **Weekly**, and **Monthly** feeds from the top toolbar (**All-age** and **R-18** views; Monthly is All-age only), with unified search results inside **Browse**.
- Check the **Following Artist** feed and follow your **Favorite Tags** with tag info cards.
- Keep **Saved** artworks and artists locally inside Miharu, with filtering and sorting on **Saved**.
- Search by **Tags**, **Title**, or **Artist**, or paste a Pixiv artwork, artist, or tag link directly into the search bar.
- Open **Artwork Detail** pages with **Related Artworks** and **Artist Profiles**, and read artworks directly in the Reader with selectable image quality (**Fast**, **Good**, **Original**) and configurable next-page preloading (`0`–`5`).
- Connect your account in **Settings → Online Sources** using a Pixiv refresh token (stored encrypted with Windows DPAPI).

### MangaDex & Downloader
- Browse MangaDex **Browse** (default), **Saved**, and **Updates** tabs, save titles for offline access with unread chapter badges, and check saved titles for new releases.
- Download new unread updates in one click, or enable per-title **Auto-Download** to queue new chapters automatically during update checks.
- Filter by status, demographic, content rating, and included or excluded tags, sort browse or saved lists, open **Random** manga, and paste MangaDex title or chapter links directly into the search bar.
- View manga details with ratings, follows, clickable tags and creators, **Related Manga**, a volume covers gallery with full-size preview, chapter deduplication and filters, reading progress, mark read/unread controls, and per-title Reader settings.
- Configure MangaDex chapter languages, content ratings, reading quality (**Data Saver** or **Original**), auto-downloading, and sidebar visibility in **Settings → Online Sources**.
- Download from **Pixiv**, **MangaDex**, **Hitomi.la**, and other `gallery-dl`-supported sites (or drop links onto the window) with status and source filters, move-to-top queue priority, completion notifications, persistent pause/resume, per-source **Folder / ZIP / CBZ** packaging, subfolder templates, optional `ComicInfo.xml`, and automatic library rescanning.

### Customization & Data
- Switch between **System**, **Light**, and **Dark** themes, with **7 accent colors**.
- Optional cover-based tinting on Series Details, optional glass transparency, and optional ambient canvas tint.
- Check for updates from **Settings → About**, and view release notes inside the app.
- Back up or restore your library database, clear cached cover images, and open data or error log folders from **Settings**.

## Download & Install

1. Open the [latest GitHub Release](https://github.com/cong9203/Miharu/releases/latest).
2. Download the Windows **Setup** `.exe` installer (Windows 10 or Windows 11, 64-bit).
3. Run the installer. If Windows SmartScreen warns you, click **`More info`** → **`Run anyway`**.
4. Open Miharu and click **`Add Folder`** to pick a folder with your manga or comics.
5. *(Optional)* To configure Pixiv or MangaDex, open **Settings → Online Sources**.

Release notes for each version are in [docs/CHANGELOG.md](docs/CHANGELOG.md).

<a id="build-from-source"></a>

<details>
<summary><strong>Build from source</strong></summary>

<br />

Requirements:
- Windows 10 or Windows 11 (`x64`)
- [.NET 11 SDK](https://dotnet.microsoft.com/) (`net11.0`, see `Directory.Build.props`)

```powershell
# Check formatting
dotnet format Miharu.slnx --verify-no-changes

# Build the solution (Release)
dotnet build Miharu.slnx -c Release

# Run tests
dotnet test --solution Miharu.slnx -c Release

# Run the desktop app
dotnet run --project src/Miharu.Desktop -c Release

# Publish a win-x64 release build (Native AOT)
dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64
```

</details>

## License & Credits

Miharu is licensed under the [MIT License](LICENSE).

Icons are from [Phosphor Icons](https://phosphoricons.com/) (MIT License). Full third-party notices for open-source libraries, icons, and fonts shipped with Miharu are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and inside the app under **Settings → About → Acknowledgments / Third-Party Licenses**.
