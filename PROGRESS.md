# Progress — Miharu

## Current Status

- **Milestone:** v0.1.0-alpha (Lean MVP)
- **Active Brief:** Implementation Brief #1 — Project Scaffolding, Git Setup & Core Documentation
- **Overall State:** Brief #1 complete and verified

## Brief #1 Scaffolding Checklist

- [x] Git repository initialized on `main` with `.gitignore` and MIT `LICENSE`
- [x] `Miharu.slnx`, `Directory.Build.props`, `Directory.Packages.props` (Central Package Management, xUnit v3), and `global.json` (Microsoft Testing Platform runner)
- [x] 4 source projects under `src/` (`Miharu.Core`, `Miharu.ReadingEngine`, `Miharu.Infrastructure`, `Miharu.Desktop`)
- [x] 2 xUnit v3 test projects under `tests/` (`Miharu.Core.Tests`, `Miharu.Infrastructure.Tests`)
- [x] Core documentation files at root (`README.md`, `AGENTS.md`, `ARCHITECTURE.md`, `DESIGN_SYSTEM.md`, `PROGRESS.md`)
- [x] `dotnet restore` succeeds with zero conflicts/downgrades and aligned `SkiaSharp` (`3.119.4`)
- [x] `dotnet build` succeeds with 0 warnings and 0 errors
- [x] `dotnet test` passes on both xUnit v3 test projects (3/3 passed)
- [x] `Miharu.Desktop` launches minimal `"Miharu"` window cleanly on Windows (`Responding=True`, `Title='Miharu'`)

## Confirmed Architectural & UI Decisions

- **Runtime & UI:** C# / `.NET 11` (`net11.0`, SDK `11.0.101`) + `Avalonia UI 12` (`12.2.2`), Windows 10/11 (`win-x64`).
- **Solution Format:** `Miharu.slnx`.
- **Image Pipeline:** Shared `SkiaSharp` (`3.119.4`, matching `Avalonia.Skia 12.2.2`) for zero-copy rendering via `ISkiaSharpApiLeaseFeature`.
- **Archive & Metadata (v0.1.0):** Built-in `System.IO.Compression` (`CBZ`/`ZIP`) + `System.Xml.Linq` (`ComicInfo.xml`).
- **Database:** SQLite (`Microsoft.Data.Sqlite 11.0.1`) + `Dapper 2.1.100`.
- **Testing:** xUnit v3 (`xunit.v3 4.0.4`, `OutputType=Exe`) running on native `Microsoft.Testing.Platform` (configured via `global.json`) + `Microsoft.NET.Test.Sdk 18.13.0` + `xunit.runner.visualstudio 4.0.2`.
- **UI/UX Direction:** Internal Floating Glass (Win 10/11 consistent), borderless custom titlebar, Light/Dark mode, Adaptive Dynamic Color (global accent in Library; cover dominant color in Series Details), collapsible floating glass sidebar, clean manga cards, immersive reader HUD (Top/Bottom capsule Floating Pills + compact Popovers).
- **License:** MIT (`Copyright (c) 2026 Miharu Contributors`).

## Active Tasks

- Ready for Implementation Brief #2 (domain models / database schema / design system tokens).

## Risks & Watchlist

- **SkiaSharp / Avalonia ABI alignment:** Any future upgrade to `Avalonia` must be paired with checking `Avalonia.Skia`'s transitive `SkiaSharp` dependency.
- **Win 10 vs Win 11 glass consistency:** Internal Floating Glass must rely on Avalonia/Skia rendering rather than Win 11-only Mica APIs.
- **xUnit v3 + .NET 11 tooling:** `global.json` opts `dotnet test` into `Microsoft.Testing.Platform` because VSTest target execution is no longer supported by MTP on .NET 10+ SDKs.
