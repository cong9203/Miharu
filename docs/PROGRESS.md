# Progress — Miharu

## Current Status

- **Milestone:** v0.1.0-alpha (Lean MVP)
- **Active Brief:** Implementation Brief #1.1 — Docs Restructure & Strict `AGENTS.md` Alignment
- **Overall State:** Brief #1 and Brief #1.1 complete and verified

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

- Ready for Implementation Brief #2 (Design System tokens / domain models / database schema).

## Risks & Watchlist

- **SkiaSharp / Avalonia ABI alignment:** Any future upgrade to `Avalonia` must be paired with checking `Avalonia.Skia`'s transitive `SkiaSharp` dependency.
- **Win 10 vs Win 11 glass consistency:** Internal Floating Glass must rely on Avalonia/Skia rendering rather than Win 11-only Mica APIs; live blur must be disabled when hidden/collapsed/disabled.
- **Zero-Theme control coverage:** Every built-in Avalonia control used in future UI briefs will need custom templates under `src/Miharu.Desktop/DesignSystem/`.
