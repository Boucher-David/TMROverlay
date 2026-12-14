# Pit Wall overlay

The Windows collector opens **Pit Wall** in the default browser on startup. Double-click the tray icon or choose **Open Pit Wall** to reopen it. You can also visit `http://localhost:8765/overlays/pit-wall` on the Windows computer. Use the localhost port shown by your app if it differs from the default. Move the browser window to your second screen. The page reads the same normalized race state as the other browser overlays.

- **Watched car** defaults to the team or player car when that identity is available. Use **Pin car** to follow a different entry. The pin stays separate from the simulator camera and resets with the session. **Pinned class**, **Overall**, and **Nearby in order** filter the timing table. Nearby uses positions in the race order as its reference.
- **Pit service** shows current local observed pit state, requested service, and available repair timers. Fuel and pit requests require a fresh local driver or pit context for the pinned car. A spectator or an unrelated pin still receives the timing rows their client sees.
- **Race status** uses the same public flag labels as the Flags overlay. Driver
  penalties stay with the applicable car, and internal start controls stay in
  the raw diagnostics.
- **Observed events** records changes seen by the open page. It can show pit entry and exit, active service, changes in the reported driver label, and session flag changes. The first observed pit exit supplies the elapsed-time baseline for the watched car. Timing outages interrupt that observation window, and session changes or a new pin clear the event list.
- **OBS browser source** can use `http://localhost:8765/overlays/pit-wall?view=obs` at 1280 × 720. Use `&car=<CarIdx>` to preselect an observed car by its simulator index. The passive view omits controls and shows overall timing.

## Layout and setup

Select **Timing**, **Race analysis**, **Track maps**, **Competitor strategy**, or **Blank** from Layout.
Choose **Edit layout** to add a panel, then use its Move and Resize controls.
Drag either control with a mouse, or focus it and use the arrow keys. Save a
named layout for the local browser. The narrow layout stacks the same panels.

Available panels include Standings, Relative, Gap to Leader, Track Map, Rings,
Rows, Session / Weather, Fuel Calculator, Fuel V2 Strategy, Pit Service,
Inputs, Radar, and Flags. The timing, watched car, pit summary, and observed
events sections can also be moved or removed. Camera-focused panels follow the
simulator's camera. Watched-car and pit summary continue to follow the pin.
Fuel and driver-only panels report when their required source is unavailable.

**Competitor strategy** shows observed stint laps, class position and gap, and pit visits across the field. Choose a competitor to inspect lap pace, pit travel and stall time, and any timing gaps. The history follows the entry across camera changes. [Competitor strategy evidence](pit-wall-opponent-strategy.md)

**Setup** on the Windows browser saves the unit system and controls raw
telemetry recording and LAN debugging. **Legacy Desktop Workspace** in the
tray opens the compatibility interface for Windows settings and desktop
overlays. Starting Pit Wall does not instantiate that workspace.

With LAN debugging enabled, the bridge captures the exact models served to Pit
Wall and browser reports with panel visibility, dimensions, errors, and render
timing. [LAN evidence and performance metrics](live-debug-link.md)

The workspace requests its active panel models together from the same telemetry
snapshot. Browser review can also compose production replay models under
`fixture=production-model-replay`, with per-panel files under
`overlays/<panel-id>/models.jsonl`. The screenshot generator accepts
`--pit-wall-replay <directory> --frame <index>` to capture the Timing,
Race analysis, and Track maps layouts from a saved frame. Use
`TmrOverlay.OverlayModelReplay --pit-wall-panels gap-to-leader,track-map,track-rings,track-rows,session-weather,fuel-calculator,fuel-strategy,relative,flags`
with the normal capture and sample-plan arguments to produce those files.

## Evidence and limits

Run `npm run review:browser` and open `/review/overlays/pit-wall?preview=race` for the synthetic multiclass example. Add `&fixture=spectator` or `&fixture=delayed` to see reduced telemetry, or open the page without a query for the disconnected state. The shared screenshot generator captures these states for browser review and the passive localhost layout.

The [workspace proposal](pit-wall-workspace-proposal.md) describes later work on crew plan editing, shared strategy and qualified team data. Race timing and strategy are read-only. Setup controls the local collector. Team Bridge retains its separate ownership. Use [LAN Telemetry Debugging](live-debug-link.md) to capture evidence when comparing a drive or driver handoff. A recent browser event is an observation of a change between samples, so its timestamp can differ from the exact instant the simulator changed state.

The 2027 Season 1 release now logs all cars by default and changes the default session string to UTF-8 with YAML quoting. Pit Wall consumes the app's existing normalized variable-length timing rows, driver names and established pit-service signals. The overlay adds no SDK field, parser, or capture format. The tracked 72-slot fixture remains evidence for variable-length arrays. A fresh Windows endurance capture can verify actual field coverage and names under the new simulator defaults. [iRacing Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) · [TmrOverlay capture corpus](../fixtures/telemetry-analysis/README.md)
