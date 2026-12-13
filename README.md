# TmrOverlay

TmrOverlay is a Windows companion app for iRacing. It runs as a tray application, reads live iRacing telemetry, and renders small purpose-built overlays for racing, streaming, and support workflows.

The production app is Windows-only because it talks to iRacing through the SDK. The browser review UI is the primary local parity surface for localhost/OBS behavior and generated review screenshots; the tracked macOS harness is deprecated secondary native-shell scaffolding for cases that still need it.

New to the codebase? The [repository map](docs/repo-surface.md) shows where to find an overlay, change its design, reuse a telemetry model, or run a review.

TmrOverlay is not affiliated with or endorsed by iRacing.

## Current Status

See [version history](VERSION.md) for the active branch target and [Git tags](https://github.com/Boucher-David/TMROverlay/tags) for published milestones.

Current releases focus on:

- reliable Windows install/update flow
- clear settings and support surfaces
- standings, relative, radar, flags, track map, fuel, and race-state overlays
- local OBS/localhost routes
- diagnostic capture and support bundles that help validate behavior from real sessions

## Features

- **Settings app:** a fixed-size WinForms control surface for overlay visibility, scale, opacity where useful, units, content/header/footer controls, OBS localhost size hints, update state, support actions, and diagnostics.
- **Native overlays:** Standings, Relative, Track Map, Fuel Calculator, Flags, Session / Weather, Pit Service, Input / Car State, local in-car Radar, Gap To Leader, and Stream Chat.
- **Localhost overlays:** OBS routes for capture workflows, including Standings, Relative, Fuel, Session / Weather, Pit Service, Inputs, Radar, Gap To Leader, Track Map, Stream Chat, and Garage Cover.
- **Garage Cover:** a localhost privacy cover for OBS that hides garage/setup details with a user-imported image or a fail-closed fallback.
- **Telemetry model:** normalized live snapshot models for timing, relative, spatial/radar, weather, fuel/pit, race events, inputs, race projection, and track-map state.
- **Local history:** compact per-car/track/session summaries for fuel and stint context without making raw telemetry the normal data path.
- **Diagnostics:** support bundles, rolling logs, performance snapshots, model parity evidence, live overlay diagnostics, and opt-in raw capture for deeper investigation.
- **Pit Wall pilot:** open it from the Windows tray for read-only race, class, team-car, and pit-stop context. The localhost route also works as an OBS browser source. [Pit Wall usage](docs/pit-wall-overlay.md)
- **SteamVR Flags pilot:** opt in to a small flag panel for iRacing sessions running through SteamVR/OpenVR. [VR setup and hardware checks](docs/vr-support-assessment.md)
- **Release channel:** Velopack installer/update assets from public GitHub Releases, with a portable zip kept as a fallback.

## Install

Windows builds are published from GitHub Actions on version tags.

1. Open the latest GitHub Release.
2. Prefer the Velopack MSI installer for normal installs and upgrades.
3. Use the portable `TmrOverlay-<version>-win-x64.zip` only as a fallback or support artifact.
4. Start TmrOverlay and open the settings window from the tray icon.

## Upgrade

Velopack-installed builds check GitHub Releases once on startup and from the tray or Support tab. The current app does not auto-download or auto-restart; when an update is available, use `Install`, then use the same primary action after it changes to `Restart`, or run the latest MSI installer from the release page.

Portable zip users should close TmrOverlay, unzip the newer package into a fresh folder or replace the old app files while the app is closed, then run `TMROverlay.exe`. Settings, history, logs, diagnostics, and captures stay under `%LOCALAPPDATA%\TmrOverlay`, so switching from the portable zip to the setup installer should keep existing user data.

Current builds may be unsigned, so Windows SmartScreen can warn on first launch. See [docs/windows-release.md](docs/windows-release.md) for package contents, checksum verification, install, upgrade, rollback, signing expectations, and diagnostics handoff.

## Data And Privacy

By default, TmrOverlay stores user data outside the install folder under:

```text
%LOCALAPPDATA%\TmrOverlay
```

That app-data root contains settings, history, logs, diagnostics, forensics packages, runtime state, generated track maps, and optional captures. Updating or replacing the app does not delete this data. Startup/update cleanup only removes stale legacy installer identity folders/shortcuts; uninstalling an installed Velopack build removes this app-data root as part of uninstall cleanup.

Durable app data is protected by versioned release snapshots under `fixtures/data-contracts/`. Each future durable schema change should keep the previous released snapshot loading through current code and should add a new snapshot when the release changes the persisted contract. See [docs/data-contracts.md](docs/data-contracts.md).

Raw telemetry capture is normally opt-in. This `v1.3` development branch deliberately sets `TelemetryCapture:RawCaptureEnabled=true` and `FuelV2Overlay:Enabled=true` so Windows testing automatically preserves enhanced-capture evidence and opens the factual V2 Fuel overlay. **Before merging any PR from this branch, restore both settings to `false`**; releases must continue to require the Support checkbox or an explicit configuration override, and retain V1 Fuel as the default. The enabled V2 overlay remains factual-only: it has no lower-half strategy, pit request, or fuel-add advice. In Test and Practice it can show a temporary Model Readiness matrix for exact car/layout evidence and hides that matrix once the factual collection goals are complete; it is not strategy permission. A narrowly verified grid/pit fallback may show only current/max Fuel State when the session-declared non-spectator driver exactly matches the raw camera but progress focus is absent. Normal diagnostics are compact summaries and logs; diagnostics bundles intentionally exclude raw `telemetry.bin` and source `.ibt` files. Fuel V2 calibration capture writes compact, source-qualified session sidecars under `fuel-v2-capture/`; format-7 retains stationary-service observations plus two-sample-confirmed local pit-entry/stall/exit route checkpoints, session-declared pit-location/pit-speed provenance, and requested tire shape with actual total/side/axle/corner counters when exposed. It records a shared cumulative/low-water refill signal and distinguishes a genuine request mutation from iRacing's normal post-service request clear. It never uses team-wide pit state or invents a pit-stall ordinal. Exact tire history can say an outcome was observed; service timing remains unadvised until a later qualified learner has a separately verified execution-rule source and comparable component-shape evidence. Selected derived facts are promoted separately into `history/user/fuel-v2/`. Fuel V2 history is grouped by exact car + exact track layout and explicit session family; clean Offline Testing is a separate quality-gated `test` family that is practice-like but never relabeled as race. Race length and fuel-cap/BoP facts stay contextual for the future live selector. Version-1 mixed connection records are retained as diagnostic-only legacy evidence. `FuelV2History:UseForStrategy` remains inactive in this branch, so V1 fuel strategy does not consume any Fuel V2 history.

The Test/Practice matrix is collection guidance, not strategy permission: it checks a stopped pit route, small/large measured fills, fuel-only and fuel-with-tires samples, plus exact `1 tire`/front/rear/left/right/four-tire service outcomes. A continuous no-stall pit-lane pass is retained as optional travel calibration and never keeps the matrix visible. Raw requests and `DCRuleSet` stay stored provenance rather than user-facing readiness cells.

Streamlabs widget URLs and other private local settings are redacted from diagnostics bundles.

Shared app defaults live in `shared/tmr-overlay-contract.json`, with the file shape documented by `shared/tmr-overlay-contract.schema.json`. Native Windows, browser review, and localhost use that contract for durable settings defaults, stream-chat defaults, and Design V2 color tokens; localhost routes receive the resolved V2 tokens from the Windows renderer instead of reading local files directly. User-local Windows theme overrides can still live in `overlay-theme.json` under the app settings root and are applied after the shared contract.

## Build From Source

Requirements:

- Windows
- .NET 8 SDK or Visual Studio 2022 with .NET desktop development tools
- iRacing installed/running for real telemetry

Build and test:

```powershell
dotnet restore .\tmrOverlay.sln
dotnet build .\tmrOverlay.sln --configuration Release --no-restore
dotnet test .\tmrOverlay.sln --configuration Release --no-build
```

Run the app from Visual Studio, with `dotnet run`, or by double-clicking [TmrOverlay.cmd](TmrOverlay.cmd) after a build.

```powershell
dotnet run --project .\src\TmrOverlay.App\TmrOverlay.App.csproj
```

## Development Notes

The Windows app is the production runtime:

- `src/TmrOverlay.App/` contains the WinForms app, tray shell, overlays, telemetry collector, diagnostics, release update service, and localhost server.
- `src/TmrOverlay.Core/` contains platform-neutral settings, overlay metadata, live telemetry models, history models, post-race analysis models, and fuel logic.
- `tests/TmrOverlay.App.Tests/` contains xUnit tests for non-UI behavior.
- `.github/workflows/windows-dotnet.yml` is the Windows CI and release-packaging gate.

Terminology going forward:

- **Browser** means the local review UI you open directly in a browser, such as `/review/app` or `/review/overlays/<overlay-id>`.
- **Localhost** means the OBS source URL a user can add to OBS, such as `/overlays/<overlay-id>`.
- **Native** means the Windows application and Windows overlay windows.

The browser review server is the preferred non-Windows overlay development loop:

- `npm run review:browser` serves fixture-backed browser review URLs from the same assets used by localhost pages.
- Review routes are available under `/review/app`, `/review/settings/general`, `/review/overlays/<overlay-id>`, and `/overlays/<overlay-id>`. The developer-only Overlay Bridge workbench is separately available at `/review/bridge/workbench`; it contains synthetic offline fixture evidence only and is neither a localhost/OBS route nor a live relay/client. A separate, browser-only local simulation starts at `/review/bridge/local/workbench`: open its receiver and producer links in two local browser documents, then publish a sanitized fixture. It uses `BroadcastChannel` only, has no persistence or app/Core integration, and displays expected Core decisions rather than executing them.
- `tools/TmrOverlay.OverlayBridgeWorkbench` is a separate, Core-backed local developer tool: it binds only to `127.0.0.1`, serves synthetic producer/receiver pages, and invokes the virtual-circuit, ephemeral-mTLS, frame/decode, admission, and composition seams. It is not part of the app, browser-review server, localhost/OBS routes, release solution, or production transport. Run its `--self-test` before manually opening the two pages; its tool README records the strict no-telemetry/no-secret/no-Oracle boundary.
- Asset changes are read from source and trigger browser reloads through lightweight polling.
- This validates browser layout, JavaScript behavior, and localhost parity; Windows CI or a real Windows run still owns native focus, topmost, click-through, and iRacing SDK behavior.

The macOS harness is deprecated secondary scaffolding:

- `local-mac/TmrOverlayMac/` mirrors enough app shape to iterate on native-shell ideas with mock telemetry.
- Its source is tracked so existing secondary coverage can keep moving, but it is not a V1 release or parity gate.
- Browser-review screenshots are produced with `npm run screenshots:browser-review` and uploaded by CI under `browser-review-screenshots`.
- Localhost route screenshots, including supported OBS route aliases, are produced separately with `npm run screenshots:localhost` and uploaded by CI under `localhost-screenshots`.
- Legacy tracked review screenshots still live under `mocks/`, but they are not a release parity gate. Use `--profile legacy-mock-slices` or `--profile legacy-contact-sheets` only when deliberately auditing those retired mock assets.
- Windows-rendered screenshots are generated by CI from real WinForms forms and uploaded under `windows-overlay-screenshots`; installer menu screenshots are uploaded under `windows-installer-screenshots`. CI also publishes a `windows-screenshots` bundle with both sets for side-by-side collection. For local Windows collection, pass an MSI path as the second argument to `tools/TmrOverlay.WindowsScreenshots` to write installer screenshots under the same output folder's `installer/` subfolder.
- Pull-request runs upload a short-lived `tmroverlay-pr-<number>-v<version>-r<run>-a<attempt>-<sha>-installer` artifact containing the MSI created by the Velopack dry run, alongside the portable test-build artifact. It is for manual tester installation only; it is not a GitHub Release asset or an in-app updater channel.
- Code changes that add or materially change overlays, settings tabs/regions, preview modes, browser routes, localhost routes, or native renderer paths must update the screenshot generator and `tools/validate_overlay_screenshots.py` coverage expectations in the same pass.

Useful local validation:

```bash
npm run test:browser
npm run test:bridge # focused browser-to-browser synthetic fixture simulation
npm run test:localhost
npm run test:evidence-contract # separate semantic evidence/provenance lane
npm run test:browser:install # first run only, when Playwright's Chromium cache is missing
npm run screenshots:browser-review
python3 tools/validate_overlay_screenshots.py --profile browser-review-ci --root artifacts/browser-review-screenshots
npm run screenshots:localhost
python3 tools/validate_overlay_screenshots.py --profile localhost-ci --root artifacts/localhost-screenshots
git diff --check
python3 skills/tmr-overlay-validation/scripts/check-csharp-member-duplicates.py
python3 tools/validate_overlay_screenshots.py --profile app-static
python3 tools/validate_overlay_screenshots.py --profile release-tutorial --root docs/assets
```

For a combined local browser-review plus localhost capture, use `npm run screenshots:all` and validate it with `--profile browser-localhost-ci`. For legacy mock cleanup, run `python3 tools/validate_overlay_screenshots.py --profile legacy-mock-slices` or `--profile legacy-contact-sheets`; failures there should be handled as retirement/audit work, not browser/localhost/Windows parity failures.

On Windows, also run the full .NET restore/build/test gate before relying on local changes. On non-Windows machines, the C# scanner is only a fallback; CI must still prove the real WinForms build.

## Localhost OBS Sources

The localhost overlay server is enabled by default for local OBS/capture workflows. It listens on the configured local port and serves overlay pages such as:

- `/overlays/standings`
- `/overlays/relative`
- `/overlays/fuel-calculator`
- `/overlays/track-map`
- `/overlays/stream-chat`
- `/overlays/garage-cover`

The localhost pages consume normalized app snapshots from localhost. They do not talk to iRacing directly. Overlay Bridge, a future trusted peer/client data-sharing boundary, is intentionally separate from these local OBS routes.

For local design and functionality review without Windows/iRacing, run:

```bash
npm run review:browser
```

Then open `http://127.0.0.1:5177/review/app` for the full app validator, `http://127.0.0.1:5177/review/installer` for the browser MSI installer review, or `http://127.0.0.1:5177/review` for the route index. The browser installer review intentionally mirrors the current Velopack/MSI constraints; real Windows installer screenshots remain the authority for exact installer chrome.

## Diagnostics

The settings Support tab and tray menu can create diagnostics bundles under:

```text
%LOCALAPPDATA%\TmrOverlay\diagnostics
```

Bundles include app/storage metadata, telemetry state, evidence-quality warnings, latest-capture evidence summaries, release update state, localhost request state, IBT analysis settings/status, track-map inventory plus current-track lookup evidence, live telemetry synthesis, performance snapshots, recent logs/events, runtime state, settings, latest capture metadata and compact sidecars, recent history summaries, Fuel V2 calibration sidecars and learned-history summaries/aggregates when present, and advanced collection artifacts when present.

When Enhanced iRacing Telemetry Capture is enabled, the app creates an initial overlay forensics package for the finished raw capture under:

```text
%LOCALAPPDATA%\TmrOverlay\forensics\<capture-id>
```

That package indexes the explicit capture and related compact sidecars, including Fuel V2 calibration sidecars, for follow-up replay analysis, starter package status, OBS/localhost readiness, and evidence-gap files. Offline enrichment can add active production model samples, overlay semantic manifests, and renderer screenshots. Diagnostics bundles may reference this evidence, but raw telemetry and forensics artifacts stay outside the diagnostics bundle by default. The app will not create this package unless enhanced telemetry capture produced a raw capture.

For local replay import checks, `tools/TmrOverlay.RawCaptureReplayExport` writes a compact `import-summary.json` and optional bounded `decoded-samples.jsonl` from an explicit raw capture. It is a developer/evidence tool only; it does not copy raw `telemetry.bin` or full private session YAML into the output.

If the Settings UI is frozen and a bundle cannot be created, collect `%LOCALAPPDATA%\TmrOverlay\logs` and the latest `%LOCALAPPDATA%\TmrOverlay\captures` folder from the diagnostic patch build.

Performance diagnostics are always on and write periodic JSONL snapshots under:

```text
%LOCALAPPDATA%\TmrOverlay\logs\performance
```

Those snapshots include telemetry throughput, iRacing network/system values, overlay refresh timings, timer cadence and late-tick summaries, lifecycle visibility/fade states, overlay window/input-intercept state, settings save/apply queue metrics, skipped unchanged-sequence updates, paint samples, localhost activity, process memory, GDI/USER handle counts, and GC counts. Diagnostics bundles also include `metadata/ui-freeze-watch.json` for focused Settings/Flags freeze triage, `metadata/live-telemetry-synthesis.json` for current focus/session/field-coverage, flags-model, and local-overlay context decisions, `metadata/flags.json` for the current Flags display contract, `metadata/stream-chat.json` for provider/connection state, `metadata/window-z-order.json` for foreground-window history and desktop HWND topmost/z-order state, `metadata/browser-overlays.json` for the localhost route catalog, `metadata/shared-settings-contract.json` plus the shared contract/schema files for settings-token parity triage, `live-overlays/manifest.json`, optional live-window overlay crops when enabled, and `metadata/installer-cleanup.json` for stale legacy shortcut/package cleanup triage.

## Documentation

- [docs/windows-release.md](docs/windows-release.md) - release assets, install, update, rollback, signing, and diagnostics.
- [docs/v1-release-readiness.md](docs/v1-release-readiness.md) - first-pass V1 teammate release scope, validation, and handoff checklist.
- [docs/update-strategy.md](docs/update-strategy.md) - Velopack release-channel plan and follow-up work.
- [docs/overlay-logic.md](docs/overlay-logic.md) - index of overlay behavior notes.
- [docs/overlay-behavior-reference.md](docs/overlay-behavior-reference.md) - plain-English behavior reference for each overlay.
- [docs/overlay-flow-diagrams.md](docs/overlay-flow-diagrams.md) - Mermaid flow diagrams for overlay decision paths.
- [docs/capture-format.md](docs/capture-format.md) - raw capture file format.
- [docs/data-contracts.md](docs/data-contracts.md) - durable settings/history/map/capture contract snapshots and migration rules.
- [docs/history-data-evolution.md](docs/history-data-evolution.md) - durable user-history compatibility rules.
- [docs/repo-surface.md](docs/repo-surface.md) - what belongs in source, docs, validation artifacts, runtime data, and release packages.
- [VERSION.md](VERSION.md) - milestone history and current branch release summary.

## Roadmap

Near-term work is focused on validating the release channel and preparing V1.x foundations:

- validate installed Velopack updates from public GitHub Releases
- use the diagnostics to measure overlay lifecycle, settings-driven form recreation, and timer efficiency before changing refresh behavior
- harden replay tooling for raw captures, including semantic import validation, replay-window evidence, compact sample export, and native/browser/localhost screenshot provenance
- continue hardening radar, relative, standings, track map, and gap behavior with large multiclass sessions
- add future analysis and broadcast overlays such as a compact Timing Tower after the core app is stable
