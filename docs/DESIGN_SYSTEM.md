# Design System — Miharu

Miharu uses an **Internal Floating Glass** aesthetic crafted for consistent, crisp rendering on both **Windows 10 and Windows 11**. All visual properties MUST be expressed via centralized design tokens rather than hardcoded literals.

## 1. Visual Direction

- **Zero-Theme Base:** All control templates and visual tokens live under `src/Miharu.Desktop/DesignSystem/` with zero reliance on `Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`, or `Material.Icons.Avalonia`.
- **Internal Floating Glass:** Translucent floating panels (Sidebar, scan status pill, Top/Bottom Reader Pills, Popovers) layered over a soft, subtly tinted 100% opaque canvas. Glass surfaces use **native Avalonia 12.2** `Visual.BackdropEffect` (`BlurEffect`, `BackdropEffectBoundsSource="Layout"`) wrapped inside `GlassSurface` with zero third-party glass packages and zero OS Acrylic/Mica desktop bleed-through, keeping rounded frosted glass consistent across Windows 10 and Windows 11. Live `BackdropEffect` is automatically set to `null` whenever a surface is hidden, collapsed, startup-deferred during Frame 1 uncloak, or glass transparency is turned off.
- **Borderless Custom Titlebar:** Clean integrated chrome preserving native Windows 11 rounded corners, Aero Snap, and edge resizing via `WindowDecorations="BorderOnly"`, `ExtendClientAreaToDecorationsHint="True"`, and `ExtendClientAreaTitleBarHeightHint="-1"` (never `None`).
- **Light & Dark Mode:** First-class parity for both themes (`Light` and `Dark`), plus `Default` following the system preference.

## 2. Design Token Categories

All tokens and control templates live in dedicated Avalonia `ResourceDictionary` and style files under `src/Miharu.Desktop/DesignSystem/` (implemented in a subsequent brief):

| Category | Purpose | Examples |
| :--- | :--- | :--- |
| **Colors** | Semantic neutrals, text hierarchy, status, borders | `Color.Canvas.Base`, `Color.Text.Primary`, `Color.Text.Secondary`, `Color.Accent.Primary` |
| **Ambient Tint** | Subtle radial/wash background tint driven by accent or cover color | `Brush.AmbientTint.Primary`, `Opacity.AmbientTint` |
| **Glass Surface** | Internal floating panel fill, backdrop blur radius, specular edge highlight | `Brush.Glass.Fill`, `Blur.Glass.Radius`, `Brush.Glass.SpecularBorder`, `Brush.Glass.InnerShadow` |
| **Typography** | Scale for display, title, card title, body, caption, and numeric indicators | `Font.Size.Title`, `Font.Size.CardTitle`, `Font.Size.Body`, `Font.Size.Caption`, `Font.Weight.*` |
| **Spacing** | Consistent rhythm scale (base 4px grid) | `Space.1` (4), `Space.2` (8), `Space.3` (12), `Space.4` (16), `Space.6` (24), `Space.8` (32) |
| **Radii / Capsule** | Corner rounding hierarchy from subtle cards to pill HUD controls | `Radius.Sm` (6), `Radius.Md` (10), `Radius.Lg` (16), `Radius.Card` (12), `Radius.Capsule` (999) |
| **Elevation** | Layered soft shadows distinguishing floating glass from canvas | `Shadow.Card`, `Shadow.GlassPanel`, `Shadow.Popover`, `Shadow.Pill` |
| **Motion** | Durations and easing curves for hover, sidebar collapse, HUD auto-hide, popovers | `Duration.Fast` (120ms), `Duration.Normal` (200ms), `Duration.Slow` (320ms), `Ease.Standard` |

## 3. Adaptive Dynamic Color Rules

| Surface | Color Source | Behavior |
| :--- | :--- | :--- |
| **Library View** | Global user accent | Subtle ambient canvas tint derived from the global accent color; cards remain neutral so cover art stands out cleanly. |
| **Series Details View** | Cover-extracted dominant color | Dominant color extracted off-thread via `SkiaSharp` tints the ambient backdrop and subtle interactive accents for that series. Contrast is clamped to preserve WCAG AA readability in both Light and Dark modes. |
| **Reader View** | Neutral canvas | Distraction-free backdrop behind manga pages; glass pills adapt lightly to the active theme. |

## 4. Core Layouts

### Library Shell
- **Full-Height Collapsible Floating Glass Sidebar:** Extends flush with the top and bottom of the right pane (`12px` outer margin, rounded `Radius.GlassPanel` corners, specular border), featuring an elevated brand card at the top, icons + labels when expanded (or compact centered icon rail when collapsed), and a bottom footer pairing **Settings** and the **Light/Dark Theme Toggle** separated by a subtle vertical divider (no horizontal divider above).
- **2-Card Right Pane:**
  - **Top Floating Glass Card:** Houses Library Search and Sort controls on the left (when viewing Library), an open native-draggable `TitleBar` drag & double-click-maximize surface in the middle, and rounded window caption buttons (Minimize / Maximize / Close) on the far right — eliminating any separate top window titlebar strip in normal shell mode (windowed Reader mode shows a slim draggable titlebar only when `!IsFullscreen`).
  - **Bottom Floating Glass Card:** Persistent shared content card hosting Library (with **Rescan** and **Add Folder** on the right of the floating header row), Continue Reading, Favorites, Series Details, and the integrated **Settings** tab (left category rail + right scrollable content + in-view confirmation overlay).
- **Clean Manga Card:** High-contrast cover image with rounded clipping, **title below cover**, and a **thin reading progress bar** directly underneath. Avoid cluttering covers with stacked badges or dense metadata overlays.
- **Oval `ToggleSwitch`:** `56×26` capsule track with a `30×20` white oval thumb, dynamic `Brush.Accent.Primary` On-state track color, smooth `KnobTransitions` (`Canvas.Left`) slide, and `BrushTransition` track cross-fade.

### Reader Immersive HUD
- Full-bleed manga canvas with auto-hiding controls on idle or tap/click.
- **Top Capsule Floating Pill:** Back/close navigation, series/chapter title, and quick action icons.
- **Bottom Capsule Floating Pill:** Page scrubber/slider, current/total page counter, and compact mode toggles.
- **Compact Popovers:** Reading direction, layout mode (single/double/webtoon), fit/zoom, and display settings rendered in crisp floating glass popovers anchored to the triggering pill button.

## 5. Iconography & App Icon

### Iconography (`MiharuIcon`)
- All UI icons are rendered through a zero-dependency `MiharuIcon` control under `src/Miharu.Desktop/DesignSystem/` (no `Material.Icons.Avalonia` or other third-party icon packages).
- Vector geometry uses official `@phosphor-icons/core` SVG paths with Avalonia 12.2.2 `[GeneratedStyledProperty]` properties:
  - **Inactive / default state:** `Regular` (or `Bold` where higher optical weight is needed).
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
