# Miharu

**Miharu** is an open-source, offline-first Windows 10/11 desktop manga reader built with **.NET 11** and **Avalonia UI 12**.

It is designed around a clean 4-layer architecture starting with a fast, local-first **v0.1.0 Lean MVP**, with explicit boundaries to scale into **Online Sources (v0.3.0)** and **Self-hosted Servers (v1.0.0)**.

## v0.1.0 Feature Set

- **Local Library & Category Browsing:** Incremental local folder scanning for `CBZ`/`ZIP` archives and image folders (`System.IO.Compression`) with path-traversal and Zip Bomb safeguards, `ComicInfo.xml` metadata parsing (`System.Xml.Linq`), folder-first `SubFolderCategories` browsing, instant search, and Favorites / Continue Reading shelves.
- **Series Details & Adaptive Dynamic Color:** Off-thread WebP cover caching and dominant cover color extraction (`SkiaSharp`) with WCAG AA contrast clamping that tints the Series Details backdrop automatically in both Light and Dark modes.
- **Zero-Copy Immersive SkiaSharp Reader:** GPU-accelerated `ReaderCanvas` (`ICustomDrawOperation` + `ISkiaSharpApiLeaseFeature`) wired to `Miharu.ReadingEngine` with Single Page, Double-Page Spread (RTL/LTR + cover offset), and Webtoon vertical strip (4096px GPU-safe tiling), cursor-anchored zoom/pan, ±2 lookahead prefetching, and debounced SQLite progress persistence.
- **Zero-Theme Internal Floating Glass UI:** Custom Avalonia 12.2.2 control templates and tokens using native `Visual.BackdropEffect` (`BlurEffect`) on floating Sidebar, glass manga/folder cards, and auto-hiding capsule Reader HUD bars (live blur disabled when hidden), plus zero-dependency `@phosphor-icons/core` vector icons (`MiharuIcon`).

## Tech Stack

| Layer | Technology |
| :--- | :--- |
| Runtime | C# / .NET 11 (`net11.0`) |
| Desktop UI | Avalonia UI `12.2.2` (`Avalonia.Desktop`, Zero-Theme base, native `BackdropEffect`) |
| MVVM | `CommunityToolkit.Mvvm` |
| Imaging | `SkiaSharp` `3.119.4` (aligned with `Avalonia.Skia` `12.2.2`) |
| Archives & Metadata | `System.IO.Compression`, `System.Xml.Linq` |
| Database | SQLite (`Microsoft.Data.Sqlite`, direct typed commands, WAL mode) |
| Packaging | .NET 11 Native AOT (`win-x64`) + `Velopack` |
| Testing | xUnit v3 (`xunit.v3`) on Microsoft.Testing.Platform |

## Repository Layout

```text
Miharu/
├── Miharu.slnx
├── Directory.Build.props
├── Directory.Packages.props
├── src/
│   ├── Miharu.Core/                  # Domain models, theming & category helpers (zero UI/OS deps)
│   ├── Miharu.ReadingEngine/         # UI-agnostic reading session, layout & LRU cache (refs Core only)
│   ├── Miharu.Infrastructure/        # Scanner, CBZ/ZIP, ComicInfo, SkiaSharp, direct SQLite
│   └── Miharu.Desktop/               # Avalonia UI 12 desktop application, DesignSystem & ReaderCanvas
└── tests/
    ├── Miharu.Core.Tests/            # xUnit v3 tests for Miharu.Core
    ├── Miharu.ReadingEngine.Tests/   # xUnit v3 tests for Miharu.ReadingEngine
    └── Miharu.Infrastructure.Tests/  # xUnit v3 tests for Miharu.Infrastructure
```

## Build & Run

### Prerequisites

- Windows 10 or Windows 11 (`x64`)
- [.NET 11 SDK](https://dotnet.microsoft.com/)

### Commands

```powershell
# Verify formatting
dotnet format Miharu.slnx --verify-no-changes

# Build the entire solution (Release)
dotnet build Miharu.slnx -c Release

# Run all unit tests (Microsoft.Testing.Platform)
dotnet test --solution Miharu.slnx -c Release

# Launch the desktop application
dotnet run --project src/Miharu.Desktop -c Release

# Publish Native AOT Release build for win-x64
dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 -o artifacts/publish/win-x64
```

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — 4-layer architecture, dependency rules, and roadmap boundaries.
- [docs/DESIGN_SYSTEM.md](docs/DESIGN_SYSTEM.md) — Visual direction, tokens, adaptive color, Library & Reader HUD specs.
- [docs/PROGRESS.md](docs/PROGRESS.md) — Live implementation status, completed briefs, decisions, and risks.
- [docs/CHANGELOG.md](docs/CHANGELOG.md) — Plain, concrete release history.
- [AGENTS.md](AGENTS.md) — Mandatory rules for AI coding agents working in this repository.

## License

Miharu is licensed under the [MIT License](LICENSE). Copyright (c) 2026 Miharu Contributors.
