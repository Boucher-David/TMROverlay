# Browser Pit Wall architecture assessment

Keep C# for the Windows collector and race calculations. Keep the browser UI in HTML, CSS, and JavaScript, and add static types where Pit Wall receives telemetry models and saves layout state. Give the deployable browser UI its own source directory. These changes let someone find the code for a calculation, a panel, or a capture without tracing through the legacy Windows workspace.

## What runs today

| Layer | Where it lives | Language and role |
| --- | --- | --- |
| iRacing collection and application lifecycle | [Windows app](../src/TmrOverlay.App/) | C# on .NET 8 reads iRacing, manages the tray and updater, and serves localhost pages. The optional Windows workspace is created when opened or when the browser launch falls back. |
| Race calculations and storage | [Core](../src/TmrOverlay.Core/) | C# on portable .NET 8 owns telemetry interpretation, timing, fuel, strategy, and history. The browser consumes those results through the Windows app. |
| Browser transport and models | [Localhost](../src/TmrOverlay.App/Localhost/) and [BrowserSources](../src/TmrOverlay.App/Overlays/BrowserSources/) | C# serves the browser routes, projects live snapshots into JSON, and assembles the deployed pages. The LAN diagnostics listener has its own lifecycle and authentication. |
| Pit Wall and OBS presentation | [Browser assets](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/) | HTML, CSS, and JavaScript handle layout, panel rendering, and setup. The Windows publish copies these files as static assets. Node is needed for developer tooling. |
| Development and checks | [Browser review](../tools/browser-review/), [analysis](../tools/analysis/), and [tests](../tests/) | Node, Playwright, and Vitest exercise the browser. Python runs offline analysis and capture tooling. C# tests cover the model and Windows host. |

The Pit Wall already has dedicated layout, setup, diagnostics, and opponent strategy scripts. Those are useful boundaries to extend. The browser model factory still spans about 4,900 lines across features, and the shared browser shell spans about 2,100. Adding a field to one panel can require editing code shared by every panel. [Model factory](../src/TmrOverlay.App/Overlays/BrowserSources/BrowserOverlayModelFactory.cs), [browser shell](../src/TmrOverlay.App/Overlays/BrowserSources/Assets/scripts/overlay-shell.js)

The Mac review server imports page assembly, API fixture generation, and test data from a helper under `tests/`. The Windows runtime assembles the pages in C#. Both serve the same browser assets, so development and Windows can diverge through the surrounding routes or payloads even when the panel code matches. [Review server](../tools/browser-review/server.mjs), [test helper](../tests/browser-overlays/browserOverlayAssets.js), [production page renderer](../src/TmrOverlay.App/Overlays/BrowserSources/BrowserOverlayPageRenderer.cs)

## Language choices

- **C# for the Windows host and race logic.** The Windows integrations, SDK access, service lifecycle, and update packaging already live there. Keep calculations such as fuel, lap forecasts, and pit decisions in portable Core. Keep the browser-facing C# projections in the host so the web client receives fields it can display directly.
- **HTML, CSS, and gradual TypeScript adoption for the web UI.** Start with checked JavaScript and declared types for panel IDs, telemetry availability, model responses, and saved layouts. Typed modules can compile to the same static JavaScript as adoption grows. Define payload shapes from the C# DTOs or an owned schema, and check representative responses from both hosts. Keep the existing DOM renderer while splitting its responsibilities.
- **Node and Python for developer work.** Keep Node with browser review and browser tests, and Python with recording and offline analysis. Standalone legacy tooling has its own purpose and can be assessed independently of the languages needed to ship Pit Wall.

## Proposed ownership and order

```text
src/
  TmrOverlay.App/         Windows tray, telemetry adapters, localhost and LAN services
  TmrOverlay.Core/        Portable race calculations and data models
  TmrOverlay.Web/         Deployable browser source
    pit-wall/             Workspace, layout, setup, and competitor views
    overlays/             Reusable renderers grouped by feature
    shared/               Model client, formatters, and common styles
shared/                   Contracts consumed by multiple projects
tools/browser-review/     Local review host, replay fixtures, screenshots
tests/
  TmrOverlay.Core.Tests/  Portable model and strategy tests
  TmrOverlay.App.Tests/   Windows host, SDK translation, and package checks
  browser-overlays/       Browser behavior and layout checks
  tools/                  Offline analysis and validation checks
```

1. **Make portable tests easy to run on the Mac.** Move eligible Core-only tests out of the Windows-targeted test project into a plain `net8.0` project. Start with one telemetry-to-model test and one fuel or timing example that a newcomer can follow from input to assertion. Keep host and installation coverage on Windows. [Core project](../src/TmrOverlay.Core/TmrOverlay.Core.csproj), [Windows test project](../tests/TmrOverlay.App.Tests/TmrOverlay.App.Tests.csproj)
2. **Give browser source and review tooling clear ownership.** Move browser assets by feature and have both hosts load them from the new location. Move helpers used by both the review server and tests into review tooling. Prove that a representative fixture loads through both hosts with the same model fields, and verify the published Windows package still carries the browser assets. Preserve the installed routes, including OBS URLs, and the meanings of saved layout and capture fields.
3. **Refactor a panel through every layer.** Start with Standings. Extract its C# projection, browser renderer, and panel styles behind existing shared contracts. Put model fetch and freshness, layout, and formatters in shared browser modules. Use the same fixture to verify rows, unavailable states, sizing, and diagnostics before moving on to another panel.
4. **Finish browser setup before retiring the desktop workspace.** Inventory workflows that still go through the Windows UI, including overlay configuration, OBS setup, and support actions. Verify their browser or tray equivalents, including recovery when localhost cannot start, before removing native code or its test coverage. [Repository map](repo-surface.md), [Windows renderer plan](windows-renderer-modularization.md)

For a first contribution, follow the behavior you want to change. A new fuel calculation starts with a Core test. A value shown in a panel starts with its C# projection and browser renderer. A collection or startup bug starts in the Windows host and should have a capture, replay, or package check that exercises the affected path. [Capture and replay](capture-format.md), [browser replay](browser-capture-replay.md)
