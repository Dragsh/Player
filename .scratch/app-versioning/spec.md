# SemVer 2.0.0 Beta Versioning & Window Title Display

Status: ready-for-agent

## Problem Statement

The Simple Winamp desktop player (`Task_3`) currently ships with static placeholder assembly version metadata (`1.0.0.0`) and a static window title (`Simple Winamp`). Neither end users testing beta builds nor maintainers inspecting compiled binaries can identify which build is running, what changed between iterations, or verify that assembly metadata follows a consistent Semantic Versioning lifecycle. In addition, without an explicit versioning policy in project instructions, automated changes risk drifting or skipping version increments across commits.

## Solution

Adopt SemVer 2.0.0 pre-release versioning (`0.MINOR.PATCH-beta.N`, starting at `0.4.0-beta.1`) as a single source of truth in the `Task_3` assembly metadata, surface the normalized version cleanly in the main application window title (`Simple Winamp — v0.4.0-beta.1`), and codify automatic per-commit version increment rules in the repository's agent policy so every future production change stays synchronized without manual bookkeeping.

## User Stories

1. As a beta tester, I want to see the current SemVer build version in the main window title next to the application name, so that I immediately know which build I am running when reporting bugs or testing new features.
2. As a beta tester, I want the window title to stay concise and clean (`Simple Winamp — v0.4.0-beta.1`) without raw commit hashes or build metadata clutter, so that it remains readable even at the minimum window width of 400 px.
3. As a Windows user inspecting executable properties, I want the compiled binary's Product Name, File Version, and Product Version to match the displayed beta version, so that I can distinguish builds directly in File Explorer.
4. As a user running a build whose informational version attribute is missing or blank, I want the application to fall back gracefully to numeric assembly versions or the plain application title (`Simple Winamp`), so that the window title never displays broken formatting like `Simple Winamp — v`.
5. As a developer maintaining the WPF MVVM architecture, I want assembly version retrieval isolated behind an injectable provider interface, so that ViewModel logic and UI title formatting remain decoupled from reflection and deterministically unit-testable.
6. As a developer maintaining existing tests, I want the version provider dependency on the main ViewModel to be optional with a sensible production default, so that existing unit tests continue to compile and pass without boilerplate updates.
7. As a maintainer reviewing pull requests and commits, I want a single source of truth for the application version in `Task_3` assembly metadata, so that changing the version updates both binary metadata and UI title automatically.
8. As a maintainer working with coding agents, I want explicit, unambiguous SemVer increment rules (`feat`, `fix`, `refactor`/`perf`, `docs`/`test`/`chore`) documented in the root agent instructions, so that every production commit increments the beta version consistently once per commit.
9. As a maintainer preparing for a future stable release, I want `AssemblyVersion` kept stable within each `MINOR` release (`0.MINOR.0.0`) and promotion to `1.0.0` gated strictly behind explicit user confirmation, so that upgrades never prematurely leave beta or cause unnecessary assembly binding churn.
10. As a maintainer enforcing workspace boundaries, I want `Task_1` and `Task_2` left untouched and the test assembly versioned independently from the production player assembly, so that reference tasks remain immutable and test builds do not add versioning noise.

## Implementation Decisions

- **Single source of truth for version metadata**: The `Task_3` assembly metadata attributes are the authoritative version definition. Product and title metadata are aligned to `Simple Winamp`. The test assembly remains independently versioned and is not bumped with production releases.
- **Starting version and attribute synchronization**: Beta versioning starts at `0.4.0-beta.1` and synchronizes three assembly attributes:
  - Beta format (`0.MINOR.PATCH-beta.N`): `AssemblyVersion` = `0.MINOR.0.0`, `AssemblyFileVersion` = `0.MINOR.PATCH.N`, `AssemblyInformationalVersion` = `0.MINOR.PATCH-beta.N`.
  - Stable format (`MAJOR.MINOR.PATCH`): `AssemblyVersion` = `MAJOR.MINOR.0.0`, `AssemblyFileVersion` = `MAJOR.MINOR.PATCH.0`, `AssemblyInformationalVersion` = `MAJOR.MINOR.PATCH`.
- **Version provider contract (`IAppVersionProvider` / `AssemblyAppVersionProvider`)**:
  - Exposes a single read-only `DisplayVersion` string representing the normalized SemVer value without a leading `v` prefix and without `+build` metadata.
  - Reads `AssemblyInformationalVersionAttribute` first, trims whitespace, strips any `+...` SemVer build metadata suffix, and strips an accidental leading `v`/`V` before a digit.
  - Falls back sequentially to `AssemblyFileVersionAttribute`, then numeric `AssemblyName.Version` (`Major.Minor.Build`), and finally an empty string if unavailable.
  - Accepts an optional target `Assembly` (defaulting to the `Task_3` assembly) and exposes pure normalization/resolution helpers for deterministic testing.
- **ViewModel and Composition Root integration**:
  - The main ViewModel accepts an optional `IAppVersionProvider` parameter at the end of its constructor (defaulting to `AssemblyAppVersionProvider`), while the application Composition Root wires the concrete provider explicitly.
  - The ViewModel exposes read-only `AppVersion` and `WindowTitle` properties. `WindowTitle` formats localized `AppTitle` and `MainWindowTitleFormat` resource strings into `Simple Winamp — v{version}`, falling back to `AppTitle` alone when `AppVersion` is empty.
- **View binding and display scope**:
  - The main window binds its `Title` property directly to `WindowTitle` with a safe XAML fallback value of `Simple Winamp`.
  - The version is displayed exclusively in the main window title bar; error logs and status bar text remain unchanged.
- **Agent Versioning Policy**:
  - Codified in the root agent instructions under the `## Versioning Policy` section.
  - Applies before every commit modifying production code in `Task_3`, once per commit, selecting the highest precedence in mixed commits (`feat` > `fix` > `refactor`/`perf`):
    - `feat` → `0.(MINOR+1).0-beta.1`
    - `fix` → `0.MINOR.(PATCH+1)-beta.1`
    - `refactor` / `perf` → `0.MINOR.PATCH-beta.(N+1)`
    - `docs` / `test` / `chore` (no production code changes in `Task_3`) → no version change
  - Leaving beta (`1.0.0`) and any `MAJOR` increment require explicit user request.

## Testing Decisions

- **Testing philosophy**: Validate observable contracts and invariants rather than hardcoding a transient version string in live-assembly checks, ensuring future automatic version increments never cause false test failures while still catching unsynchronized attributes immediately.
- **Seams**:
  - **Highest UI seam**: STA WPF window test instantiating the main window with a ViewModel backed by a fake version provider, verifying live XAML `Title` binding.
  - **ViewModel seam**: Testing `MainViewModel.AppVersion` and `MainViewModel.WindowTitle` through `IAppVersionProvider` (normal SemVer, `+build` metadata stripping, whitespace/empty fallback, and default null-provider behavior).
  - **Provider & assembly contract seam**: Testing `AssemblyAppVersionProvider` normalization/fallback rules directly and asserting SemVer 2.0.0 validity plus three-attribute synchronization (`AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`) on the compiled `Task_3` assembly.
- **Prior art**: Follows the existing test patterns in the test suite (`Fake*` doubles in shared test fakes, ViewModel unit tests, and off-screen STA WPF window tests with dispatcher flushing).

## Out of Scope

- Modifying or versioning `Task_1`, `Task_2`, or `Task_3.Tests` assembly versions.
- Adding an "About" dialog, status-bar version label, or injecting the version string into error log files.
- Showing the currently playing track name inside the window title bar.
- Automatic Git tag creation, CI release pipelines, or automatic promotion to `1.0.0`.

## Further Notes

- The live-assembly invariant test acts as an automated guardrail for the `## Versioning Policy` in `AGENTS.md`: if any future commit updates `AssemblyInformationalVersion` without synchronously updating `AssemblyVersion` and `AssemblyFileVersion`, the test suite will fail immediately.
