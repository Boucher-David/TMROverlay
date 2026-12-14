# Overlay Logic Docs

These files explain the current overlay behavior in English so design changes can be proposed against readable logic instead of C#.

They should be updated whenever overlay behavior, telemetry derivation, analysis rules, visibility rules, or user-facing state transitions change.

## Overlay Logic

- [Overlay Behavior Reference](overlay-behavior-reference.md)
- [Overlay Flow Diagrams](overlay-flow-diagrams.md)
- [Status Overlay Logic](status-overlay-logic.md)
- [Settings And Overlay Manager Logic](settings-overlay-logic.md)
- [Fuel Calculator Logic](fuel-calculator-logic.md)
- [Standings Overlay Logic](standings-overlay-logic.md)
- [Relative Overlay Logic](relative-overlay-logic.md)
- [Track Map Overlay Logic](track-map-overlay-logic.md)
- [Garage Cover Overlay Logic](garage-cover-overlay-logic.md)
- [Simple Telemetry Overlays Logic](simple-telemetry-overlays-logic.md)
- [Car Radar Logic](car-radar-logic.md)
- [Gap To Leader Logic](gap-to-leader-logic.md)

## Fuel selected

Eligible overlays offer **Fuel selected** as an opt-in header and footer item. It shows the local car's `PitSvFuel` in the configured units while the SDK fuel-fill selection is set in `PitSvFlags`. A positive amount can remain in the SDK after the checkbox clears, so the item follows the selection flag. The bridge includes the source and car index with the displayed amount.

## Race clock and lap estimates

The shared time header and Session / Weather clock use the race clock when
session info identifies a timed race. The SDK's unlimited-lap sentinel and
scored laps completed are separate from a configured lap limit. The optional
**Laps remaining** header uses the SDK count for a lap-limited race. In a
timed race, it labels the projection from the overall leader's progress as
estimated. For spectators, Session / Weather uses the same overall leader
for both its projected finish lap and remaining laps. Session / Weather and
Pit Service show the SDK countdown with seconds. The display uses minutes and
seconds below one hour and includes hours for longer sessions. While a timed
race is green, Session / Weather's elapsed race time follows the same race
countdown so the pre-green grid and parade time is outside that value.

## Input State graph

The collector retains up to nine seconds of ordered throttle, brake, clutch, and ABS samples from the local car. A render or LAN request reads the same history for the current telemetry sequence. The trace uses elapsed positions on a fixed time axis and leaves breaks for missing input intervals. Windows and the browser aim for a 33 ms refresh. The browser preserves the backing canvas and both renderers reuse the static grid. Screenshot fixtures continue to support the legacy evenly spaced representation.

## Pit Wall competitor strategy

The shared live telemetry store accumulates public lap and pit observations per entry. The browser workspace shows the field and pages through the selected entry's history via the existing Pit Wall model route. A coverage gap breaks continuity. Time in a pit stall is reported separately from time on pit road, and the current display uses observed timing. Browser review, localhost, and Windows Pit Wall use the same browser renderer. [Competitor strategy behavior](pit-wall-opponent-strategy.md)

## Pit Wall tire strategy

A prominent cell above timing identifies the current tire assessment and its evidence. A verified net stop recommendation gets the strongest accent. The strategy clears with stale or unavailable session telemetry. [Tire strategy logic](wet-to-dry-crossover-proposal.md)

## Related Analysis Logic

- [Live Model Groundwork](live-model-groundwork.md)
- [Live Overlay Diagnostics](live-overlay-diagnostics.md)
- [24-Hour Live Overlay Findings](archive/live-overlay-24h-findings.md)
- [Model V2 Future Branch Notes](model-v2-future-branches.md)
- [Edge-Case Telemetry Logic](edge-case-telemetry-logic.md)
- [IBT Analysis](ibt-analysis.md)
- [Post-Race Analysis Logic](post-race-analysis-logic.md)

## Design V2 Overlay Styling

Relative, Standings, Track Map, Car Radar, and the simple Flags, Session / Weather, Pit Service, and Input / Car State overlays now consume model-v2 state directly for their promoted contracts. The production native overlays default to the Design V2 shell, with `TMR_WINDOWS_DESIGN_V2_LIVE_OVERLAYS=false` kept as an opt-out while live testing finishes. Localhost pages use the same V2 visual shell and compact telemetry-first styling so OBS/localhost matches the native overlay direction. Shared Design V2 role colors start in `shared/tmr-overlay-contract.json`; native overlays and localhost CSS read those tokens so changing a shared hex value updates the product surfaces after restart. Browser review is the local development screenshot surface, localhost screenshots validate OBS/browser-source routes, and Windows screenshots remain the native production evidence. The tracked mac harness is deprecated secondary scaffolding and is not the current parity target.

Treat overlay UI/style v2 as telemetry-first by default: standings, relative, local in-car radar/blindspot, flags, session/weather context, and timing tables should be dense, stable windows into iRacing telemetry. Normal rows should not look like confidence reports, and persistent source footers are not part of current end-user overlay chrome. Normalized source, quality, usability, freshness, and missing-reason states remain model/manifest/diagnostic evidence and can become exception UI only for stale, unavailable, modeled, or derived values, especially in analysis products like fuel strategy, non-local radar focus/multiclass interpretation, gap graphs, and a future pit crew/engineer control overlay.

Competitor overlay analysis remains the product-shape check: small purpose-built overlays, dense information, low-noise dark styling, and semantic color rather than one monolithic dashboard. Browser review is the fast local iteration loop, localhost is validated as its own route surface, and the combined local screenshot artifact can be used for side-by-side review before Windows CI produces native artifacts. The tracked mac harness remains only as deprecated secondary scaffolding for old `mocks/design-v2/` states and native-shell experiments; it is no longer treated as part of the product parity gate. Design V2 also has current/default and outrun token sets plus generated component-review artifacts for overlay shells, controls, buttons, status pills, table rows, graph chrome, localhost blocks, sidebar tabs, section panels, and settings content blocks. Windows has an additive WinForms V2 settings surface over the existing `ApplicationSettings`, `OverlaySettings`, content descriptors, localhost routes, and support workflows rather than replacing those contracts. Tracked mocks and Windows CI artifacts include cropped settings-component screenshots for tabs, buttons, inputs, content matrices, and localhost blocks, so platform drift can be reviewed at primitive scale.

Race-data overlays opt into a shared live-telemetry fade through `OverlayAvailabilityEvaluator`. When the app is disconnected, not collecting, or the latest normalized live snapshot is stale, those overlays fade out instead of retaining stale race state on screen. Native overlays, simple telemetry view models, Garage Cover detection, and localhost routes now use the same connected/collecting/fresh terminology where practical. Status and Stream Chat are not treated as race-data overlays for this policy. Garage Cover is localhost-only and renders only when the overlay is enabled and fresh telemetry reports the Garage screen as visible.

Native overlay visibility also honors descriptor-level context requirements before a managed window is shown. The persisted **Visible** setting is always the outermost authority: settings preview can relax data gates for an enabled overlay, but can never show a disabled one. Most race overlays can render against any fresh telemetry focus. Radar and Inputs are local-player in-car surfaces for V1, while V1 Fuel Calculator and Pit Service require the local player to be the current focus and to be in an active in-car or pit context. The gated factual Fuel V2 presenter alone may show a current Fuel State while a known progress-only focus gap is present, but only when current frame/session data plus usable fuel prove the raw camera is the non-spectator session-declared `DriverCarIdx`; it cannot enable strategy, burn, range, history, or pit advice. This does not promote a raw camera identity into reference, timing, spatial, or strategy data for any other overlay. When the applicable requirement is not met, the overlay remains hidden even if its Visible toggle is on; diagnostics record the requirement, availability, and reason instead of forcing the overlay visible.

The browser review server is now the primary local parity surface for browser UI and broad app-layout review. `/review/app` renders the settings shell with a full overlay validator stage, `/review/settings/general` mirrors the General tab preview surface, `/review/overlays/<overlay-id>` renders browser review pages, and `/overlays/<overlay-id>` renders localhost pages from the same assets used by the Windows localhost server. Localhost overlay pages use `/api/overlay-model/{id}` as their runtime contract and no longer bootstrap from the legacy snapshot helper. This replaces most routine mac harness work for browser layout and JavaScript behavior, but Windows remains authoritative for native overlay windows, focus/topmost/click-through behavior, iRacing SDK capture, installer/update behavior, and real WinForms screenshot artifacts.

## Maintenance Rule

When implementation changes:

1. Update the matching logic doc in the same pass.
2. Search docs, mocks, tests, skills, browser review assets, and localhost routes for old behavior names or old assumptions.
3. Regenerate screenshots when visual overlay behavior changed.
4. Run screenshot validation after regenerated artifacts are written.


## Per-car race control

Track Map badges and the Standings and Relative Penalty columns use the current frame's normalized `HistoricalTelemetrySample.AllCars[].SessionFlags` from `CarIdxSessionFlags`. Each positive result carries the matched `CarIdx`, label, and original bit field to the overlay display model. The display requires a fresh frame from the current telemetry source and session.

| SDK signal | Mask | Table label | Map symbol |
| --- | --- | --- | --- |
| Disqualify | `0x00020000` | Disqualified | `X` |
| Repair | `0x00100000` | Meatball | `R` |
| Black | `0x00010000` | Black flag | `B` |
| Furled | `0x00080000` | Warning | `!` |

When multiple recognized bits are set, the first matching row in the table determines the label. The current corpus has no verified dedicated per-car slowdown channel. A generic black flag keeps its SDK meaning, and ordinary race flags and serviceable alone leave these indicators empty. [iRacing SDK flags reference](https://sajax.github.io/irsdkdocs/telemetry/sessionflags.html)


## Active local pit service

Fuel Calculator and Pit Service share a display exception for a confirmed local stop while the camera is away from the player. iRacing can set `IsOnTrack=false` while `IsOnTrackCar`, `OnPitRoad`, `PlayerCarInPitStall`, and `PitstopActive` still confirm local service. The exception requires fresh matching player and non-spectator session identity with usable current fuel. The normalized sample preserves `IsOnTrackCar` from both the live SDK and raw replay for bridge inspection. [Fuel Calculator logic](fuel-calculator-logic.md#active-local-pit-service)
