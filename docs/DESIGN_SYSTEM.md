# Design System — Miharu

Miharu uses an **Internal Floating Glass** aesthetic crafted for consistent, crisp rendering on both **Windows 10 and Windows 11**. All visual properties MUST be expressed via centralized design tokens rather than hardcoded literals.

## 1. Visual Direction

- **Zero-Theme Base:** All control templates and visual tokens live under `src/Miharu.Desktop/DesignSystem/` with zero reliance on `Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`, or `Material.Icons.Avalonia`.
- **Internal Floating Glass:** Translucent floating panels (Sidebar, scan status pill, Top/Bottom Reader Pills, Popovers) layered over a soft, subtly tinted 100% opaque canvas. Glass surfaces use **native Avalonia 12.2** `Visual.BackdropEffect` (`BlurEffect`, `BackdropEffectBoundsSource="Layout"`) wrapped inside `GlassSurface` with zero third-party glass packages and zero OS Acrylic/Mica desktop bleed-through, keeping rounded frosted glass consistent across Windows 10 and Windows 11. Live `BackdropEffect` is automatically set to `null` whenever a surface is hidden, collapsed, startup-deferred during Frame 1 uncloak, or glass transparency is turned off.
- **Borderless Custom Titlebar:** Clean integrated chrome preserving native Windows 11 rounded corners, Aero Snap, and edge resizing via `WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, and `ExtendClientAreaTitleBarHeightHint="-1"` (never `None`), paired with `DWMWA_CLOAK` startup gating (`WM_WINDOWPOSCHANGING` + `WM_SHOWWINDOW`) uncloaked only after `Compositor.RequestCompositionBatchCommitAsync().Rendered` and `DwmFlush()` for zero empty-frame flash on launch.
- **Light & Dark Mode:** First-class parity for both themes (`Light` and `Dark`), plus `Default` following the system preference.
- **Monochrome vs. Accent Assignment Rule:**
  - **Monochrome:** `SegmentPill` sliding thumb (frosted glass in Dark mode; elevated crisp white in Light mode), `ComboBox` selected row highlight + right-aligned checkmark, Secondary / Ghost buttons, and resting input/dropdown fills and borders.
  - **Accent Color (Active 7-Color Palette):** Primary CTA buttons, `TextBox` / `ComboBox` focus rings (`Shadow.FocusRing`, automatically cleared on outside clicks and pointer dropdown close via `FocusDismissHelper`), `ToggleSwitch` ON track, `Slider` active track, active Sidebar nav item, dashed `+ Add Shelf` sidebar CTA, Version Badge (`0.3.0` in Sidebar & About), Ambient Tint, and Adaptive Cover Tint.

## 2. Design Token Categories

All tokens and control templates live in dedicated Avalonia `ResourceDictionary` and style files under `src/Miharu.Desktop/DesignSystem/` (implemented in a subsequent brief):

| Category | Purpose | Examples |
| :--- | :--- | :--- |
| **Colors** | Semantic neutrals, text hierarchy, status, borders | `Color.Canvas.Base`, `Color.Text.Primary`, `Color.Text.Secondary`, `Color.Accent.Primary` |
| **Ambient Tint** | Subtle radial/wash background tint driven by accent or cover color | `Brush.AmbientTint.Primary`, `Opacity.AmbientTint` |
| **Glass Surface** | Internal floating panel fill, backdrop blur radius, specular edge highlight | `Brush.Glass.Fill`, `Blur.Glass.Radius`, `Brush.Glass.SpecularBorder`, `Brush.Glass.InnerShadow` |
| **Typography** | Inter primary font (`Avalonia.Fonts.Inter`), scale for display/title/body/caption, OpenType tabular numbers (`+tnum`) | `Font.Family.Primary` (`fonts:Inter#Inter`), `Font.Size.Title`, `Font.Size.Body`, `FontFeatures="+tnum"` |
| **Spacing** | Consistent rhythm scale (base 4px grid) | `Space.1` (4), `Space.2` (8), `Space.3` (12), `Space.4` (16), `Space.6` (24), `Space.8` (32) |
| **Radii / Capsule** | Global pill (`999px`) unification across interactive controls (`Button`, `ToggleButton`, `TextBox`, `ComboBox`, Sidebar & Settings nav items, `+ Add Shelf` dashed pill, toolbar pills) paired with concentric multi-line containers (`16px` outer shell/modals, `12px` inner cards/popups/cover frames, `10px` dropdown/menu rows) | `Radius.GlassPanel` / `Radius.Lg` (16), `Radius.Card` (12), `Radius.Md` (10), `Radius.Capsule` (999) |
| **Elevation** | Layered soft shadows distinguishing floating glass from canvas | `Shadow.Card`, `Shadow.GlassPanel`, `Shadow.Popover`, `Shadow.Pill` |
| **Motion** | Durations and easing curves for hover, sidebar collapse, HUD auto-hide, popovers | `Duration.Fast` (120ms), `Duration.Normal` (200ms), `Duration.Slow` (320ms), `Ease.Standard` |

## 3. Adaptive Dynamic Color Rules

| Surface | Color Source | Behavior |
| :--- | :--- | :--- |
| **Library View** | Global 7-color adaptive accent (paired Light/Dark variants; Sky default) | Exact curated Light/Dark hex powers `Brush.Accent.Primary` and subtle ambient canvas tint; cards remain neutral so cover art stands out cleanly. |
| **Series Details View** | Cover-extracted dominant color | Dominant color extracted off-thread via `SkiaSharp` tints the ambient backdrop and subtle interactive accents for that series. Contrast is clamped to preserve WCAG AA readability in both Light and Dark modes. |
| **Reader View** | Neutral canvas | Distraction-free backdrop behind manga pages; glass pills adapt lightly to the active theme. |

## 4. Core Layouts

### Library Shell
- **Full-Height Collapsible Floating Glass Sidebar:** Extends flush with the top and bottom of the right pane (`8px` outer margin and `8px` inter-card gaps, rounded `Radius.GlassPanel` corners, specular border), featuring an elevated frosted brand card at the top, pill-rounded (`Radius.Capsule`) local library navigation (`Library`, `Continue Reading`, `Favorites`), user-created custom shelves (`BookOpen` icon, right-click Zero-Theme `ContextMenu` with `12px` outer / `10px` row radii for Rename / Move Up / Move Down / Delete) and a dashed accent pill `+ Add Shelf` button (`AddShelfButtonTheme`, hidden automatically at the 4-shelf limit) separated by a thin horizontal divider from the collapsible **Pixiv** group (`>` / `v` chevron with a vertical guide line ending in a rounded L-curve `╰` aligned beneath the parent Pixiv icon beside pill-rounded `Saved`, `Following Artist`, `Favorite Tag`, and `Rankings` sub-items; collapsed icon-only rail routes directly to the most recently used Pixiv sub-section defaulting to `Saved`), and a bottom footer pairing pill-rounded **Settings** (`GearSix`) and the **Light/Dark Theme Toggle** separated by a subtle vertical divider (no horizontal divider above).
- **2-Card Right Pane & Detail Headers:**
  - **Top Floating Glass Card:** Houses recessed glass-on-glass **pill-shaped (`999px`) toolbar controls** (`Brush.Toolbar.ControlFill` Light `#0D000000` / Dark `#14FFFFFF`, elevating to `#B8FFFFFF` / `#24FFFFFF` on hover/focus/open with zero extra blur layers): flexible pill Search box (plus pill Scope selector on Pixiv) on the left with strict inner right-padding clipping so long text/placeholders never touch the curved edge or clear `×` button, open native-draggable `TitleBar` space in the middle, right-aligned **Filter** circular pill button (left-aligned `BottomEdgeAlignedLeft` dynamic popup with `Author/Artist`, `Tag`, plus `Reading Status` on Library/Favorites only; `Reset` & `Apply`), **View** pill dropdown (centered `Bottom` popup with `Large` / `Small` / `List`, persisted in `AppSettings`), stable-width **Sort** pill dropdown (right-aligned exact-width 2-section `12px` card menu for Sort Field + `Ascending`/`Descending`, with Pixiv defaulting to `Default` native order), a thin `1px` vertical divider, and circular window caption buttons on the far right. The right-aligned `Filter | View | Sort` + divider block is shown strictly on actual series/saved lists (inside `All Series`, subfolders, Custom Shelves, `Favorites`, and `Pixiv → Saved`) and hidden on the Library root folder picker (`IsShowingFolderGrid == true`) and on `PixivFollowing`, `PixivFavoriteTags`, `PixivRankings`, and `PixivSearch`. The entire Top Card smoothly auto-hides (`Margin`, `RenderTransform`, `Opacity`) when entering **Series Details**, **Pixiv Artwork Detail**, or **Pixiv Artist Profile**, each presenting a pinned `56px` top header row pairing `← Back`, draggable `TitleBar` space, and the 3 window caption buttons.
  - **Bottom Floating Glass Card:** Persistent shared content card hosting frosted Glass-on-Glass cards and buttons (`Brush.Surface.Card` / `Brush.Button.SecondaryFill` Light `#B3FFFFFF` resting / `#D9FFFFFF` hover with `#1F000000` border; Dark `#16FFFFFF` resting / `#22FFFFFF` hover with `#24FFFFFF` border; high-opacity frosted popups `#F0FFFFFF` Light / `#EB181C24` Dark), local Library (with circular frosted pill **Rescan**, elongated primary pill **Add Folder** with Bold `FolderPlus` + text, and pill **Back** actions, active metadata filter header, scroll-triggered `20px` header blur, virtualized `Large`/`Small` grids and `List` rows via `ResponsiveAutoFitPanel`, and 120Hz `SmoothScrollBehavior`), Continue Reading, Favorites, and Series Details (Title → compact Chapter Count, Reading Status, and Total Size badges → clickable metadata chips → pill action buttons bottom-aligned flush with the cover thumbnail), alongside strictly decoupled Online Pixiv browse views (Saved, Following Artist, Favorite Tag with Tag Info Card, Rankings, Search), Artwork Detail (adaptive cover tint, clickable Artist & Tags with favorite hearts, Related Artworks), and Artist Profile.
- **Centered Floating Settings Modal:** Opens as a centered floating overlay (~70% window width and height, clamped `660×460`–`1120×820`) over a dimmed non-dismissing scrim, pre-warmed off-screen at `Opacity=0` after startup uncloak with a deterministic UI-synchronized `DoubleTransition` pure Fade In (`160ms` `CubicEaseOut`, started on the next `RequestAnimationFrame` tick for zero Frame-0 flash) / Fade Out (`140ms` `CubicEaseIn`, `155ms` generation-guarded close hide), closing exclusively via the modal header **`X`** button or **`Esc`**. Keeps an `8px` gap between the floating glass left category sidebar and the right Ambient Tint canvas (larger `Font.Size.Subtitle` section headers, grouped setting cards, redesigned About section (`Info` icon) with dedicated **Reset Settings** card and grouped **GitHub Repo / Release Notes / Acknowledgments & Licenses** links card, and a solid opaque `Brush.Surface.Primary` Acknowledgments / Third-Party Licenses dialog).
- **Core Controls & 120Hz `SegmentPill`:** Redesigned `ComboBox` (Accent focus ring, rotating chevron, elevated monochrome dropdown with right-aligned checkmark), `TextBox` & Search Box (Accent focus ring, inline circular `SearchClearButtonTheme`, `.error` red validation ring), `Button` hierarchy (`PrimaryButtonTheme`, Secondary, `GhostButtonTheme`, `DestructiveButtonTheme`, and `.size-sm` `28px` / `.size-md` `36px` / `.size-lg` `42px` / `.icon-square` tiers), and custom `SegmentPill` control with a monochrome 120Hz sliding glass thumb that snaps cleanly on first visibility.
- **Solid Edit Metadata Modal:** Renders on a solid opaque `Brush.Surface.Primary` surface (Light/Dark parity) with Title, Series, Author, Release Year, Tags, and Characters fields paired with selectable saved library chips.
- **Redesigned Library & Pixiv Cards (60+ FPS Zero-Shadow Hover Lift):** Rounded `12px` card surfaces with GPU-friendly `-3px` hover lift (`TransformOperationsTransition`) and accent border highlight (`Brush.Accent.Primary`), zero per-card `BoxShadow`, `2:3` `UniformToFill` covers (`MediumQuality`), top-left semantic pills (`Unread`/`Reading`/`Completed` on Library; red `R-18` + optional `#Rank` on Pixiv), top-right total-page pills (`56p` / `12p`), fade-in center `Read` pill overlay, conditional flush bottom-edge progress bar (hidden at 0), single-line title + subtitle, and equal-width side-by-side footer actions (`Favorite` / `Add to` shelf picker on Library; `Save` / disabled `Download` `"Coming in v0.3.5"` on Pixiv; compact icon-only buttons in `Small` view mode), paired with virtualized horizontal `List` rows (`MangaListRowView` / `PixivArtworkListRowView`).
- **Oval `ToggleSwitch` & Discrete `TickSlider`:** `56×26` capsule `ToggleSwitch` with a `30×20` white oval thumb and dynamic `Brush.Accent.Primary` On-state track; custom `TickSliderTheme` + `TickDotsBar` (`30×22` white oval thumb, `6px` accent active track, and aligned discrete tick dots beneath the track for integer steps `0`–`5`).

### Reader Immersive HUD
- Full-bleed manga canvas with **no windowed titlebar strip or window caption buttons** and auto-hiding controls on idle or tap/click.
- **Top Capsule Floating Pill:** High-legibility frosted glass (`Brush.ReaderHud.Fill` / `Brush.ReaderHud.Border`) with Back navigation, series/chapter title, fullscreen toggle, and reader settings; empty spaces to the left and right of the top pill act as draggable window-move and double-click maximize/restore areas in windowed mode.
- **Bottom Capsule Floating Pill:** High-legibility frosted glass with page scrubber/slider, current/total page counter, and chapter navigation.
- **Compact Popovers:** Reading direction, layout mode (single/double/webtoon), fit/zoom, and display settings rendered in crisp floating glass popovers anchored to the triggering pill button.

## 5. Iconography & App Icon

### Iconography (`MiharuIcon`)
- All UI icons are rendered through a zero-dependency `MiharuIcon` control under `src/Miharu.Desktop/DesignSystem/` (no `Material.Icons.Avalonia` or other third-party icon packages).
- Vector geometry uses official `@phosphor-icons/core` SVG paths with Avalonia 12.2.2 `[GeneratedStyledProperty]` properties:
  - **Inactive / default state:** `Bold`.
  - **Active / selected state:** `Fill`.
- Icon color, size, and state transitions MUST reference design tokens rather than hardcoded literals and maintain parity across Light and Dark themes.

### App Icon & Branding Assets
Miharu uses a dual-format branding asset convention under `src/Miharu.Desktop/Assets/`:

| Asset | Format / Build Action | Purpose |
| :--- | :--- | :--- |
| `src/Miharu.Desktop/Assets/miharu.ico` | Multi-size Windows `.ico` wired via `<ApplicationIcon>` and `<AvaloniaResource>` | Executable icon, `Window.Icon`, and crisp DPI-matched Windows Taskbar icon. |
| `src/Miharu.Desktop/Assets/miharu.png` | High-DPI PNG (`AvaloniaResource`) | Custom Titlebar branding (`RenderOptions.BitmapInterpolationMode="HighQuality"`, `UseLayoutRounding="True"`) and in-app surfaces (e.g., About / Empty states). |

## 6. Theme Rules

- Always verify every new component in **both Light and Dark** themes.
- Ensure specular borders stay subtle (`1px`, low-alpha white highlight on dark surfaces; crisp high-alpha white edge + subtle dark hairline on light surfaces).
- Never use pure `#000000` or pure `#FFFFFF` as unlayered glass fills; always use semantic tokens.
