# Overlay header and footer design

Use headers for context that describes the whole view. Use footers for compact details about the driver or strategy the view is following. Keep each item optional and tie it to the same reference and session as the overlay body.

## What other overlays show

- iOverlay's Standings example includes session and lap progress, track, and projected post-pit position. Class bands carry entries, strength of field, and class best lap. Relative shows time and temperatures above the table, with last and best laps below. The map puts relevant position details on the track map itself. [Standings](https://ioverlay.app/landing/img/standings.png) · [Relative](https://ioverlay.app/landing/img/relative.png) · [Track Map](https://ioverlay.app/landing/img/trackmap.png)
- Racelab's Relative example groups incidents and temperatures above the table and displays race progress and fuel beneath it. Its Standings example uses a smaller clock header. [Relative widgets](https://racelab.app/img/home/overlays/relative-widgets.webp) · [Standings](https://racelab.app/img/home/overlays/standings.webp)
- SIMRacingApps documents lap progress, entrant count, and strength of field in its Standings header. iOverlay's Pit Helper uses the top band for pit speed and the bottom band for status badges. [SIMRacingApps guide](https://simracingapps.com/docs/documentation/SIMRacingApps%20-%20Quick%20Start%20Guide/SIMRacingApps%20-%20Quick%20Start%20Guide.pdf#page=14) · [iOverlay release notes](https://www.ioverlay.app/release-notes?build=59&page=1)
- Berk Overlays' demo gallery shows race and clock context, an incident count and limit, and lap and time progress above Standings. Its class bands carry separate lap progress, class pace, strength of field, and car counts. Relative keeps a compact header, with recent lap times in driver rows. A separate Lap Time Log summarizes best and average pace with the clean-lap count. [Berk Standings](https://berkoverlays.com/overlays#ov-standings) · [Relative](https://berkoverlays.com/overlays#ov-relative) · [Lap Time Log](https://berkoverlays.com/overlays#ov-laptimelog)
- Berk's Fuel Calculator puts lap progress and projected exit position above fuel information and the stint count below. Pit Helper gives the current box state the top band, then shows fuel and tyre progress, limiter, pit speed, and approaching traffic. Broadcast has separate modules for a camera-car lower third, a timing tower, and a bottom ticker. [Berk Fuel Calculator](https://berkoverlays.com/overlays#ov-fuel) · [Pit Helper](https://berkoverlays.com/overlays#ov-pithelper) · [Broadcast overlays](https://berkoverlays.com/overlays#lib-broadcast)

## First additions

| Overlay and location | Item | Evidence and availability |
| --- | --- | --- |
| Standings header | Lap progress | During Race, use the verified overall leader's completed laps to show the current field lap. Append a total only for a confirmed lap limit. In Practice and Qualifying, use the valid focused car's current lap when the simulator has published it. Skip unavailable or pre-start values. |
| Relative footer | Focused car's last and best laps | Use the normalized live timing row for the same `CarIdx` as Relative's focus. Show whichever verified times are available. When watching another car, the footer follows that car. The replay starts with the qualifying-derived grid, so the footer waits for current live timing instead of showing prior qualifying lap times. |

Both additions belong in the overlay's existing Header or Footer section and default off. The bridge exposes semantic item keys, displayed values, and source information on the overlay model. Copy the same normalized item into native rendering and the localhost/OBS source so tests can verify the source and display independently. [Settings layout](settings-overlay-logic.md) · [Live Debug Link](live-debug-link.md)

Track temperatures, field strength, and entrant counts are useful candidates once their scope and duplication with existing overlay content are settled. Pit loss, rejoin position, and projected lap totals need validated models and explicit estimate labels. Keep those out of the initial display.

Class pace would fit a class band once we can publish the sample count and explain which laps qualify. A broadcast driver strip can give viewers the watched driver's position, lap times, and gaps in one place. That keeps viewer context independent of the driving overlay's footprint. Pit Service can reserve its top band for the verified stop state, with countdowns added once the underlying service timing is validated.

Test these items with the four-hour AI Race, the online Race through the first scored lap, and focus changes in Practice. Verify requested settings, exact displayed values, known versus unavailable lap limits, lack of stale data, and independent native and browser rendering. The first renderer comparison can use compact synthetic fixtures which preserve the observed shapes and state transitions. [Live telemetry regression plan](live-telemetry-regression-plan.md)


## SDK-backed options

Standings, Relative, Fuel, Gap to Leader, Session Weather, and Pit Service offer the same opt-in settings for their eligible session types. Radar, Flags, and Stream Chat have no configurable header or footer items. Standings can keep either selected band visible while its table waits for rows. The other overlays retain their existing availability requirements, including local-car context for Fuel and Pit Service, Race for Gap to Leader, and shared traffic for Relative in Open Qualify.

| Setting area | Options and sources |
|---|---|
| Session | Session type and track name from current session YAML, time remaining from the SDK clock, scheduled race length from `SessionLaps` and `SessionTime`, and reported laps remaining from `SessionLapsRemainEx` for lap-limited races. |
| Track and weather | SDK track wetness or sky conditions, air and track temperature, reported precipitation, wind speed and compass direction, and the session YAML track-usage label. |
| Clocks | Simulator time of day from `SessionTimeOfDay` and the host's local clock. Both follow the Windows time format. |
| Footer | Focused car's last and best laps, up to three SDK lap times observed during the current session, SDK session fastest from `ResultsFastestLap.FastestTime`, valid live local delta from `LapDeltaToSessionBestLap`, and focused-entry incidents from local team telemetry or `ResultsPositions.Incidents`. |

The simulator rain value represents reported precipitation. Strength of field and estimated remaining laps require separate modeling or a verified source. Existing fuel projections and class-divider settings remain in their respective overlay controls. iOverlay's public pages document the categories and show examples of the configurable bands without publishing its complete settings matrix. [iOverlay overlays](https://ioverlay.app/) · [iOverlay 2.0 release notes](https://www.ioverlay.app/release-notes?build=59&page=1)

iRacing 2027 Season 1 expanded per-car arrays and changed session YAML encoding. The latest captures publish the session fastest and incident entries, and the existing raw schema already records `SessionTimeOfDay`, weather, lap timing, and race-length signals. The app now projects the time-of-day field through live ingestion and replay using the same optional decoder. The raw file format is unchanged. Header and footer display values retain their source labels in the localhost display model and LAN bridge. [iRacing release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) · [SDK availability corpus](../fixtures/telemetry-analysis/sdk-field-availability-corpus.json)
