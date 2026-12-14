# Pit Wall overlay

Open **Pit Wall** from its tab in Settings or from the Windows tray menu. The Settings tab also copies the workspace URL. You can also visit `http://localhost:8765/overlays/pit-wall` on the Windows computer. Use the localhost port shown by your app if it differs from the default. Move the browser window to your second screen. The page reads the same normalized race state as the other browser overlays.

- **Watched car** defaults to the team or player car when that identity is available. Use **Pin car** to follow a different entry. The pin stays separate from the simulator camera and resets with the session. **Pinned class**, **Overall**, and **Nearby in order** filter the timing table. Nearby uses positions in the race order as its reference.
- **Pit service** shows current local observed pit state, requested service, and available repair timers. Fuel and pit requests require a fresh local driver or pit context for the pinned car. A spectator or an unrelated pin still receives the timing rows their client sees.
- **Race status** uses the same public flag labels as the Flags overlay. Driver
  penalties stay with the applicable car, and internal start controls stay in
  the raw diagnostics.
- **Observed events** records changes seen by the open page. It can show pit entry and exit, active service, changes in the reported driver label, and session flag changes. The first observed pit exit supplies the elapsed-time baseline for the watched car. Timing outages interrupt that observation window, and session changes or a new pin clear the event list.
- **OBS browser source** can use `http://localhost:8765/overlays/pit-wall?view=obs` at 1280 × 720. Use `&car=<CarIdx>` to preselect an observed car by its simulator index. The passive view omits controls and shows overall timing.

## Evidence and limits

Run `npm run review:browser` and open `/review/overlays/pit-wall?preview=race` for the synthetic multiclass example. Add `&fixture=spectator` or `&fixture=delayed` to see reduced telemetry, or open the page without a query for the disconnected state. The shared screenshot generator captures these states for browser review and the passive localhost layout.

The [workspace proposal](pit-wall-workspace-proposal.md) describes later work on crew plan editing, shared strategy and qualified team data. This first surface uses local telemetry and remains read-only. The app's native Windows overlays and the Team Bridge have their existing ownership. Use [LAN Telemetry Debugging](live-debug-link.md) to capture evidence when comparing a drive or driver handoff. A recent browser event is an observation of a change between samples, so its timestamp can differ from the exact instant the simulator changed state.

The 2027 Season 1 release now logs all cars by default and changes the default session string to UTF-8 with YAML quoting. Pit Wall consumes the app's existing normalized variable-length timing rows, driver names and established pit-service signals. The overlay adds no SDK field, parser, or capture format. The tracked 72-slot fixture remains evidence for variable-length arrays. A fresh Windows endurance capture can verify actual field coverage and names under the new simulator defaults. [iRacing Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) · [TmrOverlay capture corpus](../fixtures/telemetry-analysis/README.md)
