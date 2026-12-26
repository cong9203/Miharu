# Architecture

Miharu follows a strict **4-layer architecture** designed for fast offline performance in **v0.1.0**, while keeping clean extension seams for **Online Sources (v0.3.0)** and **Self-hosted Servers (v1.0.0)**.

## Dependency Graph

```mermaid
flowchart TD
    Desktop["Miharu.Desktop<br/>(Avalonia UI 12, MVVM, Design System)"]
    Engine["Miharu.ReadingEngine<br/>(UI-agnostic Reading Logic)"]
    Infra["Miharu.Infrastructure<br/>(Scanner, CBZ/ZIP, SkiaSharp, SQLite/Dapper)"]
    Core["Miharu.Core<br/>(Domain Models & Interfaces)"]
    CoreTests["Miharu.Core.Tests (xUnit v3)"]
    EngineTests["Miharu.ReadingEngine.Tests (xUnit v3)"]
    InfraTests["Miharu.Infrastructure.Tests (xUnit v3)"]

    Desktop --> Core
    Desktop --> Engine
    Desktop --> Infra
    Engine --> Core
    Infra --> Core
    CoreTests --> Core
    EngineTests --> Engine
    EngineTests --> Core
    InfraTests --> Infra
    InfraTests --> Core
```

## Layer Responsibilities

### 1. `Miharu.Core`
- Pure .NET class library (`net11.0`) with **zero external NuGet dependencies**.
- Owns domain models (Series, Chapter, Volume, Page, ReadingProgress, LibrarySource, Metadata).
- Owns core abstraction interfaces (`ISourceProvider`, `IPageStreamProvider`, `IImageDecoder`, `ILibraryRepository`, `IMetadataParser`, etc.).
- Contains no UI, SkiaSharp, SQLite, or Windows-specific types.

### 2. `Miharu.ReadingEngine`
- UI-agnostic class library referencing **`Miharu.Core` only**.
- Owns reading session state, pagination (single/double/spread/webtoon modes), RTL/LTR direction logic, viewport zoom/fit math, and lookahead preloading policies.
- Emits UI-independent commands/states consumed by `Miharu.Desktop` ViewModels.
- Zero references to `Avalonia.*`.

### 3. `Miharu.Infrastructure`
- Concrete implementations of `Miharu.Core` interfaces.
- **Local Library Scanner:** Discovers series folders and supported archive files on disk.
- **Archive & Metadata Pipeline:** Built-in `System.IO.Compression` (`CBZ`/`ZIP`) + `System.Xml.Linq` (`ComicInfo.xml`), strictly blocking path traversal (`../`) and enforcing decompression size limits against Zip Bombs.
- **Image Pipeline:** Shared `SkiaSharp` (version-aligned with `Avalonia.Skia` 12.x) for off-thread decoding, thumbnailing, deterministic disposal, bounded LRU caching, and dominant cover color extraction.
- **Persistence:** SQLite (`Microsoft.Data.Sqlite`) + `Dapper` micro-ORM for library indexing, metadata caching, and reading history.

### 4. `Miharu.Desktop`
- Avalonia UI 12 desktop executable (`WinExe`) targeting Windows 10/11 (`win-x64`).
- **Zero-Theme Base:** No `Avalonia.Themes.Fluent`, `Fluent2`, `Simple`, `FluentAvalonia`, or `Material.Icons.Avalonia`. All control templates and tokens live under `src/Miharu.Desktop/DesignSystem/`.
- MVVM presentation layer using `CommunityToolkit.Mvvm` with compiled bindings enabled (`AvaloniaUseCompiledBindingsByDefault=true`).
- Houses the Design System resource dictionaries (Light/Dark tokens, Internal Floating Glass styles, adaptive dynamic color services).
- Renders manga pages using **zero-copy SkiaSharp leasing** via `ISkiaSharpApiLeaseFeature` inside a custom reader control.
- Composition root wiring `Core`, `ReadingEngine`, and `Infrastructure`.

## Testing Strategy

| Project | Framework | Scope |
| :--- | :--- | :--- |
| `tests/Miharu.Core.Tests` | xUnit v3 (`OutputType=Exe`) | Domain models, value invariants, core contracts. |
| `tests/Miharu.ReadingEngine.Tests` | xUnit v3 (`OutputType=Exe`) | Spread pairing (RTL/LTR, cover offset, wide spreads), webtoon tiling/windowing, viewport fit math, ref-counted LRU cache & preload cancellation, reading session transitions. |
| `tests/Miharu.Infrastructure.Tests` | xUnit v3 (`OutputType=Exe`) | Scanner, CBZ/ZIP extraction, `ComicInfo.xml` parsing, SkiaSharp pipeline, SQLite/Dapper repositories. |

## Extensibility Boundaries (v0.1.0 → v0.3.0 → v1.0.0)

| Version | Capability | How It Plugs In |
| :--- | :--- | :--- |
| **v0.1.0** (Lean MVP) | Local folders, `CBZ`/`ZIP`, `ComicInfo.xml`, SQLite | Local filesystem `ISourceProvider` + archive reader in `Miharu.Infrastructure`. |
| **v0.3.0** (Online Sources) | External manga source connectors, caching, downloads | Additional `ISourceProvider` implementations behind the existing `Miharu.Core` contract; `Miharu.ReadingEngine` remains unchanged. |
| **v1.0.0** (Self-hosted Servers) | Komga / Kavita / Miharu server sync & multi-device progress | Remote `ISourceProvider` + sync adapter implementing repository/progress contracts; Desktop views reuse the same ViewModels and Reader HUD. |

## Non-Negotiable Constraints

1. `Miharu.Core` and `Miharu.ReadingEngine` must never reference `Avalonia.*`.
2. `SkiaSharp` version is pinned centrally in `Directory.Packages.props` and matched to `Avalonia.Skia`'s major/minor baseline.
3. Heavy decoding, archive extraction, and database I/O stay off the UI thread at all times.
