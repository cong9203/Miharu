# AGENTS.md — AI Coding Agent Guidelines

Every AI coding agent working on **Miharu** MUST follow these rules strictly.

Before starting any task or proposing changes, always read:
1. `docs/PROGRESS.md` — current milestone, active tasks, confirmed decisions, and risks.
2. `docs/ARCHITECTURE.md` — 4-layer module boundaries and dependency rules.
3. `docs/DESIGN_SYSTEM.md` — visual tokens, glass surfaces, adaptive color, and layout rules.

---

## 1. Zero-Theme Base (Strictly Enforced)

- **FORBIDDEN packages:**
  - `Avalonia.Themes.Fluent`
  - `Avalonia.Themes.Fluent2`
  - `Avalonia.Themes.Simple`
  - `FluentAvalonia` (and any third-party Avalonia theme kit)
  - `Material.Icons.Avalonia` (replaced by the zero-dependency `MiharuIcon` control below)
- All control templates and visual tokens MUST live under `src/Miharu.Desktop/DesignSystem/`.
- **Native Glass Rendering:** Internal Floating Glass (`GlassSurface` under `src/Miharu.Desktop/DesignSystem/`) uses **native Avalonia 12.2** `Visual.BackdropEffect` (`BlurEffect`, `BackdropEffectBoundsSource="Layout"`) so floating panels blur only the in-app Avalonia canvas with a 100% opaque `MainWindow` (zero OS Acrylic/Mica desktop bleed-through and zero third-party glass or theme packages).
- **Iconography:** Use the zero-dependency `MiharuIcon` control under `src/Miharu.Desktop/DesignSystem/` backed by official `@phosphor-icons/core` SVG paths (`Regular` & `Fill`, or `Bold` & `Fill`) with Avalonia 12.2.2 `[GeneratedStyledProperty]` instead of third-party icon packages.
- **Branding Assets:** Keep custom application branding assets under `src/Miharu.Desktop/Assets/`:
  - `miharu.ico` (multi-size Windows `.ico`) wired to `<ApplicationIcon>` and `<AvaloniaResource>` for the executable, `Window.Icon`, and Windows Taskbar.
  - `miharu.png` (high-DPI PNG `AvaloniaResource`) for Custom Titlebar branding (`RenderOptions.BitmapInterpolationMode="HighQuality"`, `UseLayoutRounding="True"`) and in-app surfaces (e.g., About / Empty states).
- Use Avalonia 12.2.2 `[GeneratedStyledProperty]` for custom control styled properties where appropriate.
- Keep compiled bindings (`AvaloniaUseCompiledBindingsByDefault=true`) enabled; always specify `x:DataType`.

## 2. Visual Discipline (Internal Floating Glass + Adaptive Dynamic Color)

- Strictly use design tokens — never hardcode colors, opacity values, blur radii, corner radii, font sizes, or spacing in XAML or code-behind.
- Maintain full Light and Dark mode parity on every new surface, control, and state.
- Follow Adaptive Dynamic Color rules:
  - **Library:** global accent + ambient canvas tint.
  - **Series Details:** cover-extracted dominant color (contrast-clamped for readability).
- Keep glass live blur disabled whenever a surface is hidden, collapsed, or glass transparency is turned off.
- Never use `WindowDecorations="None"` or `SystemDecorations="None"` on `MainWindow`. Preserve native Windows 11 rounded corners, Aero Snap, and edge resizing via:
  - `WindowDecorations="BorderOnly"`
  - `ExtendClientAreaToDecorationsHint="True"`
  - `ExtendClientAreaTitleBarHeightHint="-1"`

## 3. Image, Archive & Reading Engine Rules

- Use shared `SkiaSharp` (aligned with `Avalonia.Skia` 12.2.2) for zero-copy rendering via `ISkiaSharpApiLeaseFeature`. Do not round-trip decoded bitmaps through unnecessary byte copies.
- Never decode images, parse archives, parse XML, or execute SQLite/disk I/O on the UI thread.
- Enforce deterministic disposal (`Dispose()`) of `SKBitmap`, `SKImage`, and `Stream` resources, plus bounded LRU cache limits to prevent memory leaks during continuous Webtoon scrolling.
- **Security:** Strictly block path traversal (`../`, rooted paths, drive prefixes) when reading `CBZ`/`ZIP` entries and enforce decompression size limits against Zip Bombs.

## 4. Layer Boundaries

Enforce the 4-layer dependency graph without exception:

- `src/Miharu.Core`: Pure `.NET 11` domain models and interfaces. **Zero** references to `Avalonia.*`, `SkiaSharp`, `Microsoft.Data.Sqlite`, or Windows-specific packages.
- `src/Miharu.ReadingEngine`: Pure `.NET 11` UI-agnostic reading state, pagination, layout, and preloading logic. **References `Miharu.Core` only.** Zero `Avalonia.*` or Windows-specific references.
- `src/Miharu.Infrastructure`: References `Miharu.Core` only. Implements local scanning, `CBZ`/`ZIP` reading, `ComicInfo.xml` parsing, `SkiaSharp` decoding/processing, and direct `Microsoft.Data.Sqlite` persistence (no reflection-based ORMs).
- `src/Miharu.Desktop`: Composition Root and Avalonia UI 12 layer (MVVM ViewModels, custom controls, `DesignSystem/`, views). References `Core`, `ReadingEngine`, and `Infrastructure`.

## 5. Testing & Build Hygiene

- **Testing framework:** **xUnit v3** (`xunit.v3`) running natively on **Microsoft.Testing.Platform** (`global.json` `"test": { "runner": "Microsoft.Testing.Platform" }`).
- **FORBIDDEN:** legacy `xunit` v2 packages or `xunit.runner.visualstudio` VSTest fallbacks.
- **Zero-warning standard:** Every change must pass with **0 errors and 0 warnings**:
  1. `dotnet format Miharu.slnx --verify-no-changes`
  2. `dotnet build Miharu.slnx -c Release`
  3. `dotnet test --solution Miharu.slnx -c Release`
  4. `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64` (Native AOT: **0 `IL2xxx`/`IL3xxx` warnings and 0 errors**; keep all projects `<IsAotCompatible>true</IsAotCompatible>` and avoid reflection-based JSON/ORM APIs)
- Manage all NuGet package versions centrally in `Directory.Packages.props`. Never add inline `Version="..."` attributes inside `.csproj` files.
- Do not add third-party NuGet packages unless explicitly approved in the active implementation brief.

## 6. Repository Documentation Sync

- Keep only `AGENTS.md` (along with standard GitHub root files `README.md` and `LICENSE`) at the repository root; all project documentation lives under `docs/`.
- Always update `docs/PROGRESS.md` immediately after completing a feature, bug fix, or milestone (only **after** build and tests pass).
- Update `docs/ARCHITECTURE.md`, `docs/DESIGN_SYSTEM.md`, `docs/TECHNICAL_DECISIONS.md`, and `docs/CHANGELOG.md` whenever changes touch those areas.
- **Changelog Style (`docs/CHANGELOG.md`):**
  - `docs/CHANGELOG.md` is **strictly user-facing** (used directly as GitHub Release notes).
  - **No bold title prefixes (`**Title:** ...`) or `Label: description` format:** Write every bullet as a plain, direct sentence/clause with no leading label.
  - **One short clause per bullet (target <= 12–15 words):** State *what* changed for the user, never *how* it looks or *how* it is implemented.
  - **No UI-anatomy narration (strictly banned across all features):**
    - Never describe control shapes, indicators, or icon names (e.g., no "three-way segmented pill", "Monitor/Sun/Moon icons", "double-ring indicator", "rounded card").
    - Never enumerate individual preset names, color lists, font names, or typographic features (e.g., no listing all 7 colors, no "Inter font with tabular numerals", no "Bold and Fill weights").
    - If a change is a minor visual/typography/icon tweak, either omit it completely or fold it into a single terse bullet like `Minor UI and typography polish.` with **no** sub-details explaining what was polished.
  - **No internal code jargon:** Zero class names, ViewModels, file paths, migration IDs, or mid-version refactors.
  - **No marketing buzzwords:** Zero hype/fluff adjectives (*seamless, silky-smooth, elevated, refined, delightful, stunning, cohesive, blazing-fast*).
  - **Bad vs. Good examples:**
    - *Bad:* `- **Floating Settings modal:** Redesigned Settings as a centered 2-card floating glass modal.`
    - *Good:* `- Redesigned Settings as a centered floating modal.`
    - *Bad:* `- **7-color adaptive accent palette:** Added seven accent presets (Sky default, Sage, Mint, Lavender, Blush, Peach, and Butter) with separate Light and Dark variants and a double-ring indicator on the active swatch.`
    - *Good:* `- Added a 7-color adaptive accent palette.`
    - *Bad:* `- **Icon-only theme switcher:** Replaced the theme dropdown in Settings with a three-way segmented pill (Auto, Light, and Dark) using Monitor, Sun, and Moon icons.`
    - *Good:* `- Updated theme switcher in Settings.`
    - *Bad:* `- **Minor UI polish:** Switched to the Inter font family with tabular numerals for numeric readouts, and updated icons to larger Bold and Fill weights.`
    - *Good:* `- Minor UI and typography polish.`
  - Keep technical implementation details in `docs/PROGRESS.md` only.

## 7. Mandatory Documentation Lookup (MCP — Never Guess APIs)

- Use **Context7 MCP** to look up up-to-date documentation for third-party libraries and frameworks (**Avalonia 12.2.2**, **SkiaSharp**, **xUnit v3**, **Velopack**, etc.) before writing or modifying code — never guess APIs from memory.
- Use **Microsoft Learn MCP** to look up official documentation for **.NET 11 / C# 15**, BCL, `Microsoft.Data.Sqlite`, `System.IO.Compression`, `Microsoft.Extensions.DependencyInjection`, and `Microsoft.Testing.Platform`.

## 8. Git Workflow

- Run the full verification gate in Section 5 before committing.
- Only when verification passes cleanly (0 warnings, 0 errors, all tests passing):
  1. Inspect `git status -s`.
  2. Stage only task-relevant files (avoid blind `git add .`).
  3. Commit using **Conventional Commits** (`feat:`, `fix:`, `docs:`, `refactor:`, `test:`, `chore:`).
  4. Push directly to the current branch (`git push origin main` when on `main`).
- Skip committing and pushing on analysis-only, review, or planning turns, or when explicitly told not to.
- Release tags remain manual: **never** run `git tag`, **never** push tags, **never** force-push, and **never** rewrite or reset Git history.
