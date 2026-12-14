# iRacing 2026 Release-Note Audit

Reviewed 2026-07-18 against the current [iRacing release-note index](https://support.iracing.com/support/solutions/31000076778), the `irsdkSharp` ingestion path, raw-capture schema, replay reader, and diagnostics contracts.

## Completed fuel-lap review — 2026-12-13

The [2027 Season 1 initial release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) document dynamic all-car logging and UTF-8 session info. The BMW M2 capture on build 2026.12.08.01 already contains the local and team lap counters, track progress, surface, and fuel level needed to measure completed laps. The measurement needs no new SDK fields or raw capture format changes.

The representative-burn slow-lap guard uses those same crossing and clock fields. It needs no new SDK flags or capture format changes.

## Selected pit fuel review — 2026-12-13

The [2027 Season 1 initial release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) detail no new pit-service fuel request channel. The tracked SDK corpus and refuel capture already contain PitSvFlags and PitSvFuel. The archived refuel retains its 30 L scalar after the SDK clears the request bit, so the interpreter uses the current bit before displaying or forwarding the amount. No raw capture format change is needed.

## Dynamic `CarIdx` arrays — local-context correction complete; broader evidence pending

Season 3 Patch 1 added the `[Misc] irsdkLogAllCars=1` option and allows the `CarIdxXXX` SDK arrays to grow with the actual entry-table size. The application must not retain the former 64-entry assumption.

- Live collection and raw replay derive their `CarIdx` loop bounds from the current SDK or captured schema across shared timing arrays.
- The raw format already retains each variable's actual `Count` in `telemetry-schema.json` and its complete buffer in `telemetry.bin`; no capture-format or durable-history version change is required.
- `LiveLocalStrategyContext` and `LiveLocalRadarContext` normalize `CarIdx` values as non-negative, without imposing a second fixed upper bound. Focus/player index 71 is covered directly; negative indexes are rejected. Diagnostics delegates its live-radar context checks to that same normalized path.
- This does not yet establish end-to-end dynamic-index history behavior: `HistoricalSessionAccumulator` still has legacy `< 64` guards in radar-calibration candidate handling. Do not claim history-wide or end-to-end high-index support until that follow-up is resolved and replayed.
- The redacted availability corpus records a real Windows Acura capture with 27 `CarIdx*` arrays of 72 slots. Replay regression coverage populates the final valid index (71).

TmrOverlay does not write the user's iRacing `app.ini`. Users who need all active-entry rows must opt into `[Misc] irsdkLogAllCars=1`; the app captures and honors whichever schema it receives.

## Follow-up evidence

The existing 72-slot capture proves schema capacity, not populated high-index opponents. Collect an `irsdkLogAllCars=1` race with more than 64 active entrants and replay it through timing, relative, standings, radar, and diagnostics before claiming end-to-end high-index live evidence.

## Overlay Bridge normalized-fuel preflight — 2026-07-18

Reviewed the current Season 3 Patch 3 / Hotfix 1 notes before promoting the Bridge projector's normalized fuel inputs. There is no new raw SDK fuel/capacity channel or Bridge-relevant telemetry schema change in those patches. Patch 3 does fix late-join team/driver lap-count reporting for driver-swap sessions; that reinforces, rather than removes, the need for session/lease provenance, immediate handoff invalidation, and real late-join/driver-swap replay coverage. Its `CamCarIdx` pace-car correction is not a projector dependency: publisher eligibility requires local confirmed in-car evidence and the projector does not use camera focus.

The 2026 Season 3 release adds series-specific regulations and changes pit/fuel behavior for some cars. The current normalized `LiveFuelPitModel` therefore promotes only capture/context-proven physical tank capacity and density (`DriverCarFuelMaxLiters`, `DriverCarFuelKgPerLiter`) plus clean-burn evidence. It deliberately leaves effective session capacity and maximum allowed fuel percentage unknown until the applicable ruleset/session fields have paired capture evidence; it must not treat the physical tank as a session restriction.

The tracked SDK availability corpus still records `FuelLevel`, `FuelLevelPct`, and `FuelUsePerHour`. The Bridge projector consumes no raw SDK frame: it reads those values only after the existing collector has normalized them into Model V2, and it publishes only a bounded completed-green-lap burn window. No capture-format, raw-capture compatibility, or durable user-data schema change is required by this promotion. Required next evidence is a real team driver-swap/late-join capture covering tank/density availability, session fuel restrictions when present, completed clean burns, pit/service, and the outgoing/incoming publisher transition.

## Overlay Bridge live-publisher slice — 2026-07-19 no-impact check

Reviewed the current release-note index and the latest Season 3 Patch 3 Hotfix 1 before committing the Bridge live-publisher/receiver slice. The hotfix addresses only an Acura NSX GT3 EVO 22 loading issue; it has no SDK, telemetry, session-data, or fuel-contract change. The recent Patch 3 correction to late-join team/driver lap counts remains relevant and is already handled conservatively: the Bridge publisher reads only normalized live models, gates output by an authenticated session/lease plus local in-car eligibility, and emits a hard handoff/source-unavailable boundary rather than trying to infer a driver swap from a raw field.

Patch 1's dynamic `CarIdx` array change remains the only relevant 2026 SDK-shape finding. The Bridge payload neither sends arrays nor chooses a `CarIdx` loop bound, so the 72-slot correction has no new Bridge wire/schema implication. Continue the existing capture/replay follow-up for populated high-index competitors; no raw-capture, durable-user-data, or Bridge fact-contract version change is required by this slice.

## Fuel V2 evidence and rules from 2026-07-17

### Pit-service rules — captured but deliberately not inferred

Season 3 describes series-specific fuel/tire-service arrangements. Format-5 Fuel V2 capture already retains `WeekendInfo.DCRuleSet` in raw session scope and immutable history. That field is useful provenance, but it is not a verified machine-readable service-order contract. The current reader therefore keeps every value as `Unknown` for sequential/parallel timing and cannot unlock tire duration, overlap, or strategy advice from it alone.

### Pace-car camera identity and factual Fuel State

[Season 3 Patch 3](https://support.iracing.com/support/solutions/articles/31000179134-2026-season-3-patch-3-release-notes-2026-07-10-04-)
notes a `CamCarIdx` correction while watching the pace car. Raw camera identity
is therefore not a general local-driver signal. The factual Fuel V2 fallback
accepts it only when fresh telemetry exactly matches the session-declared
`DriverInfo.DriverCarIdx`, that driver row explicitly says `IsSpectator=false`,
and no resolved player/focus identity conflicts. It remains a Fuel-State-only
display fallback; strategy, burn, range, history, and every other local overlay
continue to require normal local focus/progress.

## 2026 release-note disposition

| Release group | Impact | Disposition |
| --- | --- | --- |
| Season 1 initial, Patch 1, Patch 1 Hotfix | Car/track/tire/fuel physics and configuration updates | Live telemetry remains primary; exact layout identity intentionally splits renamed configurations rather than merging history. |
| Season 1 Patch 2 | Added `IncidentWarningInitialLimit` and `IncidentWarningSubsequentLimit` session values | Raw `session-info/` capture retains them. Add named parsing only with a future incident/rules surface; no Fuel V2 dependency. |
| Season 2 initial through Patch 4 Hotfix | Fuel-economy/BoP changes, pit UI, reconnect fixes | Fresh effective capacity and live clean burn outrank history; reconnect lineage/deduplication remains applicable. No published SDK schema addition requiring a V2 change. |
| Season 3 initial | Series-specific service arrangements and pit-rule changes | Preserve `DCRuleSet` only as raw provenance; no inferred timing model. |
| Season 3 Patch 1 | Dynamic all-car `CarIdx` arrays | Implemented above. |
| Season 3 Patch 2 and Patch 3 | Pit-speed/rules behaviour, multi-pace starts, driver-swap/lap-count and pace-car camera fixes, corrected GT3 telemetry values | Existing raw/session capture preserves the evidence. Patch 3 now has a narrow verified session-driver/raw-camera Fuel State fallback; camera identity alone remains untrusted. Future race-control/pit-route work should use new real captures; no named SDK field change was published. |
| Season 3 Patch 3 Hotfix 1 | Acura NSX GT3 EVO 22 loading repair | No SDK, session-data, raw-capture, or overlay-contract impact. |

## Follow-up evidence to collect

- The July 14 Acura and Mercedes Windows captures establish the 72-slot schema,
  but the Acura capture has one driver and therefore cannot prove populated
  high-index opponent rows. Collect an `irsdkLogAllCars=1` session with more
  than 64 active entrants, then replay it through timing, relative, standings,
  radar, and diagnostics.
- A current Season 3 pit-service capture that records `DCRuleSet` alongside observed stationary-service counters. It may validate a future service-rules contract, but must not be converted into timing advice by label alone.
- A multi-pace-start/late-driver-swap capture to validate the existing race-control and team-stint provenance against the fixed SDK behaviour.

The offline capture-analysis and fixture-export scripts follow the same schema-driven bound, so newly captured large fields can be inspected and turned into replay fixtures without silently dropping high-index cars.


## 2027 Season 1 initial build, December 2026

iRacing added Meatball to the stock Track Map status icons. The release notes describe the change in stock Track Map rendering. The SDK corpus already records `CarIdxSessionFlags` as a 72-slot `irBitField`, and the live collector and raw replay already populate it in normalized per-car timing rows. TMR’s opt-in indicators use the existing collector, capture format, and replay schema. The corpus has no verified dedicated per-car slowdown channel. [2027 Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) · [SDK availability corpus](../fixtures/telemetry-analysis/sdk-field-availability-corpus.md)


The 2027 Season 1 notes also describe an estimated-laps improvement in iRacing’s own Fuel Calculator. The local pit visibility fix uses the established `IsOnTrackCar`, `OnPitRoad`, `PlayerCarInPitStall`, `PitstopActive`, `PlayerCarIdx`, and `FuelLevel` fields. Live capture and replay now carry the existing `IsOnTrackCar` boolean into the normalized sample. The raw recording format and schema remain compatible. [2027 Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-)


## 2027 Season 1 Fuel V2 validation

The [initial release](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) expands supported car rules to more sessions and includes car-specific fuel changes. The local finish and pace-identity changes consume existing progress, scoring, clock, and wetness fields. They do not add to the raw schema or infer service execution from DCRuleSet. The December 13 local schema scan surfaced PaceFormUp, PaceMaintainSpeed, PaceSpeedSlowDown, and PaceStartZoneEnabled as fields outside the tracked corpus. These fields do not feed the forecasts in this change. The service benchmark still uses modeled, qualified evidence and keeps a live non-Default capture as the validation target.


The Track Map pit-rejoin estimate uses the already tracked selected-fuel
request, pit flags and open state, local pace, and measured route/service
observations. The release's wider ruleset selection and car-specific refuel
changes make build and raw rules matching necessary. The feature needs no new
SDK or persisted capture field. Recent December capture sidecars do not yet
contain a qualifying fuel-only stopped route and measured service pair.


The staged Fuel V2 spotter replay uses the existing per-car lap progress and
pit-road membership, the documented session spectator identity, and weather
and race-control context. Its local checkpoint represents a verified
same-entry driver reading. The SDK corpus and captured spotter rows support
the public progress and pit-road inputs. The upgrade adds no SDK request or
raw-capture field. The local schema scan surfaced the unrelated
`dcPowerSteering` control field, which the fuel paths do not consume.
