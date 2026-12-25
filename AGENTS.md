# AGENTS.md — AI Coding Agent Guidelines

Every AI coding agent working on **Miharu** MUST follow these rules strictly.

## 1. Read Before You Code

Before starting any task or proposing changes, always read:
1. `PROGRESS.md` — current milestone, active tasks, confirmed decisions, and risks.
2. `ARCHITECTURE.md` — 4-layer module boundaries and dependency rules.
3. `DESIGN_SYSTEM.md` — visual tokens, glass surfaces, adaptive color, and layout rules.

## 2. Strict Module Boundaries

Enforce the 4-layer dependency graph without exception:

- `Miharu.Core`: Pure domain models and interfaces. **Zero** references to `Avalonia.*`, `SkiaSharp`, `Microsoft.Data.Sqlite`, or OS-specific packages.
- `Miharu.ReadingEngine`: UI-agnostic reading state, pagination, layout, and preloading logic. **References `Miharu.Core` only.** Zero references to `Avalonia.*`.
- `Miharu.Infrastructure`: Local file scanning, `CBZ`/`ZIP` reading, `ComicInfo.xml` parsing, `SkiaSharp` decoding/processing, and SQLite/Dapper persistence. References `Miharu.Core`.
- `Miharu.Desktop`: Avalonia UI 12 app, MVVM ViewModels, custom controls, design system tokens, and views. References `Core`, `ReadingEngine`, and `Infrastructure`.

## 3. Performance & Threading Discipline

- **Never** decode images, extract archive entries, parse XML, or execute SQLite/disk I/O on the UI thread.
- Use async/background workers and pooled/bounded caches for page decoding and thumbnail generation.
- Preserve zero-copy rendering in the Reader via `SkiaSharp` and Avalonia's `ISkiaSharpApiLeaseFeature`—do not round-trip decoded bitmaps through unnecessary byte copies.
- Dispose `SKBitmap` / `SKImage` / `Stream` resources deterministically.

## 4. UI & Design System Discipline

- **Never** hardcode colors, opacity values, blur radii, corner radii, font sizes, or spacing outside the design token resource dictionaries defined in `DESIGN_SYSTEM.md`.
- Maintain full Light and Dark theme parity on every new surface, control, and state.
- Follow the **Internal Floating Glass** aesthetic consistently across Windows 10 and Windows 11 (avoid OS-only Mica/Acrylic assumptions for core surfaces).
- Keep compiled bindings (`AvaloniaUseCompiledBindingsByDefault=true`) enabled; always specify `x:DataType`.

## 5. Dependency & Package Discipline

- Manage all NuGet versions centrally in `Directory.Packages.props`. Never add inline `Version="..."` attributes inside `.csproj` files.
- Do not add third-party NuGet packages unless explicitly approved in the active implementation brief.
- Keep `SkiaSharp` aligned with the major/minor version required by `Avalonia.Skia` to prevent runtime ABI mismatches.

## 6. Verification & Progress Tracking

- Run `dotnet build Miharu.slnx` and `dotnet test Miharu.slnx` after changes. Fix all build errors and failing tests before reporting completion.
- Update `PROGRESS.md` **only after** verification succeeds (never pre-check unverified items).
- Keep changes minimal and strictly scoped to the current implementation brief.

## 7. Git & Commit Conventions

Use **Conventional Commits**:
- `feat:` — new user-facing capability or module
- `fix:` — bug fix
- `docs:` — documentation-only changes
- `refactor:` — restructuring without behavior change
- `test:` — adding or updating tests
- `chore:` — tooling, scaffolding, package updates, or maintenance

Never execute `git push`, create remote repositories, or modify CI/CD settings unless explicitly asked by the user.
