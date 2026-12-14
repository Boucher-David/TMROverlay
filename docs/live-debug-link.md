# Live debugging from Windows to the Mac

## Open the Windows app directly

In the Windows app, open **Settings → Support → LAN Telemetry Debugging** and check **Enable**. TmrOverlay shows its LAN address and arms Enhanced iRacing Telemetry Capture. Click **Copy** and open the copied URL on the Mac. The URL includes a temporary access token. Keep it private and use it on a trusted home network because HTTP carries the evidence in plaintext. Windows may require a firewall allowance for the app on your private network.

The page shows the latest complete raw iRacing frame, normalized telemetry, all browser/OBS overlay display models, and performance, capture, and native window diagnostics. Raw data appears once the app starts writing frames. The status line reports both SDK ticks so you can see when the raw and interpreted views are from different frames. Settings previews are labeled as synthetic, and non-finite SDK numbers such as `NaN` remain visible in the interpreted JSON. Sharing ends when unchecked or when the app exits. Enhanced capture follows its normal Support setting and finishes an active recording normally.

The Diagnostics panel shows the 64 most recent recorded overlay failures, including native paint and refresh errors, display-model errors, and logged warnings with exceptions from individual overlays. Each record gives the overlay, operation, time, and exception type. Detailed exception messages and stack traces stay in the Windows app log.

For Car Radar, the browser display model includes the interpreted nearby cars, side warnings, and faster-class cue. The Design V2 Windows window also reports its most recent Radar draw under `diagnostics.windows.overlays[].radarPaint`, with the captured SDK tick and session-info update, local and focused car indices, the markers and warning graphics drawn, and the effective opacity, scale, and DPI. The paint timestamp and telemetry sequence identify the draw even when the live model has advanced. Window visibility and click-through remain explicit in the enclosing diagnostic. The recorder saves this evidence with the raw capture without requiring screenshots.

When LAN sharing is enabled, the bridge records the last 64 Settings input events and a 500 ms UI thread heartbeat. The trace timestamps the sidebar click, tab rebuild, Settings activation changes, and subsequent clicks delivered to app windows. It records the app window or control type that received the message. It collects app mouse button events while Settings is visible and carries no typed text. The authenticated `GET /api/settings-input` endpoint reads this trace independently of `/api/live`, so it can return the last completed step while the Windows UI thread is blocked. Compare it with the window diagnostics for click-through, topmost order, painted height, render status, and fade target.

Native V2 window diagnostics record the model’s telemetry sequence, source, and build time alongside its actual visibility, opacity, and applied region height. Header-only Standings records its expected scaled height. The audit uses the same native observation for geometry and hit-testing. With older snapshots that lack native model provenance, it reports an unpaired browser/native state as insufficient evidence.

When LAN debugging is enabled in Pit Wall Setup, `/api/live` includes `pitWallWorkspaces` alongside the raw SDK frame, normalized telemetry, and standalone overlay models. The `served` entry contains the actual dashboard and panel models delivered to that browser, keyed by panel ID so Track Map, Rings, and Rows remain distinct. It records the model generation time, telemetry sequence, simulator tick, and any panel model failures. The latest browser report records the visible panels, bounds after scaling, display pixel ratio, pinned car, timing scope, and browser errors. Use the generation times to correlate a panel report with its delivered batch.

Each browser report aggregates render counts, mean and peak render duration, and model-fetch time over roughly two seconds. Chromium long-task counts and durations appear when the browser exposes them. Render duration measures JavaScript and synchronous fitting. The existing collector metrics measure Windows application CPU, memory, model generation, and post-session work. The authenticated LAN page exposes both sets and lists the models served to Pit Wall by browser and panel.

Diagnostics also shows TmrOverlay CPU over the measured sample window, working set, managed memory, Windows GDI and USER handles, and per-overlay refresh, paint, timer, and browser display-model metrics. The SteamVR flag worker reports its own CPU and heartbeat timing while active. Per-overlay timings are elapsed milliseconds. Process CPU is reported both against one logical processor and against the logical processors available to the process. A value over 100% of one processor means multiple logical processors did work during the sample. The app and worker measurements cover those processes; browser, OBS, iRacing, and compositor resources are measured on their own processes.

Compare the same replay or drive at the same settings with overlays off, then turn them on one at a time. Use the process CPU change and recent per-overlay p95 timings together. The `lan_debug.snapshot` timer measures the feed build itself, including model building and JSON serialization. Performance snapshots are reused for two seconds to limit diagnostics overhead. The `activeOperations` list gives the start time and capture ID of work still in progress, including raw capture synthesis, the wait for iRacing to exit, IBT analysis, track-map generation, and the diagnostics and forensics packages. Completed phases retain their elapsed timings in Metrics. Compare these phases with the process CPU sample windows. Leave the observer running after disconnect until finalization finishes and the process CPU settles. The local performance log can provide a baseline with the LAN page closed.

For terminal inspection, use the displayed address with `GET /api/live` and send the copied URL's fragment as the `Authorization: Bearer` header. `GET /api/raw/telemetry.bin` accepts byte ranges and ends at the last complete frame available when the request started. Check the `X-Tmr-Capture-Id` response header before appending a resumed download to local data. The same `/api/raw/` prefix serves `capture-manifest.json`, `telemetry-schema.json`, `latest-session.yaml`, and `session-info/session-<number>.yaml`. The recorder downloads the per-update YAML as it mirrors frames so an older session's metadata remains available after the active capture changes. A replay can use the frame's `SessionNum` to select the matching entry in saved YAML when the active-session pointer is stale. Exact scoring and roster data still depend on the relevant YAML version.

To watch the Windows link from the Mac terminal, run the command below and paste the full URL at the hidden prompt. It prints both SDK ticks, the selected raw fields, interpreted values, each overlay's status, latest error, and app CPU once a second. Add `--once` for one sample or `--field FuelLevel --field 'CarIdxLapDistPct[0]'` to choose raw fields.

```sh
python3 tools/analysis/live_debug_link.py watch --lan
```

## Record the Settings link on the Mac

Run the collector from the repository and paste the full Windows Settings link at the hidden prompt. It saves a timestamped folder under the Git-ignored `artifacts/live-debug` directory with the live interpreted and overlay responses, complete raw frames and session info, and the available post-session artifacts for captures observed during the recording. It polls the Settings trace independently and writes `settings-input.jsonl`.

```sh
python3 tools/analysis/record_lan.py --seconds 1800
```

Keep the collector running through iRacing exit to pick up deferred results. With the Settings link still enabled, the collector can also retrieve finished captures on their own. The capture ID is in the recording manifest.

```sh
python3 tools/analysis/record_lan.py --results-only --capture-id capture-20261213-194508-289
```

The authenticated `GET /api/results` route lists available artifacts by capture ID. `GET /api/results/{captureId}/{artifactId}` downloads one indexed JSON artifact. Finished results remain reachable while the app's capture retention keeps the session on Windows, even when a new session starts. The index can include session history, post-race analysis, telemetry synthesis, model and overlay diagnostics, Fuel V2 evidence, IBT summaries, the track-map generation outcome and geometry, and wet/dry decision evidence. Which artifacts appear depends on capture settings, completed analysis, and available data. The artifact status distinguishes a completed pass from work deferred while iRacing is still running. Access uses the same local Settings token as the live feed.

On restart, TmrOverlay uses saved capture summaries to restore missing app history and analysis and verifies the capture and layout before reloading a saved track map. Reopening the same retained capture does not add another history sample. Track-map geometry from an IBT can appear in the results for inspection even when the map result says it did not meet runtime quality. Check the result and the geometry's layout, confidence, and provenance before concluding the overlay can use it.

For tire strategy, the live response carries both `live.tireCrossover` and the decision handed to the Pit Wall renderer. The audit includes the SDK tick and session-info update at which the decision was evaluated, selected comparator laps, the reported surface, and any stop comparison. Use those identifiers to align with raw telemetry. The post-session report carries changes in assessments, including cases where the evidence only supported watching.

## Optional sender and receiver recording

Run `tools/analysis/live_debug_link.py` on both machines with Python 3 to keep evidence files on the Mac. The Windows side samples TmrOverlay's localhost diagnostic snapshot and any requested display models. The Mac stores the latest sample and two rotating JSONL files under `~/tmr-live-debug`. Keep the link on your trusted home LAN. The shared token controls writes, and HTTP sends the evidence in plaintext. Snapshots can contain driver and session details.

## Live telemetry

On the Mac, generate a token and keep it private. Use the same token at both prompts.

```sh
python3 -c 'import secrets; print(secrets.token_urlsafe(32))'
python3 tools/analysis/live_debug_link.py receive --bind MAC_LAN_IP
```

On Windows, start TmrOverlay and run this from the repository. You can also copy the single script to Windows and substitute its path in the command. Replace `MAC_LAN_IP` with the Mac's address. Leave the sender running while you drive.

```powershell
py -3 .\tools\analysis\live_debug_link.py send --receiver http://MAC_LAN_IP:8766 --overlay standings --overlay relative
```

The sender samples up to twice per second by default. `--source-port` selects a custom TmrOverlay localhost port. `--token-file` accepts a private token file for unattended starts. `--once` sends a single connectivity check. The sample stores any source connection error and includes the live snapshot's own `sequence`, `isConnected`, and `lastUpdatedAtUtc`. The display models come from separate HTTP requests and have their own generation timestamps. Use these timestamps when correlating a symptom across files.

## Raw iRacing telemetry alongside the overlay

Enable **Enhanced iRacing Telemetry Capture** in the Windows app's Support tab and pass the capture root to the sender. The example uses the default installed-app location. For a custom or repository-local storage root, use the capture folder shown by TmrOverlay.

```powershell
py -3 .\tools\analysis\live_debug_link.py send --receiver http://MAC_LAN_IP:8766 --raw-root "$env:LOCALAPPDATA\TmrOverlay\captures" --overlay standings --overlay relative
```

The sender follows the current capture and new captures while running. It mirrors the raw SDK frame bytes, telemetry schema, capture manifest, and session YAML into `~/tmr-live-debug/captures/<capture-id>/`. It sends complete frames as the app flushes them to disk and resumes from the Mac's current file size after a temporary disconnect. Completed captures already present when the sender starts stay on Windows. Mac copies persist until you remove them and can be used with the existing [raw replay tools](capture-format.md) once complete. Raw data includes session YAML and keeps the Windows capture's storage footprint on the Mac.

In a second Mac terminal, watch raw fields, the overlay's normalized sample and display status together.

```sh
python3 tools/analysis/live_debug_link.py watch
python3 tools/analysis/live_debug_link.py watch --field FuelLevel --field 'CarIdxLapDistPct[0]'
```

Each line includes the raw and interpreted SDK ticks and timestamps. The two feeds can advance independently. Match the ticks in the saved evidence to compare the exact same frame. The display model requests are sampled independently and have separate generation timestamps in `latest.json` and the journal.

## Windows pixels

For the Windows run, enable live crop diagnostics when launching the app. Quit the tray process first so the restarted process reads the setting.

```powershell
$env:TMR_LiveOverlayWindowDiagnostics__CaptureScreenshots = 'true'
# Start TmrOverlay from this PowerShell session.
```

Close Settings while reproducing the issue so Windows can take a desktop crop. On the Mac, choose the overlay on the LAN telemetry page and click **Load latest crop**. The page shows the capture time and whether the image came from the desktop or the native form. Capture follows the app's normal diagnostic cadence, so the crop can predate the latest telemetry.

To keep a copy with a recording, export a diagnostics ZIP from Support and send its live crop PNGs and manifest to the Mac receiver.

```powershell
py -3 .\tools\analysis\live_debug_link.py send-crops --receiver http://MAC_LAN_IP:8766 C:\path\to\diagnostics.zip
```

Open `~/tmr-live-debug/windows-crops.zip` on the Mac. Use `screenshotCapturedAtUtc` in `live-overlays/manifest.json` to find nearby telemetry in the journal. The manifest records the Windows screenshot kind and freshness. A `screen` image is a crop from the rendered desktop. It can include iRacing or another window visible inside the crop bounds. A `form-render-fallback` image helps diagnose the native renderer. Use screen crops to judge compositing, opacity, clipping, and occlusion. Each upload replaces the Mac's previous crop ZIP.
