# Pit Wall workspace proposal

Research reviewed 2026-12-13. This proposal develops the read-only engineer workspace already planned for v2.0. Start with a browser-review prototype for one endurance team car. Give the engineer or off-stint driver one screen for class position, traffic, the current stint, and what the team has requested or observed at the next stop. Use the prototype and Windows captures to decide which parts are ready to ship. [Engineer workspace roadmap](model-v2-future-branches.md#v20---layout-profiles-and-engineer-workspace) · [Pit crew and engineer notes](model-v2-future-branches.md#pit-crew--engineer-overlay)

## What other pit walls do

| Reference | Publicly documented workflow | What to bring to TmrOverlay |
| --- | --- | --- |
| iRacing Team Racing and Spotting | Off-stint teammates can spot or take the crew-chief role. The simulator also provides spectated car and lap views, team radio, and a crew-chief pit black box. Radio and pit changes are part of iRacing’s existing workflow. [Team Racing](https://support.iracing.com/support/solutions/articles/31000173707-team-racing) · [Spotting](https://support.iracing.com/support/solutions/articles/31000162971-spotting) | Help the engineer decide what to say over team radio. Keep the watched car and the team’s entry distinct when the operator looks at another competitor. |
| Enduro Manager | Pre-race stint planning leads into a live race plan. Its Race View combines relative or standings views with stop and stint history. Its separate team-fuel view shows the monitored teammate’s fuel. [Enduro Manager](https://enduromanager.com/) | Make the team car a fixed reference and keep the latest stops easy to compare with the current stint. Start with observed stop evidence and add qualified strategy later. |
| RaceLab and iOverlay | RaceLab groups off-track events, incidents, overtakes, and stops into an event view tied to replay. iOverlay documents driver-facing track, relative, multiclass traffic, and pit-lane views, along with team fuel sharing. [RaceLab iRacing overlays](https://racelab.app/iracing/) · [iOverlay iRacing overlays](https://www.ioverlay.app/) | Treat event history and short-horizon traffic as separate questions. Reuse proven timing and map modules for the operator view while each driver overlay keeps its own presentation rules. |
| Le Mans Live Timing Pro | The organizer's spectator dashboard combines class-filtered timing, a live map, flags, neutralisations, and a timeline. [24 Hours of Le Mans](https://www.24h-lemans.com/en/news/2026-24-hours-of-le-mans-enjoy-the-race-even-more-thanks-to-live-timing-pro-60702) | Make **My class**, **Overall**, and **Near my car** easy to switch. Show a small set of race events with their time and keep race-wide events distinguishable from team-car events. |
| RaceWatch and McLaren | RaceWatch documents synchronized timing, GPS, telemetry, race-control messages, weather, media, and role-oriented displays. McLaren describes a real division between race engineers, operations, and the people coordinating the pit crew. [RaceWatch](https://www.catapult.com/solutions/racewatch) · [McLaren pit-wall roles](https://www.mclaren.com/racing/formula-1/2026/who-sits-on-mclarens-pit-wall/) | Use one race clock and a common state model. Give engineers a stop-preparation view and spotters a traffic view that can also be used by one off-stint teammate. |

Our separate Lemons Pitwall project provides a race-day precedent. The stint plan and actual driver, pit, and fuel records have separate lifecycles. Starting or advancing an actual stint requires confirmation, even when a planned target has elapsed. Its engineer review also found that two separately calculated stop countdowns and stale timing can yield inconsistent advice. Keep a single Core-owned estimate and show its evidence wherever it appears. See `lemons-pitwall/README.md` under **What is saved locally** and `lemons-pitwall/docs/pitwall-engineer-review.md`.

## First screen

Open **Pit Wall** from the app menu and place it on a second monitor. On session entry, select a team car from the available local directory or an approved Team Bridge context. The pin stays on the team entry while camera and timing-table focus change. **Overview** serves a crew member working alone. Selecting **Traffic** expands relative and map context. The app remembers the selected view for the open workspace.

```text
PIT WALL    Race session · 01:14:20 remaining    Green    Live · Windows
Team car #46 · P3 in GT3 · Lap 71               Camera focus #21

MY CLASS [Overall] [Near my car]                TEAM CAR
Pos   Car  Class gap   Last lap   Pit state      Driver   Stint elapsed   Fuel
 2    #12     +8.4 s     1:48.2   On track       Current and planned next driver
 3    #46    +10.6 s     1:49.0   On track       Source and age for fuel and pit facts
 4    #07    +12.0 s     1:48.9   Pit lane
                                                NEXT STOP
TRACK MAP OR RELATIVE                            Crew plan       Observed request
Team car and covered traffic                     Fuel, tyres, swap, repair when known

RECENT EVENTS   01:12:44 · Lap 69 · #46 Pit entry · observed by local timing
```

The values above are synthetic. Keep these distinctions visible in the first screen.

- **Race strip** shows phase, lap or clock, flags, coverage, and last update. A timed race shows race time separately from any qualified estimate of team-car laps remaining. Use a reserved text status for waiting, replay, finished, or delayed.
- **Timing and traffic** show class position, same-class gap, last lap, and observed pit state from the local field. A map can show known positions using existing track assets. When geometry or progress is unavailable, keep the timing table usable and explain the missing map. Text labels and icons carry class and flag meaning alongside colour.
- **Team car** shows confirmed driver or a neutral `Team car` label, actual stint elapsed, and eligible fuel facts. Show the next driver as a crew plan until matching evidence or crew confirmation records the swap. Resolve any displayed driver name from trusted local session evidence or explicit crew confirmation.
- **Next stop** separates a session-local crew plan from observed simulator requests and observed work. Use `Planned`, `Requested`, `In service`, and `Observed` only when those states have evidence. A tyre or repair request can appear with confirmation pending. A pit-lane passage or a slow lap alone leaves work and duration unknown. Show a qualified range from existing Fuel logic when eligible. Present the source, age, and limiting assumption beside that value.
- **Recent events** starts with confirmed team pit entry, pit exit, and driver changes, plus race flag changes when available. Label each event with race time or lap and its evidence source. Keep the timeline readable during reconnect without replaying old alerts. An explicit **Return to live** action anchors navigation in recorded review.

The operator can pin the car, switch the timing scope, view the event history, and enter or correct a local plan or note. One teammate can cover timing and stop preparation. On a staffed team, the spotter can leave Traffic open while the engineer watches the stop facts. The existing iRacing controls remain the place where the driver or authorised crew chief applies pit changes. Shared editing, strategy recommendations, and simulator control each need a separate product decision.

## Configurable panels

Pit Wall is the primary interface for the Windows collector. Its configurable
panels cover detailed race timing, maps, weather, and strategy. Let the operator choose the panels, drag them into place, resize
them, and save named layouts. Give each panel a useful minimum size and let its
content adapt to the space. A narrow map or clock still needs legible markers
and numbers. A wide fuel panel can show the full stint table. Use an edit mode
with size and position controls so the live display stays easy to operate.

| Panel | What it offers |
| --- | --- |
| Gap to Leader | Same-class comparison, selected cars, lap traces, and race events |
| Track Map | The generated track or circle fallback, Rings, or Rows. Each map instance can choose its layout so an operator can compare views side by side. |
| Session / Weather | Time and lap limits, conditions, and trends from the same session model |
| Fuel Calculator | A compact view of burn, range, required fuel, and confidence |
| Fuel V2 Strategy | Detailed stints, stop windows, expected refuel, and the assumptions behind each option |
| Competitor strategy (proposed) | Observed race and pit history, with stop timing and fuel scenarios as evidence supports them. [Competitor strategy analysis](pit-wall-opponent-strategy.md) |

Use the workspace pin as the default reference. The app should use the same
race clock and model evidence for all visible panels. A fuel panel follows the
pinned car's available fuel source, including a qualified history estimate when
available, and shows the source and age. Multiple views of the same map or
strategy should reuse the underlying data for that frame.

Start with a manual Endurance layout and a blank layout. Save workspace
placement and panel options with the profile. Validate resizing, narrow
viewports, saved-layout reload, and switching from driver to spectator. Test
the same saved layouts against the live bridge and capture replay. Once the
workspace can represent the existing analysis views and their saved options,
decide which ones to retire as individual overlays.

Browser startup skips creation of the legacy desktop workspace. Retirement of
the compatibility workspace requires moving the remaining overlay-specific
preferences, support, and update workflows to the browser. Keep the collector,
history, replay, Windows tray, and existing shared rendering models as the
foundation of the application.

## Data and ownership

| Panel | Reuse now | Evidence to collect or qualify |
| --- | --- | --- |
| Race, field, traffic | `LiveTelemetrySnapshot.Models` for Session, Timing, Relative, Scoring, Weather, Coverage, Track Map and map assets. Keep the team pin separate from the local driver and camera focus. Make Traffic and Overview explicit choices. | Verify one off-car team session, one generic spectator session and one race with partial `CarIdx*` coverage. The local spectator flag describes a session role, while the actual spotting action still needs separate evidence. Preserve partial fields and nullable gaps. The 72-slot capture proves array capacity only. [Live race models](../src/TmrOverlay.Core/Telemetry/Live/LiveRaceModels.cs) · [Existing capture corpus](../fixtures/telemetry-analysis/README.md) |
| Team-car and stop facts | Existing in-car `FuelPit` and `PitService` models, or a current, resolved Active Team Car group for an allowed out-of-car viewer. Use the available receiver-clock provenance and reuse qualified Fuel calculations. | Capture both sides of a real driver swap and stop, including pit entry, stall, requests, actual fuel increase, and repair/tire evidence where present. Team strategy, remote driver labels, and full opponent field need their own evidence and approval. [Bridge composition](../src/TmrOverlay.Core/OverlayBridge/OverlayBridgeActiveTeamCarComposition.cs) · [Fuel V2 evidence](fuel-calculator-v2.md) |
| Events and crew plan | Start from normalized session and race-event facts. Add a bounded, session-scoped event history and local plan input as workspace state. Put transition, source, and de-duplication policies in the model layer so the renderer can display one answer. | Prove that discontinuous timing, reconnects, camera changes, and missing flags produce truthful gaps. Keep synthetic events and crew notes labelled. Plan persistence or collaboration can use a separate versioned user-data contract if added. [Overlay evidence contracts](overlay-evidence-contract-testing.md) · [Durable data contracts](data-contracts.md) |

Resolve remote facts as one capability group. Confirmed fresh direct in-car data takes precedence. The viewer’s local timing can still supply the race panels when a teammate publishes only Active Team Car facts. Bridge sector cadence carries source age per group. A delay may retain a clearly marked, non-calculating last observation. A handoff, revocation, source invalidation, or expiry clears the affected values according to the Core policy. Remote-only viewers can use the team tiles with an explicit field-unavailable state. [Bridge release scope and composition](model-v2-future-branches.md#localremote-capability-composition)

Browser review serves deterministic development fixtures. LAN Telemetry Debugging collects raw and interpreted evidence on a trusted private network, with a temporary diagnostic link. A remote teammate receives the approved, bounded Active Team Car capability through protected Team Bridge pairing once its release gates pass. The Pit Wall workspace reads composed state inside the Windows app. A consumer-facing browser companion would need its own product and access design. [LAN diagnostic workflow](live-debug-link.md) · [Team Bridge release gates](model-v2-future-branches.md#remote-release-security-gates-adversarial-review-2026-07-18)

## Delivery and validation

1. **Prototype in browser review.** Build one fixed layout using shared theme and geometry. Use deterministic fixtures for a local multiclass race, a spectator with timing only, a current paired team-car group, and a handoff with delayed or unavailable fuel. Review the workflow with an off-stint teammate on a normal second-screen viewport. Record whether they can answer where the car is in class, who is driving, and what is known for the next stop in one glance.
2. **Wire the read-only Windows workspace.** Use one app entry point and a narrow model adapter over the normal local telemetry source. Prove model semantics with raw capture replays, then verify Windows window sizing and actual rendering. Add scenario assertions and screenshots with populated, waiting, partial field, and session-finished states. Record browser-review and Windows scope in the scenario contract. Existing OBS overlays retain their own routes and evidence. [Runtime replay](browser-capture-replay.md#runtime-replay-provider) · [Scenario contract](../tools/validation/overlay-scenario-contract.json)
3. **Validate with real team races.** Capture both sides of a real swap and stop using LAN diagnostics and Windows screenshots. Compare team-car identity, SDK ticks, source age, and local/remote precedence during a normal lap, on pit road, in stall, through driver handoff, and after reconnect or revoke. After Team Bridge release gates pass, run a paired Windows teammate pilot. Add compact, redacted fixture slices to the evidence corpus. [LAN capture and Windows pixels](live-debug-link.md) · [Evidence rules](overlay-evidence-contract-testing.md)
4. **Promote features as their evidence matures.** Bring qualified v1.4 Fuel V2 estimates into the stop brief after timed-race and endurance evidence passes. Bring map improvements from v1.5 as available. Use layout profiles and reusable design primitives when those roadmap pieces land. Consider plan syncing, extra remotely shared capabilities, or pit controls as separately scoped work. [Fuel V2 and Track Map roadmap](model-v2-future-branches.md#v14---fuel-calculator-v2) · [Layout profile roadmap](model-v2-future-branches.md#v20---layout-profiles-and-engineer-workspace)

The first acceptance pass should show that a camera switch leaves the team car pinned, a planned driver never advances the recorded stint, missing teammate fuel stays unavailable, and an expired or revoked source clears dependent stop estimates. Verify class timing while team-car facts are missing. Replay those transitions on Windows and correlate the displayed state with raw ticks and diagnostics before using the workspace during an endurance event.
