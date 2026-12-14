# Track Map Overlay Logic

Implementation files:

- `src/TmrOverlay.App/Overlays/TrackMap/TrackMapOverlayDefinition.cs`
- `src/TmrOverlay.App/Overlays/TrackMap/TrackMapForm.cs`
- `src/TmrOverlay.App/Overlays/TrackMap/TrackMapOverlayViewModel.cs` selects the active map type and handles freshness.
- `src/TmrOverlay.App/Overlays/TrackMap/TrackMapLapGroupsRenderModel.cs` builds the Rings and Rows drawing payloads.
- `src/TmrOverlay.App/Overlays/TrackMap/TrackMapNativeRenderer.cs` draws the model in the Windows overlay.
- `src/TmrOverlay.Core/Telemetry/Live/LiveTrackMapLapGroups.cs` determines leader-relative lap groups and pit-road membership.
- `src/TmrOverlay.App/TrackMaps/TrackMapStore.cs`
- `src/TmrOverlay.App/TrackMaps/IbtTrackMapBuilder.cs`
- `src/TmrOverlay.Core/TrackMaps/TrackMapModels.cs`

The Track Map overlay is a transparent map-only surface. **Track** mode draws the stored/generated track geometry when a map is available and uses a simple circle otherwise. The circle fallback still shows live car position telemetry. Its model and screenshot evidence label the geometry as fallback.

## Rings and Rows

The **Map type** selector offers **Track**, **Rings**, and **Rows**. The stored `track-map.mode` option is optional and defaults to Track. Map fill and sector boundaries apply to Track. All three modes keep the same window size policy and localhost/OBS route.

Rings and Rows use the same normalized timing model. The focus car sets the class and its scored class leader anchors the lap groups. The lead lap includes cars less than one complete lap behind, even when the leader has just crossed start/finish and a following car has yet to cross. Cars one lap down go on the second row or arc. Cars two or more laps down are counted, and the summary identifies the watched car if it belongs to that group. Track distance places markers within each group. The dots use the same class
colors, focus styling, and scoring position labels as Track mode. The lap-group
labels and pit strip identify each section; the class and reference leader
remain available in diagnostic data. Practice and Qualifying use a single on-track group. A missing focus or missing leader progress produces a waiting label on a fresh feed, and stale or disconnected frames hide the layout.

The live store detects transient mismatches between completed laps and lap distance. Cars with discontinuous or unresolved progress leave the groups while the feed settles. Pit-road membership comes from live per-car evidence and is counted independently of lap placement, so pit count can remain available while the lap groups wait. The strip displays a count or a waiting state. No within-pit positions are used.

Native Windows and localhost/OBS consume the same Track Map drawing payload. Alternate modes publish `renderModel.mapKind` as `rings` or `rows`, geometry and text in the shared render model, and the resolved group and coverage details in `trackMap.lapGroups`. The old `circle` map kind remains a Track fallback. This change reads existing live fields. The December schema added array capacity and pace-start signals, and the new modes can use normalized car identities across the complete field without depending on a fixed SDK slot count or the new pace-start fields. [Design](radial-track-map-proposal.md) · [iRacing 2027 Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-)

Live car dots are placed by valid live `LapDistPct` only when the timing row is explicitly marked as having spatial progress, so the map only plots cars with usable position telemetry. Practice, qualifying, and other open-session timing markers do not depend on race `HasTakenGrid` state; race non-focus markers still require the row to have taken the grid so pre-grid timing arrays do not draw starting-grid dots. The Track Map does not invent positions for missing live rows and does not use proximity/relative rows as a completeness signal. When session scoring data is available, marker labels and class colors prefer `LiveTelemetrySnapshot.Models.Scoring` for the matching `CarIdx`; live timing still supplies the lap-distance position. This keeps rendered dots in their real plotted location without compressing standings order when iRacing is only transmitting a partial car set.

The focused car can show its current scoring-backed position inside the dot. Marker fill is always class-owned, including the player/team focused car; focus is carried by marker radius, label, and focus metadata instead of replacing class color with cyan. Missing or invalid class color falls back to neutral white so it is not confused with another class's actual hex code. An explicitly spectated non-player focus car keeps the class color and position evidence from timing/scoring rows instead of being recolored as the local player. Other plotted timing rows with valid lap-distance progress are drawn as smaller class-colored dots. If a generated map exists, dots are interpolated along that map's `racingLine`; otherwise the same progress values are projected onto the circle fallback. Native and localhost renderers share the same render model and smooth marker progress between telemetry samples so dots move around the map without visible quarter-second stepping.

The track outline itself is always drawn at full opacity. The Track Map opacity setting is treated as map-fill opacity only: it changes the dark interior fill of the generated layout or circle fallback without dimming the line, pit lane, marker dots, sector highlights, or position label. This keeps the track readable when users want a lighter or darker internal map area.

Track-map sector status is part of live model v2 through `LiveTelemetrySnapshot.Models.TrackMap`. The normal map remains a continuous white line. When the focused/local driver completes a personal-best sector split for the session, only that sector segment is overpainted green. When the completed lap is a session-best lap, all sectors are overpainted purple; a personal-best lap with live session-best delta proving it is not the session best uses green. The full-lap highlight is intentionally temporary: after the next lap's first sector boundary is completed, the remaining map returns to white and only the current sector status remains highlighted.

Live sector timing accepts valid focused/local `LapDistPct` even when `LapCompleted`/`CarIdxLapCompleted` is unavailable or `-1`. A clean start/finish wrap is treated as a synthetic lap increment, so crossing the line can still seed the next sector run. Large discontinuities, such as active-reset jumps to a later point on the track, are not scored across the skipped distance; if the new progress is near a known sector boundary, the tracker seeds from that boundary and begins timing the following sector.

Track maps are not generated by the overlay itself. The overlay reads app-owned derived map documents through `TrackMapStore`. User-generated maps live under:

```text
%LOCALAPPDATA%\TmrOverlay\track-maps\user
```

Bundled maps, when present, are read from `Assets/TrackMaps` in the app output and are eligible even when IBT generation is disabled. User-generated maps are eligible only while the Track Map setting `track-map.build-from-telemetry` is enabled; otherwise the runtime path uses bundled maps first and falls back to the circle placeholder.

## Penalty badges

Enable **Penalty badges** in Track Map → Content for Track, Rings, or Rows. The badge sits beside the matched car marker and the car marker keeps its existing fill and focus styling. The map shows `R` for Meatball, `B` for Black flag, `X` for Disqualified, and `!` for Warning. The web map exposes the full label in the badge tooltip. Existing map rules for class selection, grouped markers, pit counts, and waiting states determine which cars have a dot that can carry a badge.

Badges use the same current per-car flag projection as the Standings and Relative penalty columns. The web model carries the car index, source, selected flag, raw bit field, and badge bounds for diagnostics. [Per-car race control](overlay-logic.md#per-car-race-control)

## Estimated pit rejoin

In Track mode, a blue outlined diamond shows where a fuel-only stop would put
the local car relative to the traffic currently drawn on the map. A blue
strip shows the spread when several comparable measured stops produce a
range. Both the generated track and the circle fallback use the same
normalized progress. At the scoring line, the strip wraps with the track.

The forecast uses the distance to the next measured pit entry, observed travel
to and from the stall, observed refuel timing, the fuel requested in iRacing,
and the tank room expected at the stall. It uses recent measured local pace
as a reference for traffic movement. Cars at different speeds can land
differently around the marker, especially across classes. The map model
includes the selected and estimated delivered liters, time to the exit, pace,
source, and optional spread. LAN Telemetry Debugging carries those values
with the Track Map model.

The marker requires fresh local driving, pits confirmed open, an active
fuel-only request, compatible tank evidence, and a qualified stopped route
paired with measured fuel service. The route must match the car, layout,
build, raw rules value, stall and pit-speed context. Completed matching
current-session stops and imported history both qualify. Matching imported
history loads in the background so a cold lookup keeps refresh responsive.
The marker is withheld when those facts are missing or conditions include yellow/restart,
active service, selected tires or repair work. The simulation's raw rule
label supplies provenance. Measured stop timing supplies the forecast.

## Generation

After a successful IBT analysis, `TelemetryCaptureHostedService` can ask `IbtTrackMapBuilder` to derive a map from the selected `.ibt` file. User IBT generation is enabled by default through the `track-map.build-from-telemetry` setting, which is surfaced in Support/Diagnostics with other automatic capture behaviors. Fresh installs use bundled app map JSON when available and otherwise keep the circle fallback until local generation produces a map. Locally generated user maps are read by the native overlay and localhost route only while that setting remains enabled. The settings UI explains that derived map geometry is generated locally from the user's telemetry-generated IBT files and stored on the user's machine. Source `.ibt` files are not copied into TMR storage by default.

The builder:

- reads `Lat`, `Lon`, `LapDistPct`, optional `LapDist`, lap number, speed, and pit-road state from the IBT payload;
- uses complete positive-numbered on-track laps only;
- falls back from invalid `LapCompleted` values to valid started-lap `Lap` values when grouping IBT samples;
- ignores pit-road and near-stationary racing-line samples;
- projects latitude/longitude to local meter coordinates;
- bins samples by `LapDistPct` and stores median `x/y` points;
- stores pit lane as a separate open geometry when enough pit-road samples exist;
- records confidence and quality metrics for complete laps, missing bins, closure, length delta, and repeatability;
- writes schema-v2 sector metadata from `SplitTimeInfo.Sectors` so renderers can map live model-v2 sector highlights onto generated geometry.

Generation is skipped when a complete map already exists for the normalized track/layout identity. A runtime-complete map means the document schema is supported, the generation version is current, confidence is at least `Medium`, and the generated racing line has enough points for its bin count. Runtime readers accept schema v1 maps for geometry compatibility, but newly generated and bundled map documents use schema v2 and include sector metadata. Better maps can still replace weaker maps; for example, a later `High` confidence map can replace a complete `Medium` map.

Track identity is layout-aware: the map key includes `TrackID` when present, normalized track name, normalized config/layout name, track length, and track version. This avoids treating alternate layouts as the same map when session info provides enough identity.

Diagnostics bundles include `metadata/track-maps.json`, a compact inventory of readable and invalid bundled/user map documents plus a current-track lookup summary when a live or latest-capture track identity is available. The lookup records the normalized map key, whether user maps were eligible under the Track Map setting, expected user/bundled file paths, the selected map source when one exists, and a fallback reason such as `no_matching_runtime_map`. Screenshot manifests also expose `mapKind` and `mapFallback` evidence for circle fallback screenshots. This gives support evidence to separate a real map-rendering issue from an expected circle fallback when the current track identity has no matching bundled or user-generated map.

## Localhost

The localhost route for Track Map is:

```text
http://localhost:8765/overlays/track-map
```

The route is listed in the Track Map settings tab and does not depend on the native overlay being visible. The localhost page uses the same map-only shape as native V2: transparent page, generated map or circle fallback, full-opacity track outline, map-fill opacity from settings, model-v2 sector highlights, focused-car position text inside the dot, smoothed live dots, and the same wrap-aware marker progress smoothing. It fetches `/api/overlay-model/track-map` on a 100 ms interval; that payload includes the shared `TrackMapRenderModel` primitives and markers used by both native V2 and localhost. The older `/api/track-map` route remains available for diagnostics and map/settings lookup, but localhost no longer owns separate track-map geometry logic.

## Bundled Map Assets

`tools/TmrOverlay.TrackMapGenerator` is the batch path for turning the ignored `captures/IBT` corpus into derived JSON maps for `src/TmrOverlay.App/Assets/TrackMaps`. It writes derived geometry plus schema-v2 sector metadata; raw `.ibt` files stay ignored and must not be committed.

## Windows Validation

Track-map generation needs Windows/iRacing validation because the production app uses `irsdkSharp` and iRacing's own IBT telemetry writer. On a Windows machine with the .NET 8 SDK:

```powershell
dotnet restore .\tmrOverlay.sln
dotnet build .\tmrOverlay.sln --configuration Release --no-restore
```

For an isolated manual run:

```powershell
$env:TMR_Storage__AppDataRoot = "$env:TEMP\TmrOverlay-map-validate"
$env:TMR_TelemetryCapture__RawCaptureEnabled = "true"
$env:TMR_IbtAnalysis__Enabled = "true"
$env:TMR_IbtAnalysis__TelemetryLoggingEnabled = "true"
dotnet run --project .\src\TmrOverlay.App\TmrOverlay.App.csproj --configuration Release
```

In the settings window, open Support and leave `Build local maps from IBT telemetry` checked in the diagnostics/capture controls. Run iRacing long enough to record at least two complete clean laps for a usable map, preferably five or more for high confidence, then stop the session and let iRacing finish writing the `.ibt` file. The generated map should appear under:

```text
%TEMP%\TmrOverlay-map-validate\track-maps\user
```

Useful evidence to report back:

- the generated map JSON file name and its `quality` block;
- the matching `track_map_generated`, `track_map_generation_rejected`, or `track_map_generation_skipped` event from `logs/events/*.jsonl`;
- the capture's `ibt-analysis/status.json`;
- whether `http://localhost:8765/overlays/track-map` shows a real track shape or the circle fallback.

To test bundled-map generation without launching the app:

```powershell
dotnet run --project .\tools\TmrOverlay.TrackMapGenerator\TmrOverlay.TrackMapGenerator.csproj -- --source "$env:USERPROFILE\Documents\iRacing\telemetry" --output .\src\TmrOverlay.App\Assets\TrackMaps --min-confidence Medium --dry-run
```

Remove `--dry-run` only after reviewing the confidence output and expected asset count.

The `Build local maps from IBT telemetry` checkbox does not scan existing telemetry by itself. It controls future automatic post-session generation and whether user-generated maps are eligible at runtime. Use `tools/TmrOverlay.TrackMapGenerator` for direct bundled-asset generation and QA against an existing telemetry folder.
