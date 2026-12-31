---
name: code-audit
description: Perform a thorough, read-only 11-category code audit of the Miharu (.NET 11, Native AOT, Avalonia 12.2 Zero-Theme) codebase and produce a prioritized Fix-Now vs. Defer implementation plan. Use before major releases or milestones (e.g., v0.7.0, v1.0.0) or when the user asks for a full repository audit.
---

# Miharu 11-Category Code Audit Skill

Run a disciplined, **read-only** audit of the entire Miharu repository (`src/`, `tests/`, `Directory.*.props`, `.github/workflows/`, `docs/`, `THIRD-PARTY-NOTICES.md`, `README.md`) before making any code changes. Produce exact `path:line` evidence, severity ratings, regression risk, and a strict **Fix Now vs. Defer** plan.

## 1. Parallel Audit Execution (4-Way Split)

Keep context clean by dispatching **4 parallel read-only `research` subagents** (or equivalent sequential passes if subagents are unavailable):

1. **Core, ReadingEngine & Infrastructure Auditor**
   - `src/Miharu.Core/`, `src/Miharu.ReadingEngine/`, `src/Miharu.Infrastructure/`
   - Covers Categories 1–9.
2. **Desktop C# Auditor**
   - `src/Miharu.Desktop/` (`ViewModels/`, `Services/`, `Reader/`, `Program.cs`, `App.axaml.cs`, `MainWindow.axaml.cs`, `Views/*.axaml.cs`)
   - Covers Categories 1–9.
3. **DesignSystem & XAML Auditor**
   - `src/Miharu.Desktop/DesignSystem/`, `src/Miharu.Desktop/Views/*.axaml`, `src/Miharu.Desktop/MainWindow.axaml`, `src/Miharu.Desktop/App.axaml`
   - Covers Categories 2, 3, 4, 7, 8, 10.
4. **Dependencies, CI/CD, Notices & Tests Auditor**
   - `Directory.Packages.props`, `Directory.Build.props`, `global.json`, `Miharu.slnx`, all `*.csproj`, `.github/workflows/*.yml`, `THIRD-PARTY-NOTICES.md`, `tests/`
   - Covers Categories 1, 11.

## 2. Mandatory 11-Category Rubric

1. **Architecture:**
   - Verify strict 4-layer `<ProjectReference>` boundaries (`Miharu.Core` = 0 external NuGet; `Miharu.ReadingEngine` refs `Miharu.Core` only; `Miharu.Infrastructure` refs `Miharu.Core` only, zero `Avalonia.*`; `Miharu.Desktop` composition root).
   - Check for service-locator leaks (`AppServices`/`Application.Current`), constructor bloat, and domain logic leaking into `.axaml.cs`.
2. **Duplicated Code:**
   - Flag copy-pasted helpers (SQLite, HTTP, file cleanup, `Process.Start`, XML sanitization, modal overlay animations, ViewModel sync boilerplate, XAML popups/modals).
3. **Dead Code:**
   - Verify **zero C# AND zero XAML** references before flagging unused files, classes, methods, `[RelayCommand]`s, events, private fields, `MiharuIconKind`/`PhosphorIconData` entries, `ControlTheme`s, and stale feature-specific design tokens.
4. **Oversized Files & Methods:**
   - Inventory largest `.cs` and `.axaml` files and longest methods. Propose only surgical, behavior-preserving `partial class` splits or cohesive helper extractions.
5. **Error Handling:**
   - Flag swallowed `catch { }` blocks, missing `CrashLogger.LogException` calls, caught `OperationCanceledException`, invalid XML 1.0 control chars, missing UI-thread path/input guards, and non-atomic writes lacking `.tmp` cleanup.
6. **Async & Concurrency:**
   - Flag `async void` outside UI event handlers, unobserved fire-and-forget tasks, `Interlocked.Exchange` CTS token read races, missing `CancellationToken` propagation, redirected child `StandardError` pipe deadlocks, unawaited tasks racing with cleanup, out-of-order DB/file writes, and lock-ordering violations (never await `SemaphoreSlim` while holding `lock`).
7. **Resource Leaks:**
   - Audit `IDisposable`/`IAsyncDisposable` lifetimes (`SKBitmap`, `SKImage`, `SKPaint`, `SKColorFilter`, `WriteableBitmap`, `PdfDocument`, `Stream`, `MemoryStream`, `HttpClient`, `Process`, `FileSystemWatcher`, `CancellationTokenSource`, `DispatcherTimer`, `SemaphoreSlim`).
   - Audit unsubscribed events on `OnDetachedFromVisualTree` / `OnClosed` / `Dispose()`, and verify `Dispose()` never runs inside hot locks.
8. **Performance:**
   - Verify Native AOT compatibility (`<IsAotCompatible>true</IsAotCompatible>`, zero reflection JSON/ORM, 0 `IL2xxx`/`IL3xxx` warnings).
   - Check per-frame allocations in `ReaderCanvas`, `GlassSurface`, `SkeletonBox`, `LoadingSpinner`, `ResponsiveAutoFitPanel`.
   - Confirm `0%` idle GPU blur & RAF clock guarantees, UI-thread disk/DB/process calls (including `DragOver`), virtualization breakers (`StackPanel` inside `ScrollViewer`), and SQLite indexing / N+1 scans.
9. **Security:**
   - Audit Zip Slip / Zip Bomb (`ArchiveSecurityGuard`, `BoundedReadStream`) on **both** read and write paths.
   - Audit XXE prohibition, 100% SQL parameterization, download streaming byte caps (header + chunked byte counting), `Process.Start` scheme/quote/control-char guards, `--` end-of-options separator before external URLs, stdout/manifest path confinement (`IsPathInsideRoot`), DPAPI protection for stored credentials, and secret redaction in `CrashLogger`.
10. **Consistency:**
    - Verify 100% `x:DataType` compiled bindings (zero `ReflectionBinding`), Zero-Theme compliance (zero hardcoded hex/named colors outside `Tokens/`), `DynamicResource` vs `StaticResource` for theme brushes, Pill (`Radius.Capsule`) / `ComboBox` / solid-vs-glass popup alignment, `MinWidth="760"` responsiveness, and doc sync with `AGENTS.md` / `DESIGN_SYSTEM.md`.
11. **Dependencies, CI/CD, Notices & Test Coverage:**
    - Verify Central Package Management (`Directory.Packages.props`), zero inline `Version="..."`, zero forbidden packages (`Avalonia.Themes.*`, `FluentAvalonia`, `xunit` v2, `xunit.runner.visualstudio`).
    - Cross-check resolved packages, embedded fonts/icons, and native binaries against `THIRD-PARTY-NOTICES.md`, installer publish outputs (`LICENSE`, `THIRD-PARTY-NOTICES.md`), and the in-app *Third-Party Licenses* dialog.
    - Check CI/Release workflows for `-warnaserror`, `env:` indirection, SemVer validation, least-privilege `permissions:`, and `AssemblyVersion`/`FileVersion` propagation.
    - Inventory `xunit.v3` tests and identify high-value untested fragile paths.

## 3. Severity Rubric & Report Template

- **Critical:** Active data loss, crash on startup/core flow, remote code execution, or exposed credential leak in shipping binaries.
- **High:** Reproducible race condition/deadlock, plaintext secret storage, unredacted secret logging, missing license compliance, CI safety gap, or hot-path 60–120Hz frame stutter.
- **Medium:** Bounded-resource/security hardening gap, swallowed exception losing diagnostics, minor leak, or Zero-Theme violation.
- **Low:** Dead code, trivial duplication, unused icons/tokens, or doc drift.

Report every finding in a table:

| Sev | Location (`path:line`) | Concrete Evidence | Risk | Disposition (`Fix Now` / `Defer` / `Keep As-Is`) |
| :--- | :--- | :--- | :--- | :--- |

## 4. Safe Cleanup & Verification Gate

- Always separate **Fix Now** (real bugs, security, async hazards, leaks, dead code, low-risk perf wins, high-value tests) from **Defer** (high-churn splits, cross-VM base classes, risky layout rewrites).
- Never modify source files until the plan is approved.
- After implementing approved fixes, verify all 4 mandatory gates with **0 errors, 0 warnings, and 0 `IL2xxx`/`IL3xxx` warnings**:
  1. `dotnet format Miharu.slnx --no-restore --verify-no-changes`
  2. `dotnet build Miharu.slnx -c Release --no-restore -warnaserror`
  3. `dotnet test --solution Miharu.slnx -c Release --no-build`
  4. `dotnet publish src/Miharu.Desktop/Miharu.Desktop.csproj -c Release -r win-x64 --no-restore -warnaserror -o artifacts/publish/win-x64`
- Run the live published Native AOT `Miharu.exe` smoke test, verify zero runtime error logs, delete temporary `artifacts/`, and push cleanly to `main` (never create git tags).
