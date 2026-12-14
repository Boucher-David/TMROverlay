# Repository Surface

This repo contains production source, tester-facing docs, internal development assets, and local runtime data. Keep those categories visibly separated so release work does not accidentally package development logs or make support tooling look like normal product UI.

## Start here

The Windows collector reads iRacing and turns raw readings into a shared live snapshot. Pit Wall and OBS overlays read models from that snapshot through localhost. Browser review runs the same renderer on a Mac with sample or replayed data. Windows also offers an optional legacy workspace for native overlays and remaining settings.

The [browser Pit Wall architecture assessment](browser-pit-wall-architecture-assessment.md) describes the language choices, proposed folder ownership, and the order for separating browser, Windows, and portable model code.

| I want to… | Start here | Reuse |
| --- | --- | --- |
| Understand an overlay or change what it shows | [Overlay behavior guide](overlay-logic.md) and the overlay's folder under [Overlays](../src/TmrOverlay.App/Overlays/) | Look for the feature's `Definition` and `ViewModel` or model builder. Use the [behavior catalog](../src/TmrOverlay.Core/Overlays/OverlayBehaviorDescriptorCatalog.cs) when changing availability or content rules. |
| Change a color, size, or position | [Shared colors and defaults](../shared/tmr-overlay-contract.json) and [overlay geometry](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/contracts/overlay-geometry.json) | Reuse shared fonts, colors, dimensions, and layout helpers. Settings geometry is applied by [DesignV2SettingsLayout](../src/TmrOverlay.App/Overlays/SettingsPanel/DesignV2SettingsLayout.cs) on Windows and exposed as browser CSS variables. |
| Change a telemetry calculation or understand a value | [Core live telemetry](../src/TmrOverlay.Core/Telemetry/Live/) and the [iRacing telemetry notes](../telemetry.md) | Read through `ILiveTelemetrySource`. Collectors and replay providers write through `ILiveTelemetrySink`. Existing timing, fuel, weather, and car-position models are in Core. |
| Change Pit Wall | [Pit Wall usage](pit-wall-overlay.md), [panel catalogue](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/contracts/pit-wall-panels.json), and [workspace renderer](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/modules/pit-wall.js) | Choose which shared overlay models to request and reuse their renderers. Keep layout and setup behavior in the existing workspace scripts. |
| Change legacy Windows Settings | [SettingsPanel](../src/TmrOverlay.App/Overlays/SettingsPanel/) and the [Settings behavior guide](settings-overlay-logic.md) | `SettingsOverlayForm` wires application actions. `DesignV2SettingsSurface` builds and draws the controls. |
| Change a browser or OBS overlay | [BrowserSources assets](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/) and the [browser route catalog](../src/TmrOverlay.App/Overlays/BrowserSources/BrowserOverlayCatalog.cs) | Use the existing templates, styles, per-overlay modules, and the shared renderer. `BrowserOverlayModelFactory` turns the live snapshot into the model those pages render. |
| Reproduce a bug from a drive | [Capture and replay](capture-format.md), [browser replay](browser-capture-replay.md), and [live debugging](live-debug-link.md) | Use an existing fixture or the raw capture and replay format. The same captured moment can be inspected in the browser and replayed through the Windows app. |
| Find tests or understand what evidence is expected | [Portable model tests](../tests/TmrOverlay.Core.Tests/), [Windows app tests](../tests/TmrOverlay.App.Tests/), and the [overlay scenario contract](../tools/validation/overlay-scenario-contract.json) | Find the overlay or Settings area in the contract. It links to the relevant tests and images, and records scenarios that still need evidence. |
| Find the active milestone or future plans | [Version history](../VERSION.md) and the [roadmap notes](model-v2-future-branches.md#suggested-v1x-roadmap) | Check the current branch target first. The roadmap notes also preserve earlier plans and decisions that have since changed. |

For a first walkthrough, follow the [browser review steps in the README](../README.md). Open Standings, find its feature folder, and find `standings` in the scenario contract. For a display-only change, check its browser review screenshot, the localhost/OBS route, and the Windows-native evidence listed in the contract. For a calculation change, find the Core model feeding those views and start with a captured or synthetic test case.

## How far the UI modularization got

| Checkpoint | What landed |
| --- | --- |
| v0.15.0 (`51f3afe`) | The original WinForms Settings form moved reusable tab sections and control helpers into `SettingsOverlayTabSections.cs` and `SettingsUi.cs`. |
| v0.17.0 (`b30afd7`) and v0.18.5 (`63acc06`) | Design V2 became the Windows Settings surface and then the normal native live overlay design. This introduced shared visual building blocks and a separate Settings rendering surface. |
| v0.18.6 (`a34b24b`) and v0.19.0 (`8b8efd6`) | Browser overlays moved into production templates, styles and modules. Shared settings defaults and colors became a cross-surface contract. |
| v0.20.0 (`8ca6a6e`), v1.0.3 (`d3beab0`), and v1.2.0 (`014353f`) | Native and browser overlays adopted the completed live models. Measured geometry moved into its own contract with generated Windows constants and browser variables. Behavior and scenario evidence gained their own catalogs. |

The shared data, design, and behavior contracts are in place. The current Windows Settings surface still mixes page assembly, painting, and control implementations. The main native live form and browser model factory still hold code for many overlays. The old Settings form still carries hidden legacy controls. New work can reuse the shared contracts today, and the remaining file splits can follow one feature at a time.

The [Windows renderer plan](windows-renderer-modularization.md) starts with Input / Car State and Settings → General. For new presentation surfaces, see the [Pit Wall workspace proposal](pit-wall-workspace-proposal.md) and [VR assessment](vr-support-assessment.md).

## Customer And Tester Facing

- `README.md` should explain the product, supported workflows, local development basics, and where tester release instructions live.
- `docs/windows-release.md` is the tester handoff: download, checksum, install, upgrade, rollback, signing expectations, and diagnostics handoff.
- `docs/assets/` contains generated tester-facing documentation images, including the one-page Windows install/support tutorial.
- `assets/brand/` contains source brand assets that release tooling can derive platform-specific icons from.

These files can be shown to teammates without requiring private development context.

## Product Source And Validation

- `.github/workflows/` owns CI, PR gates, and release packaging.
- `src/` contains the Windows app and platform-neutral core code.
- `tests/` contains automated validation for core behavior, browser rendering, and tooling.
- `Directory.Build.props`, `tmrOverlay.sln`, and `TmrOverlay.cmd` are product build/launch support files.

Release packaging should include only published runtime output from `src/TmrOverlay.App`, not these source folders.

## Internal Development Assets

- `docs/` files other than tester release docs are mostly product-engineering notes: overlay logic, capture format, history evolution, IBT analysis, update strategy, and future branches. `docs/archive/` is for historical plans and research notes that still explain decisions but are not current task lists.
- `fixtures/` contains compact deterministic examples for tests and analysis assumptions.
- `history/baseline/` contains small tracked sample history for development; the app does not read it by default.
- `mocks/` contains screenshot and visual-review artifacts. These are validation/design artifacts, not publish output.
- `skills/` contains agent workflow context and validation instructions.
- `tools/` contains local analysis and rendering tools, including the Windows WinForms screenshot generator used by CI for native artifacts, the browser review server, and the browser review screenshot generator for fixture-backed browser and localhost overlay review.
- `local-mac/TmrOverlayMac/` is deprecated tracked local harness source for secondary macOS native-shell review and mock telemetry. Browser review is the primary local surface and screenshot generator for localhost/OBS parity now. Generated `.build`, app data, logs, captures, and local screenshots stay ignored.

These are useful inside the repo but should not appear in a Windows tester package.

## Local Runtime Data

The app writes user/runtime data outside the install folder by default, under `%LOCALAPPDATA%\TmrOverlay` on Windows. Repo-local runtime data exists only when development overrides are used and should stay ignored:

- `captures/`
- `logs/`
- `diagnostics/`
- `settings/`
- `history/user/`
- `runtime-state.json`
- `artifacts/`
- `*-*.diagnostics/`
- `*-*.zip` diagnostics bundles

The release workflow should continue auditing publish output so these folders cannot leak into a shipped package.

## Cleanup Candidates

- `artifacts/` is generated build/screenshot output, including Windows screenshot parity artifacts, and can be deleted locally whenever those files are no longer being inspected.
- Root diagnostics bundle folders or zip files, now named from car, track, and timestamp when session context is available, can be deleted locally after support review.
- Ignored raw capture folders under `captures/`, especially `captures/IBT/` and large capture directories, should live outside git or in external storage once analysis is complete.
- Raw captures should not be tracked. Keep durable evidence in compact fixtures, history baselines, or behavior docs; keep raw `telemetry.bin`, source `.ibt`, and full session YAML in ignored local storage or external archives while they are still useful for analysis.
- `mocks/overlay-catalog/` is exploratory reference material. Keep it under `mocks/` while useful, but do not treat it as product documentation.
