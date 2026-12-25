# Miharu

**Miharu** is an open-source, offline-first Windows 10/11 desktop manga reader built with **.NET 11** and **Avalonia UI 12**.

It is designed around a clean 4-layer architecture starting with a fast, local-first **v0.1.0 Lean MVP**, with explicit boundaries to scale into **Online Sources (v0.3.0)** and **Self-hosted Servers (v1.0.0)**.

## v0.1.0 Lean MVP Scope

- Local folder library scanning with `CBZ`/`ZIP` archive support (`System.IO.Compression`).
- Embedded metadata parsing via `ComicInfo.xml` (`System.Xml.Linq`).
- High-performance, zero-copy page rendering pipeline powered by shared `SkiaSharp` (`ISkiaSharpApiLeaseFeature`).
- Persistent reading state and library index stored in SQLite (`Microsoft.Data.Sqlite` + `Dapper`).
- Modern **Internal Floating Glass** UI with borderless custom titlebar, Light/Dark modes, adaptive dynamic color, collapsible sidebar, clean manga cards, and immersive reader HUD.

## Tech Stack

| Layer | Technology |
| :--- | :--- |
| Runtime | C# / .NET 11 (`net11.0`) |
| Desktop UI | Avalonia UI 12 (`Avalonia.Desktop`, Zero-Theme base) |
| MVVM | `CommunityToolkit.Mvvm` |
| Imaging | `SkiaSharp` (aligned with `Avalonia.Skia` 12.x) |
| Archives & Metadata | `System.IO.Compression`, `System.Xml.Linq` |
| Database | SQLite (`Microsoft.Data.Sqlite`) + `Dapper` |
| Testing | xUnit v3 (`xunit.v3`) on Microsoft.Testing.Platform |

## Repository Layout

```text
Miharu/
├── Miharu.slnx
├── Directory.Build.props
├── Directory.Packages.props
├── src/
│   ├── Miharu.Core/              # Domain models & interfaces (zero UI/OS deps)
│   ├── Miharu.ReadingEngine/     # UI-agnostic reading logic (refs Core only)
│   ├── Miharu.Infrastructure/    # Scanner, CBZ/ZIP, SkiaSharp, SQLite/Dapper
│   └── Miharu.Desktop/           # Avalonia UI 12 desktop application (MVVM)
└── tests/
    ├── Miharu.Core.Tests/        # xUnit v3 tests for Miharu.Core
    └── Miharu.Infrastructure.Tests/ # xUnit v3 tests for Miharu.Infrastructure
```

## Build & Run

### Prerequisites

- Windows 10 or Windows 11 (`x64`)
- [.NET 11 SDK](https://dotnet.microsoft.com/)

### Commands

```powershell
# Restore all packages (Central Package Management)
dotnet restore Miharu.slnx

# Build the entire solution
dotnet build Miharu.slnx --no-restore

# Run unit tests (Microsoft.Testing.Platform)
dotnet test --solution Miharu.slnx -c Release

# Launch the desktop application
dotnet run --project src/Miharu.Desktop
```

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — 4-layer architecture, dependency rules, and roadmap boundaries.
- [docs/DESIGN_SYSTEM.md](docs/DESIGN_SYSTEM.md) — Visual direction, tokens, adaptive color, Library & Reader HUD specs.
- [docs/PROGRESS.md](docs/PROGRESS.md) — Live implementation status, completed briefs, decisions, and risks.
- [AGENTS.md](AGENTS.md) — Mandatory rules for AI coding agents working in this repository.

## License

Miharu is licensed under the [MIT License](LICENSE). Copyright (c) 2026 Miharu Contributors.
