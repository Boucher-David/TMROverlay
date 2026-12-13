# Model V2 Future Branch Notes

This file is the durable handoff record for model-v2 app theory, telemetry-source decisions, and future product branches. Read the current-state sections first. Older roadmap sections below are preserved as planning history and should not be treated as open work unless the current-state notes still call them out.

## Current State As Of 2026-05-24

The model-v2 layer is no longer just passive evidence. Core overlays are already normalized live-model consumers across Standings, Relative, local Radar, Flags, Session / Weather, Pit Service, Input / Car State, Fuel, Gap To Leader, and Track Map. Some overlays still use adapter or compatibility slices where that keeps behavior stable, but new reusable telemetry fields should land in Core/live models first, then map into overlay view models.

Current production shape:

- Windows tray app remains the production/iRacing runtime.
- Settings is the real startup/app surface and owns overlay visibility, scale/custom size, content/header/footer options, shared font/units, localhost routes, support capture, and diagnostics.
- Browser review is the primary local development and review surface. Localhost routes are the OBS/browser-source surface, and native Windows remains the production behavior gate.
- Screenshot validation for overlay/settings changes must account for native Windows, browser review, and localhost coverage. Browser review and localhost are separate local artifacts; Windows artifacts prove real WinForms rendering and window behavior.
- The tracked mac harness is deprecated secondary scaffolding, not a V1 parity, screenshot, or release gate. Keep it buildable when deliberately touched, but do not let it drive product parity decisions.
- Supported V1-candidate overlay family includes Standings, Relative, Gap To Leader, Fuel Calculator, Session / Weather, Pit Service, Track Map, Stream Chat, Input / Car State, Car Radar, Flags, and Garage Cover, with local OBS/localhost routes where supported.
- Local-only overlays are intentionally context-gated: Radar and Inputs require local player in-car context; Fuel Calculator and Pit Service require local player focus plus in-car or pit context.
- Standings, Relative, Gap To Leader, and Track Map must remain usable in non-local focus/spectated contexts. Their data-source decisions should come from scoring/timing/focus arrays, not local-player-only scalar context.

Current evidence/tooling shape:

- Raw capture remains opt-in and writes `capture-manifest.json`, `telemetry-schema.json`, `telemetry.bin`, `latest-session.yaml`, and optional `session-info/` snapshots.
- Compact sidecars and tools are additive: `capture-synthesis.json`, `live-model-parity.json`, `live-overlay-diagnostics.json`, `ibt-analysis/*.json`, `tools/analysis/analyze_capture_assumptions.py`, and compact fixture corpora under `fixtures/telemetry-analysis/`.
- `live_model_v2_promotion_candidate` is still an evidence/review signal, not an automatic cutover trigger.

## Active Hot Start Notes

- 2026-12-13: The development branch adds the [Pit Wall overlay](pit-wall-overlay.md) and an opt-in [SteamVR Flags pilot](vr-support-assessment.md). Pit Wall uses the Windows localhost feed for read-only timing and qualified local-car data. SteamVR uses a separate renderer process and the existing normalized flag rules. Windows and headset acceptance remain release evidence for these pilots.
- 2026-12-13: Started the [Windows renderer modularization](windows-renderer-modularization.md) with Input / Car State and Settings → General. Support keeps its controls in place on status refreshes when their state is unchanged. [LAN telemetry diagnostics](live-debug-link.md) carries app and VR worker CPU samples, overlay timing, and feed-build cost for before-and-after investigation.
- 2026-12-13: Windows Support now exposes session-scoped LAN Telemetry Debugging. It arms raw capture and publishes a copyable link with live raw frames, normalized input, browser display models and app/window diagnostics. The Python link remains available for recording onto the Mac.
- 2026-12-13: Added a [LAN live debugging tool](live-debug-link.md) that samples the Windows app's existing localhost telemetry and selected display models on the Mac. It can mirror append-only raw captures and session metadata, show raw SDK fields next to interpreted samples in a terminal, and send the existing Windows crop manifest and PNGs from an explicit diagnostics export. This is a developer tool outside the teammate Overlay Bridge runtime.
- 2026-12-13: Integrated the former `v1.3` Fuel V2 branch for development and testing. The active v1.3 target is Overlay Bridge. Fuel V2 display, strategy use, and enhanced raw telemetry capture retain explicit opt-ins.
- 2026-07-14: Fuel V2 visibility hardening keeps `FocusCarIdx` null when timing/spatial progress is absent; raw camera identity is never promoted into reference, Radar, Pit Service, Inputs, or strategy context. The factual Fuel V2 exception now accepts only the observed `cam_car_progress_unavailable` identity shape and requires a current collection frame, current session info, and usable current fuel before native, localhost, or browser review may render. The persisted Visible setting is explicit outermost authority across the managed-overlay policy matrix. A Windows capture made from the older `0c1aac` installer predates this behavior and must be retested using a fresh current-SHA installer.
- 2026-07-14: Fuel-history family decision is implemented: exact car + exact track-layout scope gives clean `Offline Testing` laps their own explicitly labeled `test`/practice-like evidence family under the same accepted-lap quality gates as Practice. The normal-history selector is `race → practice → test`, `practice → test`, and `test → practice`; the selected family remains explicit and is never relabeled as race. Legacy `other` records remain diagnostic-only.
- 2026-07-14: Fuel V2 now has a thin, renderer-neutral live ingress from normalized `LiveTelemetrySnapshot` into `FuelV2ComposedSnapshot`. It consumes a published qualified completed-lap span rather than V1 aggregate fuel. The ingress deliberately chooses no target/plan/pit request or history policy. It refuses composition until both a frame and session YAML have arrived for the current collection source; known changes to exact layout, SessionID, or SubSessionID reset accepted live burn. This is a safety/observability bridge, not a V1 strategy cutover.
- 2026-07-14: Fuel production-cutover audit: Design V2 styling is already the default native shell, but Fuel V1 calculation still owns live history selection and advice. The unconditional static Fuel V2 laps-workbench interception is now disabled in product paths; a branch-only `FuelV2Overlay:Enabled=true` evidence gate presents only fresh factual capacity, accepted burn-window, range output, and explicitly modeled exact normal-history comparison through localhost/OBS and the sectioned Windows-native renderer. It may use a verified non-spectator session-driver/raw-camera match to show Fuel State while progress focus is absent, but that fallback has no other rows. It exposes no target, fuel-add, plan, or stint schedule. Restore the gate to `false` before merging and do not cut over V1 strategy until V2 owns evidence selection/hysteresis, box-to-service-to-exit route facts, lifecycle/interruption policy, a real stint scheduler, geometry/settings/evidence parity, deterministic browser-review presenter replay, and Windows validation.
- 2026-07-14: Fuel V2 now has Core-only burn-selection and pit-route foundations. Exact strategy-eligible history starts the normal-race baseline; a single live lap is only provisional without history, higher clean live windows promote immediately, and lower fuel burn remains held until a full ten clean live laps confirm it. Route fuel is three explicit segments—current-to-entry, entry-to-assigned-box, and box-to-exit—and partial/observed/invalid route evidence cannot produce checkpoint arithmetic. These contracts are not yet connected to live history selection, route collection, an overlay plan, or V1; next add lifecycle/interruption/condition boundaries and compact archive slices before scheduling or advice.
- 2026-05-11: Added `skills/tmr-overlay-hot-start/SKILL.md` so future sessions read this file and `VERSION.md` before implementation instead of relying on chat memory.
- 2026-05-11: Current telemetry investigation uses two uploaded v0.18.8 captures: AI multi-session Practice/Lone Qualify/Race at Oran Park and open player Practice at Spa, plus local four-hour and 24-hour endurance captures. Raw captures/zips stay local; compact redacted fixture corpus belongs under `fixtures/telemetry-analysis/`.
- 2026-05-11: Source-selection pass landed from the compact corpus: Standings keeps race starting grid until meaningful official race coverage appears, practice/qualifying/test still wait for valid laps, Relative only applies local garage/off-track suppression when the reference is local, and Gap/Relative timing require positive F2/estimated-time evidence instead of all-zero placeholders. The current settings UI rolls Test visibility into the Practice column even though the model can still distinguish the session kind.
- 2026-05-11: AI race class names can have blank `CarClassShortName`; the accepted grounded fallback derives names from session-info car names/paths when possible, such as common `GT3`/`GT4`/`TCR` tokens or a single-car class screen name.
- 2026-05-11: Diagnostics for UI unclickable/freeze reports point to visible topmost overlay windows with `inputTransparent=false` and `noActivate=true`; these can intercept mouse input over Settings without taking focus. Patched Settings-visible protection so managed overlays become click-through/non-topmost while Settings is open, widened the diagnostics risk metric, gated Radar settings preview by its Visible toggle, and flushed pending settings saves before app exit to reduce restart/toggle mismatch risk.
- 2026-05-12: v0.18.10 tagged after overlay z-order/input diagnostics hardening. The compact live telemetry corpus now includes 12 tracked states across AI multi-session, open-player practice, four-hour endurance, and 24-hour endurance captures, including four-hour pre-countdown/pre-grid race-start phases plus normal race-running and pit/service contexts. Remaining corpus gaps are AI race green with player focus and a degraded missing-focus state.
- 2026-05-12: Added a redacted SDK field availability corpus, now 340 fields after preserving May 2026 NASCAR and PCup schema evidence alongside local four-hour and 24-hour endurance captures. It includes SDK-declared array/storage maximums, primitive type bounds, sampled observed ranges, and identity shape counts. New telemetry-backed work should first run `tools/analysis/check_sdk_schema_against_corpus.py` against available local raw-capture schemas so newly exposed iRacing SDK fields become corpus/product-planning inputs instead of invisible drift.
- 2026-05-12: Race-start captures confirmed that active race `SessionNum` plus `SessionState` separates early pre-grid/countdown, gridding/pace, and green phases. Standings now stays on grounded starting-grid/scoring rows before green and dims rows for cars that have not taken the grid, while Relative can use observed estimated timing/lap-distance signals during race `SessionState == 3`, including tow/pit cases. Settings stays visible after Alt+Tab/focus loss and drops out of the topmost layer instead of auto-hiding; update installs preserve existing app data.
- 2026-05-13: Tire compound context should live in Core live models before overlay use. `DriverInfo.DriverTires[]` maps SDK tire-compound indices to labels such as dry/hard/wet, while `CarIdxTireCompound` exposes each transmitted car's current compound. Future Pit Service work should also mine local tire-service counters and requests, especially `LFTiresUsed`/`RFTiresUsed`/`LRTiresUsed`/`RRTiresUsed`, left/right/front/rear set counters, `TireSetsAvailable`, `PitSvTireCompound`, `PitSvLFP/RFP/LRP/RRP`, and `dpLFTireChange`/`dpRFTireChange`/`dpLRTireChange`/`dpRRTireChange`; NASCAR tire-set-limit races make these first-class Pit Service overlay context rather than only diagnostics. Treat visible tire remaining as proven only when `PlayerCarDryTireSetLimit` is positive; PCup open-practice captures had a zero dry-tire limit but non-zero available counters, so those values should stay diagnostic/service-menu evidence rather than visible remaining inventory. Display a shared remaining count rather than per-corner buckets unless future captures prove the inventory is actually split by corner, side, or axle.
- 2026-05-13: After Gap To Leader native/localhost parity work is saved, the recommended next overlay pass is Pit Service. It should use the newly normalized tire-compound model plus the SDK/service fields above to make tire set limits, selected tires, changed tires, fuel/repair state, and pit-service release context clearer without mixing read-only telemetry with command-capable pit controls.
- 2026-05-13: Pit Service first-pass parity should show fuel request as Requested/Selected only. Do not add a production Pit Service estimated/recommended fuel field yet; Fuel Calculator v2 should own a future pit-service fuel recommendation model, which Pit Service can surface later after that source exists.
- 2026-05-13: Hide Pit Service in-car setup rows for the first pass. ARB/wing-style pit-request telemetry probably exists somewhere in the SDK, but it needs a deliberate raw capture where the driver changes those values before it becomes production overlay content. The May 2026 NASCAR capture proved `dpWeightJackerLeft`/`dpWeightJackerRight`, but those are NASCAR wedge/weight-jacker pit request channels, not ARB/wing, and should stay documented evidence until a separate product pass decides whether they belong anywhere. Track this as a V1.x Pit Service v2 investigation, not as browser spoof data or unsupported native rows.
- 2026-05-14: Fuel Calculator first-pass parity should keep shared/Core fuel work to the low-risk `LiveFuelStrategyModel` contract that centralizes local-context gating, history lookup, and existing `FuelStrategyCalculator` output for native and localhost consumers. Neutral fuel facts such as Race, Remain, Laps, Target, Tank, Stints, and Stops should use data-presentation tones, not magenta/modelled warning-looking tones. Rolling measured green-lap burn can drive V1 strategy only after completed valid green-lap fuel deltas; pit-service refuel recommendations, rhythm optimization, tire-service advice, and team-stint intelligence remain Fuel Calculator V2 work.
- 2026-05-14: Stream Chat first-pass parity should keep the practical V1 enhancements only: Design V2 shell, fixed-height chat history, wrapping rows, author color, visible badges, inline Twitch emotes, native/localhost parity, and browser review replay coverage. The richer Twitch IRC/EventSub and Streamlabs API/widget analysis is parked in `docs/stream-v2.md` as a dedicated V1.x Stream Chat V2 branch/tag candidate, not as required V1 branch-complete scope.
- 2026-05-15: `fixtures/data-contracts/v0.19.0/` is now the first release snapshot for durable user-data validation. Future durable schema branches should keep the previous release snapshot loading through current code, add a new snapshot when the persisted contract changes, and update `docs/data-contracts.md` plus history/settings compatibility tests in the same pass.
- 2026-07-14: Branch-only Windows evidence pass: `src/TmrOverlay.App/appsettings.json` sets `TelemetryCapture:RawCaptureEnabled=true` so enhanced capture produces raw plus Fuel V2 sidecars during V1.3 testing, and `FuelV2Overlay:Enabled=true` so the factual V2 Fuel surface is visible without a local override. These are intentionally not product-default decisions. **Restore both settings to `false` before merging any PR from this branch.**
- 2026-05-15: The model-completeness branch makes completed `LiveTelemetrySnapshot.Models` the active overlay runtime contract for native, localhost, and browser surfaces. `LatestSample` remains collector/diagnostic/compatibility evidence, and `LiveTelemetrySnapshot.CompleteModels()` is the bridge for older or partial live snapshots before model builders/renderers run.
- 2026-05-17: v0.20.1 is tagged as the Windows/native, browser review, and localhost parity baseline. The `v1.0.0-fuel-and-release-handoff` branch became the private-team V1 candidate: keep the parity baseline stable, narrow Fuel Calculator behavior to trustworthy V1 evidence, add teammate release handoff docs, and avoid durable schema changes unless a Windows-tested compatibility issue requires them.
- 2026-05-17: Version hygiene should stay explicit. `VERSION.md` owns current branch target and branch-complete release text, `Directory.Build.props` version metadata moves only when a branch is deliberately promoted as the next product build, and annotated tags should be created only after the release commit is on `main` or explicitly designated as the release point.
- 2026-05-19: `v1.0.2-feedback` hardened teammate-reported overlay semantics, shared sizing/chrome, Gap To Leader, localhost hidden-product behavior, diagnostics, and validation gates. Capture-only follow-ups and real-run validation questions moved into the V1.0.3 planning notes.
- 2026-05-22: `v1.0.3` is tagged as the feedback-hardening, geometry parity, and testing framework redux baseline. `v1.0.4` is tagged as the reporting-only coverage and targeted test-hardening follow-up.
- 2026-05-23: `v1.1.0` is the overlay forensics replay tooling milestone. It adds explicit-capture replay/indexing tools, app-owned forensics packages under `%LOCALAPPDATA%\TmrOverlay\forensics\<capture-id>`, and capture-sweep notes from the Dallara race evidence. Next work should deepen bare-capture semantic decoding, standalone IBT import, and model/pixel evidence generation rather than treating post-session diagnostics as enough live-render proof.
- 2026-05-21: Local v1.1 replay-candidate review ranked three real-stream seeds: the GR86 Nordschleife Industriefahrten spotter-only race for race-start and spectator/local-role contracts, the April VLN four-hour endurance capture for local driving/fuel/input and multiclass long-run behavior, and the May 2 24h capture `capture-20260502-143722-571` for mid-session rejoin/no-history race behavior. The GR86 capture did not expose a new named `IsSpotting` SDK variable; spotting is proven through session-info identity, where `DriverInfo.DriverCarIdx` points at a driver row with `IsSpectator = 1`, while raw telemetry still reports `PlayerCarIdx` for that spectator row and `CamCarIdx` usually follows another race car. Do not use `IsReplayPlaying` alone to suppress live race overlays in spotting/watch contexts.
- 2026-05-24: The `v1.1.1` hardening branch is promoted to `v1.2.0` because it now includes parseable overlay scenario contracts, app-owned behavior descriptors, real-data snapshot fixtures, broad forensics validators, screenshot/manifest CI lanes, native/browser/localhost evidence expansion, and multiple overlay product fixes. Keep the branch physically named `v1.1.1` until branch cleanup or an explicit rename, but treat its release target and build metadata as v1.2.0.
- 2026-05-24: The `v1.2.1-replay-foundation-improvement` branch expands raw-capture replay from linear playback into controllable frame/session-time windows, session-type filtering, optional focus-car override, manifest/header/schema import inspection, production model replay provenance, and a standalone compact import/sample export tool. This is still raw-capture replay foundation work, not Fuel Calculator V2 product logic.
- 2026-05-24: The teammate GR86 Road Atlanta support bundle timestamped 2026-05-24 19:29:23 UTC did not contain raw replay input, but diagnostics showed update apply/restart limbo rather than a telemetry freeze or TMR overlay input interception: Settings was visible, performance timers were still ticking, `release-updates.json` was `Applying`, and `runtime-state.json` had no clean stop. v1.2.1 moves update handoff to the post-UI shutdown path, adds update-apply shutdown breadcrumbs, and adds `metadata/evidence-quality.json` `updateFlow.applyShutdown` classification so future bundles can report `update_apply_shutdown_incomplete` directly.
- 2026-05-25: The `v1.2.2-small-fixes` branch is a focused overlay-regression pass from Dallara/team feedback. It filters zero/default timing placeholders before Standings can render, makes Pit Service and Session / Weather size to rendered sections, keeps Relative fixed empty slots visibly dimmed, and refines Flags so practice/test one-to-green/start/global-yellow noise is suppressed while race-start and local actionable flag evidence still displays. It also reduces the default Flags footprint and makes native/browser/localhost flag sizing count-driven. No durable raw-capture or user-data schema change is intended.
- 2026-05-24: v1.3 Fuel Calculator V2 planning should start with the race-lap-budget quality gate. Initial raw-capture probes show finite `SessionLapsRemainEx`/`SessionLapsTotal` must beat timed metadata for fixed-lap races, timed Dallara projections can be safely one lap high until pit/slow-lap pace evidence settles, and post-checkered positive `SessionTimeRemain` must be ignored. Capture these as compact replay-window fixtures before enabling more aggressive fuel advice.
- 2026-05-26: Fuel V2 laps workbench findings from the May 2 24h rejoin capture are recorded in `docs/fuel-calculator-v2.md`. The key rule is that leader progress remains the timed-race finish authority, but a single slow leader last lap must not sharply lower Fuel-actionable race distance unless clean leader/front-pack context corroborates it. P2/P3/P4 pace can degrade or quarantine contaminated leader pace; it must not replace the leader as race-distance truth. The visible V2 Lap cell should show the projected finish-lap/race-distance value to two decimals, such as `6.04`, while Fuel math keeps using the conservative/actionable lap budget and confidence gate.
- 2026-07-13: Fuel V2 foundation completion now follows six reviewed gates before the full bottom-half `Stint N` calculation: correct accepted top-half/Core drift; add typed effective capacity and fuel checkpoints; normalize burn-bucket identity/provenance; centralize factual boundary/feasibility math; compose one immutable renderer-neutral V2 snapshot; and prove equality/isolation/boundary/live-replay behavior. The main thread completes one gate at a time, then independent review threads audit it and confirmed findings are fixed before advancing. Spreadsheet examples remain numeric controls; normalized live telemetry remains runtime authority.
- 2026-07-13: Gate 2 now has a typed effective-capacity resolver and ordered fuel-checkpoint contract. Session info retains `DriverCarMaxFuelPct` and exact-local-driver `CarClassMaxFuelPct`; matching or single-source valid caps can resolve physical tank capacity, while missing/invalid/conflicting/same-scope-observed-above-cap evidence stays explicit and blocks advice. Observed maxima reset when car, session, or capacity-rule scope changes, so unrestricted warmup fuel cannot conflict a restricted race. Checkpoints keep first-green, current, expected-at-box, service-complete, and expected-pit-exit fuel distinct, with the pit request defined against service-complete fuel and box-to-exit burn applied once afterward. Impossible subtraction stops the dependent chain and conflicted checkpoint provenance remains typed. The released v1.2.3 format-1 sidecars/history remain readable as legacy evidence; v1.3 introduces the format-2 classified-session successor without reinterpreting old null/placeholder artifacts.
- 2026-07-13: Gate 3 is complete. Last/5L/10L/Max/Min/Quali have stable typed IDs, and typed burn source, sample count, confidence/context, display eligibility, clean-baseline eligibility, and separate strategy eligibility survive the existing scalar and downstream cells. Range/Fuel To Add retain operation/source chains; Target Usage, Plan fuel-budget paths, and the current Stint Targets experiment reject untyped burns. The browser mirror uses explicit IDs, fails missing Target identity closed, and no longer infers Quali from copy or synthesizes local Max/Min extrema. Three independent reviews approved the corrected contract before Gate 4.
- 2026-07-13: Gate 4 is complete. One typed per-bucket Core owner now separates current-range boundaries from expected-at-box/service-complete feasibility and calculates fractional range, safe whole laps, the next complete-lap edge, desired/add/room/clamp/shortfall, and maximum feasible laps without display rounding. Missing, invalid, conflicted, known-zero, feasible, and unachievable evidence remain distinct; field-specific invalid checkpoint dependencies and invalid capacity fail closed. Existing Range and Pit projections consume the owner, the legacy Pit adapter retains explicit Current provenance, and an isolated browser workbench covers exact/near boundaries, missing/conflicting/invalid facts, seed-only evidence, and overflow. Three independent reviews approved after two correction passes. After Gate 6, a separate preservation audit will compare every retained top-half cell/row against its pre-gate commits before the V2 naming decision.
- 2026-07-14: Fuel V2 history format 4 retains bounded, qualified stationary-service observations separately from pit-lane windows. It records local request shape, raw service state, fuel-flow cadence, evidence failures, and raw entry/exit/delta snapshots for total, side, axle, availability, and exact four-corner tire counters where the SDK exposes them. A shared classifier preserves confirmed, request-only, mismatched, and ambiguous outcomes, so one-corner, front/rear, left/right, four-tire, and unusual selections are not collapsed into a generic tire-set change. Repair, request-changing, or interrupted windows remain unsuitable for tire timing. It does not infer fuel/tire overlap rules or aggregate any service duration/rate into advice. Format-3 classified summaries remain readable but cannot prove executed tire shape; format-2 remains selectable for burn history; format-1 remains legacy-unclassified. The next strategy phase must first prove service-rule and request-shape comparability before surfacing time or tire recommendations.
- 2026-07-14: Format 5 now preserves public `WeekendInfo.DCRuleSet` in Fuel V2's raw session scope and immutable summaries. The Pit Service history reader selects confirmed exact tire outcomes only for the active exact car/layout, Race→Practice family, requested corner shape, and same raw rule identity. `DCRuleSet` remains raw provenance, not proof of sequential/parallel execution, so it cannot unlock timing eligibility. The V2 presentation bridge can state `4 tires — observed` or `Front tires — collect sample`, but emits no seconds, overlap, “free tires,” or strategy instruction. Clean sample count alone is not a timing model.
- 2026-07-14: A double-stint/tire-payback model is feasible only as a new local tire-run and completed-lap pace evidence slice. A confirmed tire change starts a tire run, while a fuel-only stop continues it; mid-run capture gives only a lower-bound tire age. Match clean pace by driver, conditions, fuel, tire age, and warmup, then compare projected degradation recovery against a rule-qualified incremental tire-service loss. Competitor telemetry can corroborate class pit cycles and later pace trends, but cannot prove tire changes, tire age, local service shape, or fuel/tire timing. Begin in the workbench/post-race view and omit driving advice until both degradation and service loss are corroborated.
- 2026-07-14: `fixtures/telemetry-analysis/fuel-v2-strategy-stress/manifest.json` is the Fuel V2 cross-layer stress catalogue. It names compact archive targets, direct-Core policy cases, and future visual-evidence expectations while retaining provenance. It is not a claim that every archive has already been exported as a replayable fixture: raw-replay entries remain export targets, and constructed safety cases must stay visibly constructed.
- 2026-07-18: The next V1.x milestone is reset to `v1.3-overlay-bridge`: an opt-in, read-only team-data foundation. It is a remote capability source for existing overlays, not an OBS route or a new driving overlay. One active in-car publisher fans canonical redacted snapshots to many approved teammate devices; each receiver composes those remote capability groups with its own local iRacing state. The detailed proposal, including the locked payload-blind relay posture, is recorded in the V1.3 section below. Fuel Calculator V2 moves intact to the following `v1.4` milestone; no Fuel V2 work should be folded into the bridge branch merely because both consume live model data.

## Current V1.2 Branch Focus

The current branch builds on the V1.1 overlay forensics foundation and is now a V1.2 product milestone. Its purpose is to make overlay behavior contract-first and replay-verifiable while preserving the opt-in capture boundary and keeping native Windows, browser review, and localhost/OBS evidence explicit.

V1.2 should be treated as the baseline for future V1.x planning once merged or tagged. New overlay behavior work should start from app-owned descriptors, `tools/validation/overlay-scenario-contract.json`, compact real-data fixtures where available, and screenshot/manifest parity expectations instead of rebuilding a separate evidence plan.

Current branch focus:

- Preserve completed `LiveTelemetrySnapshot.Models` as the active overlay runtime contract across native Windows, localhost, and browser review surfaces.
- Keep browser and localhost overlay pages on `/api/overlay-model/{id}` only; keep `/api/snapshot` as a diagnostic/compatibility route, not an overlay page dependency.
- Use browser review as the primary local development loop, localhost screenshots for OBS route coverage, and Windows artifacts for native WinForms rendering plus focus/topmost/click-through/iRacing behavior.
- Keep the v0.19.0 data-contract snapshot as the previous durable-release baseline unless a durable schema change is deliberately introduced. Any schema change needs the workflow in `docs/data-contracts.md`.
- If overlay/settings/renderer/browser/localhost behavior changes, update screenshot generators and validation profiles in the same pass so native Windows, browser review, and localhost coverage are represented.
- Keep the deprecated mac harness out of the V1 parity/release gate.
- Keep the v1.2.1 tool-hardening follow-up explicit in scope: bare raw-capture semantic decoding, replay-window and focus controls, compact import/sample export, sampled production model evidence from full captures, native replay screenshots, and pixel/screenshot evidence only when enhanced capture has been intentionally enabled. Standalone IBT import/replay remains a later evidence path unless promoted deliberately.
- Keep coverage thresholds disabled until the first baseline artifacts have been reviewed and noisy/generated paths are excluded deliberately.
- Do not treat capture-only questions as ordinary overlay bugs until the replay evidence can show raw telemetry, production model output, route/OBS behavior, and pixels for the same sampled moment.
- Keep `v1.2.md`, `docs/v1.1-data-tool-proposal.md`, `VERSION.md`, README/current-state docs, repo skills, replay tooling, and validation notes aligned before the next tag.

Ongoing telemetry/model-v2 guardrails from v0.19.0 through v0.20.1 still apply:

- Keep the compact tracked "full-picture" live telemetry fixture corpus current as representative real states are collected. Keep it redacted and compact: no raw `telemetry.bin`, no source `.ibt`, no private chat/settings values, and no full-session payloads.
- Keep the SDK field availability corpus current with local capture schemas before telemetry-backed feature work. If iRacing adds SDK fields or changes declared shape, update the corpus or document the gap before deciding overlay behavior from guesses.
- Include labeled states for pre-grid/gridding, green start, green plus delay, normal race running, spectating another car, local player in-car, pit road/stall/service, garage/setup visible, replay if observed, multiclass coverage, and degraded/missing focus or official-position fields.
- Use the corpus to validate AI/spectated Standings, Relative, and Gap To Leader behavior after implementation changes instead of relying on hypothetical fallback data.
- Treat browser validation for Standings, Relative, and Gap To Leader as a native/localhost parity check: browser models should come from production-shaped telemetry contracts and settings, not from hand-authored rows or fake graph fields.
- Preserve the current valid-lap gate for Standings in practice/qualifying/test; the UI should keep Test controlled by the visible Practice setting.
- Keep broad validation, screenshot regeneration, installer/update polish, first-run docs, privacy/defaults review, and Windows-native behavior checks as V1-candidate readiness work. For docs-only cleanup, prefer lightweight formatting/stale-reference checks instead of broad test or screenshot sweeps.

Current source-selection guardrails:

- Standings, Relative, Gap To Leader, and Track Map source behavior should stay grounded in diagnostics, fixture corpus states, and SDK field availability. Do not add a rendering fallback unless the source field is observed and meaningful in the relevant session state.
- Do not fall back to hypothetical data just to render something. Rendering should be grounded in fields that are actually present and meaningful for that session state.
- Treat field location as session-dependent: AI/spectated race states may expose usable scoring/timing/focus arrays even when local-player scalar context is absent or misleading.
- Preserve player-only session behavior while adding AI/spectated support. The same source-selection rules must account for local-player focus, non-player camera focus, team handoff, pit/service, and early-green degraded timing.
- Race gaps need positive/meaningful timing evidence. A green session with all-zero placeholder `CarIdxF2Time` should ignore F2 for Standings gap math. Relative and Gap To Leader can use captured, plausible `CarIdxEstTime` plus wrap-aware lap-distance evidence when the telemetry relationship is coherent. If official positions and estimated timing are both missing or implausible, those overlays should remain waiting/degraded.
- Race-start UI should distinguish scoring/order from timing. Starting-grid rows can render before green, but Standings gap/interval values need positive timing evidence; Relative may use estimated timing only where captured telemetry shows iRacing exposes usable focus-relative placement.

## SessionState Overlay Follow-Up Sweep

The race-start investigation mostly changed Standings and Relative, but the same `SessionNum`/`SessionState` learning should guide future overlay work:

| Overlay | Current impact from race-start learning | Future investigation |
| --- | --- | --- |
| Standings | Directly changed. Race `SessionState` is treated as a phase inside the active race `SessionNum`; grid/scoring rows can render before green, cars not yet on the grid are dimmed, and `GAP`/`INT` cells wait for positive timing evidence. | Capture more `SessionState = 2` and early `4` examples across race types and classes to refine when official position/class-position coverage is trustworthy. |
| Relative | Directly changed. Race `SessionState = 3` may use observed `CarIdxEstTime` plus valid lap-distance signals for focus-relative timing, including tow/pit edge cases. | Validate `SessionState = 2`, mid-race tow, pace/caution, and multiclass estimated-gap quality before broadening estimated timing further. |
| Gap To Leader | Directly affected. It should reject placeholder/all-zero race `CarIdxF2Time`, use usable F2 when it becomes meaningful, and allow plausible wrap-aware `CarIdxEstTime` timing after green so early race gaps do not disappear solely because the field has not crossed start/finish. | Keep validating early-green, first-lap, lap-2, tow, and multiclass captures to make sure estimated timing is only accepted when the telemetry relationship is coherent. |
| Fuel Calculator | Affected through race progress. Positive race pre-green `SessionTimeRemain` is a grid countdown, not race time remaining, so strategy skips that live-clock branch until the race is running while still updating current fuel level. Burn-rate strategy evidence only updates from completed valid green-lap fuel deltas or exact history. | Validate timed-race projections around gridding, green, cautions, red/checkered states, and endurance team handoff. When a car hits the grid and the engine is on, it can consume fuel during `SessionState` `2`, `3`, and early `4`; that fuel should lower current fuel but not count as completed-lap burn evidence. |
| Track Map | Indirectly affected. Lap-distance/progress can show cars before green, but grid/tow state changes whether a marker represents gridded, towed, or genuinely racing movement. | Investigate pre-green map markers for ungridded cars, gridded cars, pit/towed local cars, and formation-lap motion. |
| Flags | Likely relevant as user context. Flags, session name, and future header content can explain pre-green versus green without labeling timing rows as estimated. | Build corpus coverage for flags across states `1`, `2`, `3`, `4`, countdown expiry, all-cars-gridded auto-advance, pace/yellow, and caution starts. |
| Session / Weather | Header time remaining now uses `MM:SS` for race pre-green countdowns and `HH:MM` for normal session remaining time. | Validate session labels/countdowns across practice, qualifying, race transitions, and `SessionTimeRemain = -1` gaps. |
| Pit Service | Tow/pit during grid is local context, but should not be confused with a normal race pit stop. | Validate tow-to-pits, pit stall, and service/tire/fuel flags during pre-green and early green. |
| Input / Car State | Graph bounds were fixed; `SessionState` is mostly context for whether inputs are racing, gridding, towing, or stationary. | Capture inputs while gridding, towing, pit-stalled, and replaying to distinguish active driver control from stationary/towed states. |
| Car Radar | Should stay local in-car. Pre-green grid proximity can be close but not necessarily a threat. | Decide whether radar should suppress or soften threat styling before green, especially during gridding and pace-line states. |
| Stream Chat | No telemetry impact. | No `SessionState` work needed beyond preserving user settings through updates. |
| Garage Cover | No direct race-start impact, but tow/garage distinctions matter for streamer privacy. | Validate Garage/setup-screen visibility during tow-to-pits and grid sessions so the cover does not flash incorrectly. |

V1-candidate readiness discussion moved out of `VERSION.md`:

- Treat the fundamental overlay logic as ready for V1-candidate validation once fixture-backed source selection lands. Overlay behavior should then be stable enough that adding a straightforward content field, such as a Standings `Team name` column, is a descriptor/model wiring change instead of a table-behavior rewrite.
- New reusable telemetry fields should be consumed and normalized in Core/live models first, then mapped into overlay columns or rows; Standings/Relative should not own root data extraction for shared fields.
- Lock the V1 product scope: decide the final overlay list, make sure experimental/future surfaces are not exposed as normal user-facing tabs, keep browser review dev-only, and keep the deprecated mac harness out of the V1 parity/release gate.
- Prove installer/update polish: MSI install, upgrade, rollback, Velopack update checks, release notes, checksums, and the acceptable stance on unsigned SmartScreen warnings for V1.
- Add the minimum user-facing first-run docs: starting the app, enabling overlays, configuring OBS localhost URLs, Stream Chat setup, Garage Cover setup, diagnostics bundle creation, and raw capture being opt-in.
- Complete an explicit privacy/defaults pass: logged fields, diagnostics bundle contents, redactions, retention defaults, app-data locations, and confirmation that raw `telemetry.bin` and source `.ibt` payloads stay out of support bundles.
- Freeze durable settings/history schema unless a V1-blocking bug requires a change. Any schema change now needs version constants, migrations or compatible readers, docs, versioned data-contract snapshots, and compatibility tests in the same pass.
- Run a native Windows behavior sweep because browser review cannot prove focus, topmost, click-through, no-activate behavior, Stream Chat window behavior, iRacing SDK capture, installer/update behavior, or WinForms screenshot output.
- Harden the support posture so one teammate diagnostics bundle is enough to answer version, settings, update state, overlay visibility, localhost routes, runtime errors, recent telemetry state, and recent performance/freeze state without raw payloads.
- Keep V1.x performance and heavier analysis work out of this milestone unless validation finds a release-blocking regression. Use the V1.x roadmap for overlay lifecycle/timer efficiency, rendering/cache performance, capture replay, and larger post-race analysis products after the candidate is stable.
- Keep release hygiene boring and explicit: refresh `VERSION.md` from the actual branch diff before branch-complete handoff, align `Directory.Build.props` only when the branch is promoted as a product build, and create annotated tags only after merge or an explicit release-point decision.

## Historical Branch Scope

- Keep raw capture and advanced diagnostics bounded with failure isolation. For tester builds, raw capture should stay opt-in; compact model parity, live overlay diagnostics, and edge-case clips can run by default when a branch is explicitly collecting evidence.
- Preserve compatibility with already collected raw captures and synthesized data. New sidecars are additive; older captures remain readable.
- Record enough evidence to decide future overlay behavior from data:
  - `live-model-parity.json` for model-v2 coverage/mismatch and promotion-readiness.
  - `live-overlay-diagnostics.json` for gap/radar/fuel/position-cadence/lap-delta/sector-timing assumptions that came from the 24-hour race and design-v2 candidates.
  - `ibt-analysis/ibt-local-car-summary.json` for local-car trajectory, fuel, and vehicle-dynamics readiness.
  - `tools/analysis/analyze_capture_assumptions.py` for offline raw-capture checks, including sampled intra-lap position/class-position changes.
- Use the existing `live_model_v2_promotion_candidate` app event as the first "enough evidence to review cutover" signal. It is not an automatic migration trigger.

## Product Milestone Framing

V1.0 should be a polished core desktop overlay app, not the finish line for every endurance-analysis idea. The V1.0-candidate surface is now mostly product hardening around the current overlay suite rather than new model-v2 surface area:

- Settings as the real app entry point, with support/diagnostics and release/update awareness.
- Standings.
- Relative.
- Local in-car radar/blindspot.
- Flags.
- Gap To Leader, Fuel Calculator, Session / Weather, Pit Service, Track Map, Stream Chat, Input / Car State, and Garage Cover where current contracts remain telemetry-first, low-noise, and context-gated.
- Localhost routes as local OBS/capture support, not as the teammate-to-teammate Overlay Bridge.

Heavy analysis products should move to V1.x, where they can build on stable core telemetry contracts and teammate evidence without blocking the first product milestone. Scenario-based layout profiles and engineer/operator mode are large enough to be V2.0 product modes, and VR is a later V2.N platform item because it is a separate renderer with different performance, UX, and comfort constraints.

Remaining model-v2/future-branch candidates should be treated as V1.N foundations unless teammate testing proves one must move earlier: Driver Role / Focus V2, Race Events / Penalties V2, Pit / Service Strategy V2, Track Asset / Map Quality V2, Post-Race / Session Summary V2, player comparison/stat tracking, and broader analysis work. They are good model contracts, but each needs either broader product design, more telemetry proof, official/user-authorized data access, or replay-backed validation before becoming default V1.0 surface area.

## Historical V0.X Roadmap Snapshot

The v0.11 through v0.18 plans below are preserved as planning history. Many items have shipped or changed shape; use `VERSION.md` for authoritative milestone summaries and use the current-state section above for what is true now.

### v0.11.0 - Standings, Track Maps, Localhost Browser Sources, And Live Polish

Goal: close the pulled-forward user-visible overlay branch before the next teammate-beta hardening pass.

Likely scope:

- Ship first-pass production Standings backed by normalized timing rows.
- Ship a map-only Track Map overlay with bundled-map lookup, optional user IBT-derived map generation, circle fallback, live car dots, and model-v2 sector highlights.
- Add `LocalhostOverlays` routes for OBS/local capture tools, separate from the future teammate-to-teammate Overlay Bridge.
- Add Stream Chat as a normal read-only overlay for saved public Twitch channel chat plus a localhost route for one selected saved source: Streamlabs Chat Box widget URL or public Twitch channel chat.
- Keep settings as a flat-tab app control surface with selectable/copyable localhost URLs where routes exist.
- Harden existing live overlays from tester feedback: Relative/Fuel repaint churn, Relative display-time fallback, smaller Inputs layout, clearer local Radar side warnings, and stale race-data overlay fade behavior.
- Keep Windows build/test/publish and Windows-rendered screenshot validation CI-owned when local macOS validation cannot run `dotnet`.

### v0.12.0 - Teammate Beta Hardening

Goal: make the first shared builds easier to install, understand, and support.

Likely scope:

- Add visible in-app version/build metadata in Settings or Support.
- Add startup and manual update checks that compare the running version against Velopack-compatible release metadata where possible, falling back to a release manifest/GitHub Release lookup while the portable zip channel remains active. Avoid modal prompts during active sessions.
- Tighten the Support tab from real teammate feedback: clearer current issue text, diagnostics bundle status, copied-path behavior, diagnostic-capture guidance, concrete test bullets, and detailed handoff copy.
- Validate portable upgrade behavior against existing `%LOCALAPPDATA%\TmrOverlay` settings/history/diagnostics data.
- Polish first-run and no-iRacing-connected states so testers do not confuse expected waiting states with broken installs.
- Keep signed installer/update automation out of scope unless release friction proves the portable zip is not enough for private testers.

### v0.13.0 - Core Overlay Readiness

Goal: make the normalized model layer reliable enough for V1.0 by proving it through the core overlay consumers in the same branch.

Likely scope:

- Promote row identity, class labels, flag categories, local radar state, freshness, unavailable reasons, and basic timing into stable model-v2 contracts.
- Make mid-session joins explicit: local observation start, session clock, roster availability, current timing rows, best/last lap availability, and missing local history.
- Treat iRacing car-count/transmitted-row limits as first-class completeness signals rather than silently hiding missing competitors.
- Expose roster count, live row count, rows with timing, rows with spatial progress, and missing-row reasons.
- Harden production Standings around the stable timing contract: partial coverage, class labels/colors, pit labels, focus behavior, and larger-field edge cases.
- Harden Relative around stable model-v2 rows, user-centered context, class color, pit labels, and partial coverage.
- Harden local in-car Radar/Blindspot around player-only telemetry, clear unavailable states, and no spectator/team-analysis promises.
- Harden Flags around normalized flag categories and simple display behavior.
- Keep session/weather and pit-service as optional simple snapshots, not analysis products.
- Add shared overlay availability/freshness and status/diagnostics health models so V1.0 overlays use consistent waiting, stale, unavailable, session, and app-health language.
- Add passive once-per-startup/manual update checks in this branch if v0.12 teammate feedback shows release-discovery friction; keep prompts out of active sessions.
- Keep legacy live slices stable until no production core overlay depends on them.
- Use browser review screenshots and Windows screenshot artifacts to catch visual regressions.

### v0.14.0 - UI Polish And V1 Candidate Prep

Goal: make the core overlays/settings surface easier to review, maintain, and hand to a designer while tightening the remaining V1.0 release-candidate risks.

Likely scope:

- Promote shared visual primitives: overlay headers, quiet status badges, timing rows, relative rows, metric rows, flag strips, compact weather widgets, borders, state tones, and text-fitting rules.
- Keep typography, row heights, spacing, opacity defaults, and semantic colors in shared tokens instead of scattered form-local constants.
- Use browser review for fast style iteration, then verify stable primitives against Windows/native.
- Keep normal telemetry-first overlays quiet; only surface source/evidence chrome for stale, unavailable, modeled, or derived values.
- Refresh browser review screenshot artifacts and compare Windows CI artifacts before calling the branch done.
- Validate install, upgrade, support, diagnostics, and release/update handoff with real teammates.
- Verify AppData compatibility for settings, history, logs, diagnostics, runtime state, and optional captures.
- Tighten performance, startup behavior, and settings-window responsiveness for the core overlay set.

### v0.15.0 - Settings Layout And V1 UI Polish

Goal: make the settings app layout V1-ready as its own product pass instead of widening the v0.14 release-candidate cleanup branch.

Likely scope:

- Keep the shared per-overlay General/Content/Header/Footer settings behavior and make the surrounding settings surface clearer, easier to scan, and easier to extend.
- Revisit the left-tab structure, overlay option grouping, support/status grouping, localhost details, and shared preferences without exposing development-only surfaces as ordinary overlay tabs.
- Preserve app-owned scale controls and header/footer slot-fitting assumptions while improving how crowded overlay option sets are presented.
- Keep the Support tab as the product home for app-health, version/build, diagnostic capture, diagnostics bundles, and support folders.
- Refresh browser review screenshots and compare Windows CI artifacts before calling the branch done.

### v0.16.0 - Release Channel And V1 Candidate Escape Hatch

Goal: make Velopack the canonical installer/update channel using public GitHub Releases as the feed, while preserving the portable zip as a transitional fallback.

Likely scope:

- Add Velopack startup integration and CI `vpk pack` validation.
- Publish Velopack MSI/full/delta/feed assets to public GitHub Releases on release tags.
- Add passive startup/manual update checks for installed Velopack builds without embedding a GitHub token in the client.
- Show update available/failure state in the tray menu, settings banner, Support tab, and diagnostics bundle.
- Add explicit user-initiated download/install and restart-to-apply controls once the installer path is ready for teammate testing.
- Keep deep fuel/strategy/engineer/advanced-track-map/streaming/builder work out of the V1.0 release candidate unless it is hidden development tooling.

## Suggested V1.X Roadmap

V1.x is where heavy analysis overlays and broader platform features should mature, except for the engineer/operator mode, which is large enough to treat as V2.0. These branches can assume the V1.0 core app already has reliable release/support flow and stable core telemetry contracts. They should also assume the V1.1/V1.2 evidence baseline: explicit forensics packages, parseable overlay contracts, app-owned behavior descriptors, compact real-data fixtures, screenshot/manifest parity, and CI lanes that treat validation failures as product evidence until classified.

The immediate patch-line follow-up after v1.2.0 is v1.2.1 replay/tooling hardening. The next feature milestone is v1.3 Overlay Bridge: a Windows-published, separately consumed live-monitor development boundary that builds on that evidence foundation. Fuel Calculator V2 follows as v1.4, with Gap, sector, and stint analysis treated as supporting model work for the fuel strategy product.

### V1.0.x Comfort Follow-Up - Windows Cursor Affordances

Goal: make native Windows cursor state match the interaction target instead of inheriting the four-point move cursor across broad UI surfaces.

Likely scope:

- Add cursor hit testing to the Design V2 Settings surface: hand for clickable close/sidebar/region/action controls, `SizeAll` only on the title drag zone and explicit drag handles, and default arrow on non-clickable panels/text/background.
- Keep content-column drag handles as `SizeAll`; they are actual drag/reorder handles.
- Update Stream Chat native and Design V2 close/header hit regions so close uses hand, header drag uses `SizeAll`, and normal content uses the default arrow.
- Split persistent overlay drag registration from global cursor assignment if needed, so draggable overlays do not force every child/control to display `SizeAll`.
- Add Windows screenshot/manifest cursor evidence for settings controls and key Stream Chat hit regions because static screenshots alone cannot catch cursor regressions.

### Important V1.x Foundation - Overlay Lifecycle And Timer Efficiency

Goal: make overlay refresh work proportional to what is actually visible or actively needed, without weakening telemetry freshness for overlays that are on screen.

v0.16 adds the diagnostic prep needed to measure this before changing behavior. Performance JSONL snapshots now record overlay timer ticks and active timer counts by cadence, visible versus pause-eligible timer samples, lifecycle visibility/session/fade states, lifecycle transitions, unchanged-sequence skips, explicit paint samples, localhost idle/request activity, and process GDI/USER handle pressure.

Likely scope:

- Add a shared overlay lifecycle contract so native overlays can pause high-frequency refresh timers while hidden, session-filtered out, or fully faded, then resume cleanly when shown again.
- Keep lifecycle handling centralized in shared overlay base/helper code instead of adding one-off timer checks to every overlay form.
- Preserve safety-critical refresh behavior for Radar, Track Map, Inputs, Flags, and live timing overlays when they are visible; this work is about hidden/disabled churn, not making active overlays stale.
- Extend performance diagnostics to distinguish visible refreshes, hidden skipped refreshes, fade-only work, and settings-driven lifecycle transitions.
- Validate with screenshot parity, overlay performance counters, and teammate long-session usage before using the pattern for heavier analysis or broadcast overlays.

Detailed performance backlog:

1. Overlay lifecycle: pause native overlay timers and model reads when an overlay is hidden, session-filtered out, or fully faded; resume without stale first-frame behavior when visible again.
2. Shared timer scheduler: replace scattered independent WinForms timers with shared cadence buckets, such as 50 ms, 100 ms, 250 ms, 500 ms, and 1000 ms subscriptions.
3. Sequence-aware refresh skipping: skip row rebuilds, label updates, layout, and paints when the underlying normalized snapshot sequence has not changed, with explicit exceptions for visible animation or local-driver safety views.
4. Paint and GDI allocation cleanup: cache stable `Pen`, `Brush`, `Font`, and layout resources per form/theme/scale, with clear disposal when theme or scale changes.
5. Track Map rendering split: cache static map geometry/background separately from live cars, sectors, labels, and focus highlights so high-frequency updates do not redraw the full map.
6. Input graph optimization: use fixed-size/ring sample buffers, avoid full repaints when driver input is unchanged, and keep ABS/TC active-state coloring tied to proven firing signals.
7. Radar draw optimization: keep visible radar accuracy as the priority while skipping all hidden work and caching static rings, labels, brushes, and geometry helpers.
8. Localhost efficiency: keep localhost routes available, but reduce route work when no clients are connected and allow localhost polling cadences to match each overlay's freshness needs.
9. Disk write batching: queue or batch low-priority app events, local logs, diagnostics, and performance snapshots so telemetry/UI paths do not block on frequent append writes.
10. Settings save/apply debouncing: avoid saving and reapplying scale, opacity, numeric, and text settings on every intermediate control change when idle/commit behavior is enough.
11. Diagnostics cost control: keep support bundles useful while avoiding repeated JSON/directory scans from hidden settings tabs or high-frequency overlay loops.
12. Store/history read caching: add invalidation-based caches for repeated `TrackMapStore`, session history, and analysis reads instead of rescanning disk-backed data.
13. Shared font/theme cache: centralize `OverlayTheme` font/resource creation by family, size, style, theme, and scale so paint/layout paths do not recreate stable objects.
14. Layout churn reduction: use set-if-changed helpers and suspend/resume layout patterns across overlay forms, not only the settings panel, and avoid rebuilding controls when value updates are enough.
15. Performance harness: create a repeatable long-run profile for all overlays hidden, all overlays visible, static telemetry, replay/active telemetry, and browser clients connected/disconnected; capture UI-thread time, paint counts, timer counts, disk writes, memory, and GDI handle pressure.

### V1.x Feature Addition - Stream Chat V2

Goal: turn Stream Chat into a deliberately richer stream-facing overlay after the V1 parity pass, without expanding the current branch's finish line.

Dedicated branch/tag candidate: Stream Chat V2 / `stream-v2` in the V1.x line.

Design handoff: `docs/stream-v2.md`.

Live validation notes: `docs/stream-v2.md` includes a 2026-05-15 Twitch live-review pass against `techmatesracing`, including fixed-height behavior, long-row wrapping, author color, badge fallback behavior, and remaining gaps for badge images, dense metadata chips, emotes, replies, bits, raids, and resubs.

Likely scope:

- Promote the current Twitch IRC row parsing into a richer stream message/event model that can preserve raw tags plus normalized display fields.
- Treat Twitch `PRIVMSG` and `USERNOTICE` as first-class row types so replies, bits/cheers, first messages, badges, resubs, raids, and other notice events can get purpose-built presentation.
- Decide whether Twitch EventSub `channel.chat.notification` joins or replaces the IRC notice path for richer alert semantics.
- Add deterministic rich fixtures for broadcaster/partner/premium rows, moderators, first-time chatters, inline emotes, bits, resubs, raids, and replies with parent message previews.
- Keep Streamlabs as two different product paths: an opaque Chat Box widget URL mode and a future authenticated Socket API event-feed mode.
- Model Streamlabs Socket API output as stream events/alerts, not as Twitch-style chat rows, unless a real payload proves structured row-level chat data is available.
- Add Streamlabs-specific toggles for donations/tips, follows, subs/resubs/gifts, bits, raids/hosts, YouTube superchats, amounts, viewer messages, source platform, and debug event IDs.
- Keep Twitch-only toggles, such as author color, Twitch badges, Twitch emote ranges, first-message, replies, and Twitch message IDs, scoped to Twitch until Streamlabs supplies equivalent verified payloads.
- Define native/localhost badge and emote image caching, failure fallbacks, and privacy-safe diagnostics for stream payloads.

### V1.x Feature Addition - Timing Tower Overlay

Goal: add a compact race timing tower separate from the full Standings overlay.

Likely scope:

- Build a simplified vertical race tower for quick position scanning rather than a full standings table with every timing column.
- Reuse the normalized timing/scoring model where possible, but keep the overlay UX independent from Standings so it can optimize for broadcast-style density, row stability, and compact class/pit/lap indicators.
- Treat it as primarily race-facing unless testing proves value in practice or qualifying.
- Start with scoring-snapshot ordering and completed-lap position movement, matching the v0.13 decision to avoid live/proximity compression when iRacing is not transmitting the full field.
- Keep the first version conservative: position, class/overall marker, driver or car label, gap/interval summary, pit/lap-state hints, local-car emphasis, and optional class filtering.
- Use screenshot/replay validation against large multiclass fields before adding animation, streamer-specific styling, or richer broadcast controls.

### V1.x Feature Addition - Player Comparison And Stat Tracking

Goal: explore a future player comparison/stat tracking tool or overlay without pulling it into the current V1-candidate source-selection hardening.

Initial product signals:

- Team request: compare players and track stats as a future overlay/tool family.
- Reddit signal from `/r/iRacing/comments/1t9m2zy/proper_iracing_companion_app/`: users asked for progression tracking, car/track stats, buddy/rival comparison, fastest-lap counts, filtered series standings against drivers with enough weeks, SR split by off-track vs contact incidents, and race history against other drivers.
- API/privacy posture matters: avoid a scraped public driver database; prefer user-authorized iRacing API/OAuth-style access and active-membership-aware data boundaries.

### v1.2.1 - Replay Foundation Hardening

Goal: harden the V1.2 evidence loop so real race evidence is replayable through overlays without manually driving the app, while avoiding new analysis-product scope.

Original problem this foundation addressed:

- Feedback loops depended on fresh live captures, Windows screenshots, OBS/browser checks, and manual artifact comparison.
- Teammate-reported issues such as pre-green hidden overlays, focus-switch graph history, lap-limited race clocks, OBS-vs-Chrome localhost divergence, track-map fallback labelling, and spectator/focus/local-player confusion should be reproducible from saved captures.
- Synthetic preview fixtures remain useful for fixed layout states, but they cannot prove real race timing, session transitions, focus context, or capture-specific model provenance.

What V1.1/V1.2 now provide:

- V1.1.0 added explicit-capture forensics tooling and app-owned forensics packages under `%LOCALAPPDATA%\TmrOverlay\forensics\<capture-id>`.
- V1.2.0 adds overlay behavior descriptors, `overlay-scenario-contract.json`, compact real-data snapshot fixtures, broad forensics validators, OBS/source readiness classification, minimum-scale/no-render screenshot evidence, browser/localhost/native screenshot parity expectations, and CI lanes for those validators.
- New overlay behavior should now be described through the app descriptor plus scenario contract before screenshot, replay, or production logic changes are considered complete.

Replay shape:

```text
capture-manifest.json + telemetry.bin + session-info/
  -> replay telemetry provider
  -> normalized LiveTelemetrySnapshot models
  -> browser review / localhost / native screenshot evidence
  -> manifests, contact sheets, validators, and CI reports
```

v1.2.1 follow-up scope:

- Add a development-only raw-capture replay provider that reads explicit capture fixtures and emits normalized live snapshots at controllable playback speed.
- Support frame/time seeking, playback speed, session filtering, warmup/race boundaries, focused-car changes, and local/player/reference context inspection.
- Drive browser review and localhost overlay routes from replayed snapshots first, then add Windows native replay screenshot coverage once the model replay path is stable.
- Generate screenshots, contact sheets, and manifest evidence at selected timestamps, transition markers, and event windows.
- Emit replay provenance in every artifact: capture id, frame index, session time, session type, focused car, local/player/reference context, source files, model sequence, and fixture privacy class.
- Keep replay isolated from the production Windows collector and from arbitrary private capture directories. CI should use committed redacted/minimized fixtures or extracted replay slices, not scan local user data.
- Use replay artifacts to decide model-v2 promotions, overlay simplifications, and edge-case UI behavior before adding heavier analysis or strategy products.
- Add bare raw-capture semantic decoding and compact import/sample export so long captures are useful even when no diagnostics bundle exists. Standalone IBT import/replay remains a later evidence path unless the branch is explicitly widened.
- Add sampled production model and pixel evidence only behind the intentional Enhanced iRacing Telemetry Capture boundary.

Current branch implementation note:

- App replay mode now routes explicit raw captures through the shared
  semantic replay reader into `ILiveTelemetrySink`, with playback timestamps
  remapped to wall clock so live overlays do not classify old capture frames as
  stale during active replay.
- Replay controls now cover bounded frame windows, bounded session-time windows,
  session-type filters, playback speed, and optional focus-car override. Treat
  the override as replay evidence shaping; it does not imply that local-only
  overlays have teammate/spectator data.
- The raw replay import gate now reports manifest/header/schema/frame-count
  quality through `RawCaptureReplayInspection`. `TmrOverlay.RawCaptureReplayExport`
  writes `import-summary.json` and optional bounded `decoded-samples.jsonl`
  compact rows without copying raw telemetry payloads.
- Production model replay now carries replay provenance into model rows and
  screenshot manifests, including capture id, source files, frame/session time,
  session-info match source, session label, focused car, sample-plan hash, and
  selected-frame reasons.
- Browser/localhost replay screenshot generation exists through production model
  replay plus the manifest validator. Native replay screenshot coverage and CI
  fixture promotion are still validation gaps until a Windows run produces the
  artifacts.

Initial capture seed set:

- GR86 spotter-only race-start capture (`capture-20260520-180306-881`, local `tests/` upload): first replay/evidence real-stream seed. Proves race-start/grid progression and spectator/local-role behavior where `DriverInfo.DriverCarIdx` is a spectator row, `PlayerCarIdx` points at that spectator entry, and `CamCarIdx` follows race cars. Standings, Relative, Track Map, Session / Weather, Flags, and Gap To Leader should use focus/race arrays; local-only overlays such as Fuel, Inputs, Pit Service, and Radar should remain hidden, unavailable, or explicitly degraded rather than inventing local-driver data.
- April VLN four-hour endurance capture (`capture-20260426-130334-932`, local `captures/`): primary local driving and long-run stream. It has clean 60 Hz cadence, over one million frames, active local lap/speed/fuel/throttle/brake/steering/pit signals, multiclass team-race context, and practice/qualifying/race transitions. It carries the highest redaction and fixture-minimization burden, so commit only compact slices or normalized replay windows.
- May 2 24h mid-session rejoin capture (`capture-20260502-143722-571`, local `captures/`): no-history/sustained-race seed. It has good 60 Hz cadence and active `CarIdx*` race data over about 77 minutes, but local fuel/input/lap scalars are mostly zero, so it should validate non-local race overlays rather than local strategy/input overlays.
- Truncated/recovery capture (`capture-20260502-155431-647`): keep as a raw-capture repair or truncated-file test only. The binary contains readable frames while the manifest says zero frames and lacks finalization metadata; do not promote it as a normal product replay fixture until repaired and explicitly labeled.
- Tiny May 2 24h captures (`capture-20260502-141919-875`, `capture-20260502-141936-220`, `capture-20260502-141939-725`): useful only as disconnect/minimal-frame edge cases; do not spend replay-fixture budget on them for ordinary stream validation.
- OBS/localhost diagnostic captures: prove route visibility, hidden/no-shell behavior, browser-vs-OBS divergence, and request/polling behavior.
- Pit/setup/service capture, when available: prove Pit Service and strategy inputs from real pit-service/setup-change evidence.

v1.2.1 CI/replay plan:

- Fast replay contract job on every PR: use tiny redacted replay slices, replay selected frame windows into normalized models, and assert semantic contracts without screenshots.
- Replay screenshot job on overlay/model/rendering PRs and main: generate browser/localhost screenshots and manifests from curated replay frames, then run the existing screenshot/manifest validators.
- Windows native replay screenshot job on main or manually at first: feed replay snapshots into the Windows screenshot tool and compare native evidence against browser/localhost.
- Full capture replay audit as a manual or nightly workflow: process larger private/support captures, upload contact sheets and reports, and keep those artifacts out of normal source control.

Success criteria:

- A bug can be described as "capture X, session time Y, focused car Z" and reproduced by a replay validator.
- Fixes move a named replay contract or screenshot failure from red to green across browser review, localhost, and native evidence where that surface exists.
- Large raw captures are not committed to git; durable CI fixtures are redacted/minimized capture slices or explicit normalized replay windows.
- Replay evidence does not replace real Windows/OBS validation, but it makes the next live validation targeted instead of exploratory.

### v1.3 - Overlay Bridge: Team Data Source Proposal

Status: product direction agreed on 2026-07-18. The first remote Bridge release uses a payload-blind, end-to-end protected data plane; it does not ship a relay-visible interim telemetry transport. **Current engineering phase:** local Core loopback plus offline/browser-only fixture proof only—no Oracle tenancy, relay deployment, listener, pairing endpoint, app-to-app live connection, or network transport is in scope until those deterministic proofs and Windows validation pass.

#### Decision ledger — locked V1.3 baseline

- **Product/release:** V1.3 is Overlay Bridge; V1.4 is Fuel Calculator V2. Bridge enhances the receiver's existing overlays and is neither a driving overlay nor a localhost/OBS surface. Preserve PR Windows build-publish artifacts for teammate WIP testing.
- **Room model:** one Owner-admin, many approved teammates, and one active publisher per `room + team-car stream`. Approved Team members may view and become publisher candidates only on confirmed direct in-car telemetry; View-only remains available. The Owner may be offline while approved connections remain; an empty room closes and only its Owner creates a new instance.
- **Pairing/trust:** Owner creates a short-lived single-use Viewer invitation; the joiner creates a local device identity and the Owner explicitly approves Team member or View-only. There is no room password, QR/PIN/voice check, shared certificate, exported private key, auto-approval, or inbound listener.
- **Transport:** future Internet transport is hostname-validated outer `wss://` to an Oracle Always Free payload-blind relay plus an end-to-end mutually authenticated `SslStream` TLS circuit for each publisher/viewer pair. Oracle setup and connection are deliberately deferred until local proof and Windows validation.
- **Publisher/handoff:** sector facts are one-way; lifecycle control is immediate only for state changes. Handoff is automatic and patient: sustained incoming direct evidence, outgoing local draining/relinquish when it agrees, then a short exclusive lease; conflict or absence fails closed rather than picking by arrival order.
- **Payload/boundary:** canonical CBOR, bounded full sector publications, and versioned capability-group facts—not raw SDK data, app snapshots, settings, history, captures, renderer output, identity labels, or publisher strategy conclusions. V1.3 starts with Active Team Car facts only: fuel/capacity/restrictions, bounded clean burns, pit/repair, source/handoff, and team-car progress.
- **Source precedence:** remote facts serve a receiver without fresh confirmed direct in-car telemetry. Direct in-car telemetry suppresses every remote live group atomically; Bridge never fills/merges intentional iRacing Max-Cars field gaps. A future Fuel leader witness needs capture proof and separate consent.
- **Cadence/freshness:** one complete snapshot at each sector plus an immediate snapshot on join/handoff; no per-second fuel heartbeat. Core owns receiver-clock freshness, provenance, cadence observations, and hard invalidation; each consumer declares its own tested current/held/unavailable presentation policy. Fuel is quiet while current, subtly delayed while held, and compactly unavailable without stale numbers once expired/invalidated.
- **Compatibility:** normal V1.3 additions are optional/additive and backwards-compatible. Never reuse/reinterpret CBOR keys; negotiate minor/capability support and omit unknown fields per peer. A rewrite/removal requires an explicit major incompatibility/migration decision; security can withdraw an unsafe version.
- **Maps:** map sharing is a separate opt-in, one-time offer/accept asset flow, never sector telemetry or cloud retention. Accepted maps are validated/quarantined `TrackMapStore` candidates, cannot displace a better local map, and start with a 2 MiB asset maximum and 25 MiB Bridge cache.
- **Local proof:** the developer-only offline fixture workbench renders independent synthetic producer/consumer contract evidence in browser review, alongside Core loopback tests that prove canonical CBOR, signed-policy/identity contracts, mutual TLS virtual circuits, protected Hello binding, decoding, admission, bounded opaque relay fanout, and receiver-core composition. Its static routes have no JS CBOR decoder, socket, Bridge API, relay, pairing, or shared/live state. A deliberately separate browser-only local simulation may use `BroadcastChannel` to hand a sanitized deterministic fixture event from one browser document to another for UI/workflow proof; it has no persistence, app/Core integration, real telemetry, socket, relay, pairing, or network transport, and only displays expected Core decisions. A third, separately invoked Core-backed workbench binds a fixed `127.0.0.1` listener and sends only a built-in synthetic publication through the in-memory protected circuit into one server-side receiver; it clears ambient configuration, accepts no host/source settings, and has a dedicated Windows CI self-test. It is a real Core proof, not two app sessions, a browser-to-browser transport, or a live Mac↔Windows development bridge.

Deferred/research-gated: session/environment facts pending paired capture evidence; leader witness/field or spatial facts pending a concrete safe use; identity labels; actual map transfer encoding/product timing; exact owner transfer; and Oracle provisioning/integration.

#### Remote-release security gates (adversarial review, 2026-07-18)

The current Core loopback is deliberately not a network transport. Before a room can connect to any relay, the implementation must satisfy all of these release gates:

- Bind every accepted publication to an authenticated Hello/control-plane result: exact approved device public-key identity, room-instance policy hash/epoch, circuit nonce, active publisher lease, allowed live source mode, and recipient-granted capability intersection. Header strings and self-asserted lease epochs are not authentication.
- Make the relay-facing host serialize admission per room/circuit, use monotonic elapsed receipt time for freshness/cadence (retaining UTC only for diagnostics), and define bounded per-viewer queue/backpressure/disconnect behavior that can carry one protected maximum frame plus TLS overhead.
- Keep revocation as a local hard fuse and keep tombstones closed to the same lease. The current Core enforces those local invariants; the remote control plane must additionally authenticate a new lease/policy/session before reopening a fact group.
- Reject malformed, wrong-room, stale, replay, capability-policy, and ordering-invalid packets without allowing them to poison already admitted facts. Keep safe health diagnostics separate from the calculation-composition state.
- Enforce the V1.3 first-release policy at the authenticated receiver boundary: `Live` source mode and Active Team Car capability only. Raw-capture replay remains an explicit local/test pathway, never a room mode.
- Negotiate outbound optional fields by a mechanical introduced-minor registry and golden old-reader fixtures; never rely on a receiver merely ignoring a value that a sender should have omitted.
- Keep numerical validation relational and domain-bounded before calculation. The current fact validator binds active facts to the session team-car key, requires fuel plus physical capacity, checks known capacity limits, and requires ordered epoch-local clean-burn samples; future receiver calculations still need overflow defenses.

These gates, policy/lease binding tests, rate-limited/bounded claim replay handling, and real Windows transport validation are required before Oracle provisioning is considered an implementation task. A 2026-07-19 adversarial review reaffirmed this boundary: a green PR build is the next checkpoint, not permission to connect a throwaway browser or LAN transport to Oracle. The current checkpoint implements the production-shaped local vertical slice (platform-kept identity seam, signed owner policy and one-time approval/revocation, role-correct policy-bound mTLS options/Hello, bounded relay circuit/queues, normalized-live publisher coordination, and a separate authenticated Core receiver ingress). It is **not** a deployed remote service: before provisioning, the next implementation phase must add a durable room-policy/revocation authority, authenticated remote admission/lease issuance, circuit closure on expiry/revocation, a shipping app host wired to the live publisher and receiver ingress, and strict outer-WSS/inner-TLS integration tests. Windows CI and the documented native-key validation are necessary gates for that work, not substitutes for it.

#### Production relay implementation boundary (2026-07-19 review)

The remote relay can be implemented and tested locally without Oracle credentials, but must
remain disabled and undistributed until the following boundary is complete:

- Create an isolated, Linux-targeting `TmrOverlay.OverlayBridgeRelay` process. It may reference
  the narrowly exposed Bridge contracts in Core, but never App, iRacing, captures, history,
  overlay models, or decoded inner-TLS content. It owns normal public outer TLS/WSS, bounded
  connection/circuit supervision, and no public management, metrics, or debug endpoint.
- Require client device mTLS on the outer WSS connection. Its first bounded binary message is a
  signed admission-ticket CBOR envelope, never a URL, query, header, or log field. The relay
  verifies the presented certificate SPKI against the ticket and current Owner-signed policy
  before atomically consuming the endpoint claim; a stolen ticket alone must not permit a
  denial-of-service claim.
- Carry each Publisher/Viewer pair on a ticket-bound **duplex** opaque circuit. TLS handshake,
  protected Hello, and close signals travel in both directions, so a publisher-to-viewer-only
  queue is insufficient. Independently bound both directions by byte count, frame count,
  frame size, deadline, ordering, and backpressure; an expiry, policy change, endpoint
  disconnect, or limit violation closes and discards both queues.
- Persist the relay's public control-plane state in a durable transactional store. It must make
  admission endpoint claims/tombstones, lease epochs, policy epochs, and revocation effects
  survive restart and reject wall-clock rollback. Updating a newer Owner-signed policy must in
  the same transaction tombstone affected admissions, then make the circuit supervisor close
  the matching live pairs. A restart kills live circuits but never resurrects a consumed ticket.
- Pin the relay admission-authority public key/key id in Owner-signed room configuration before
  clients accept a remote ticket. The relay admission API accepts one authenticated endpoint
  identity plus role at a time; it cannot rely on a local process knowing both peer identities.
- The Windows app owns only an outbound `OverlayBridgeRemoteClient`: it establishes the outer
  client-mTLS WSS connection, retains one inner protected session per viewer, sends separately
  encrypted fan-out bytes, and feeds the existing authenticated receiver ingress. The runtime
  coordinator remains the only connection to normalized local telemetry and never implements
  relay protocol state.
- CI must prove this end-to-end on loopback with real Kestrel and `ClientWebSocket`: outer mTLS
  and wrong-SPKI rejection, no ticket in URL/log output, concurrent duplicate-claim behavior,
  durable restart/tombstone behavior, policy revoke closing active circuits, real inner mTLS +
  ALPN + Hello across duplex WSS, direction ordering/limits/close behavior, and independent
  Publisher-to-two-Viewer ciphertext. CI has no Oracle account, credentials, or Internet-race
  dependency. A separately enabled Windows integration stage is required before teammate use.

The Oracle operator setup may therefore prepare the tenancy, compartment, locked-down VM,
stable hostname, and certificate path, but the VM must not expose a bridge relay until these
deterministic gates are green.

#### Product intent

Overlay Bridge is an opt-in remote telemetry source that lets a team fill iRacing's off-car information gaps in the receiver's existing application overlays. It is not a new driving overlay, an OBS/localhost route, a raw telemetry synchronization system, or a way for a client to talk directly to iRacing.

The primary use case is an endurance/team room:

```text
Windows in-car publisher
  -> explicit redacted Bridge projection
  -> approved remote room transport
  -> many teammate receivers
  -> capability-group composition with each receiver's local iRacing state
  -> existing TmrOverlay views
```

The publisher is normally the active driver. A receiver can still have useful local session and field state while iRacing withholds active-car fuel, burn, pit, or driver-stint data because that receiver is garage-side, spectating, or a teammate outside the car. Bridge fills only those named remote capability groups; it must not silently replace or contaminate canonical local telemetry/history.

#### Room, stream, and trust model

- A room has one owner/admin and many individually approved devices.
- A room may have many viewers, but exactly one active publisher for a given team-car stream at a time. Protocol naming uses `room + stream` now so a later multi-car team can add separate streams without redesigning the envelope.
- The active publisher fans one canonical snapshot sequence to every approved viewer. “Same packet” means the same snapshot identity, session epoch, sequence, capability set, and semantic payload. A payload-blind transport may use a recipient-specific protected envelope for each viewer rather than one shared encrypted byte sequence.
- Roles are Owner/Admin, Viewer, Publisher Candidate, and Active Publisher. A pairing request grants Viewer only. An owner policy authorizes Publisher Candidates, but the active publisher is selected automatically only from a fresh, confirmed direct in-car/enhanced-telemetry source for that `room + stream`. Retain a healthy current publisher to avoid flapping; on a conflict, fail closed rather than choosing unpredictably.
- The admin approves/revokes device identities and controls room membership. The admin does not distribute a reusable room password or a single shared TLS session; every device has its own protected identity and authenticated connection.
- The transport is one-way for V1.3 telemetry: viewers do not issue simulator commands, change publisher settings, request raw data, or write into the publisher's local history.
- No mesh, peer relaying, UPnP, router port forwarding, public localhost listener, roster discovery, or automatic trust is allowed.

#### Publisher lease and automatic driver handoff

**Decision (2026-07-18):** normal handoff is automatic and two-phase, with no driver click or voice confirmation.

1. An approved Publisher Candidate that detects fresh, direct in-car/enhanced telemetry for the bound `room + stream + session` sends a signed eligibility claim to the relay control plane. The claim names its device, the session binding, and a fresh nonce/epoch; it contains no telemetry payload.
2. The current publisher detects the driver-change transition locally and enters `draining`. Pit entry alone is not a relinquish signal because a normal fuel/tire stop must keep the current publisher. Local driver-control/change signals may begin draining, but loss of confirmed direct in-car source is the final condition.
3. The current publisher sends a signed relinquish/tombstone when that condition is met. It confirms only that *it* is no longer the source; it does not attest that the candidate is truly driving.
4. The relay validates owner policy and serializes the claim plus relinquish into the next short, exclusive publisher lease. The relay cannot inspect telemetry or prove who is driving; the incoming app's own direct local evidence is the sole confirmation of that fact.
5. The incoming publisher starts a new publication epoch and sends one complete current snapshot immediately, then resumes sector-boundary cadence. Qualified burn evidence starts empty for the new driver/publisher epoch; no teammate history or prior driver's evidence window is carried across the handoff.

If the outgoing app crashes, loses network, or cannot relinquish, the incoming candidate renews its claim and may acquire the lease only after the previous short lease expires. Overlapping or contradictory claims fail closed: no device may publish under the losing/expired epoch, and viewers remove the remote group rather than selecting first-arriving data.

The relay needs only minimal control-plane metadata to serialize an owner-policy-authorized lease. Telemetry remains on the payload-blind end-to-end data plane; no raw facts are used to decide who owns a lease. The exact iRacing signal ordering must be verified in driver-swap captures, especially because driver/team count data can be inaccurate for late-joining clients.

#### Room liveness, Owner absence, and recovery boundary

**Decision (2026-07-18):** an Owner does not need to remain connected for an active room to operate. While at least one approved device remains connected, existing approved Viewers and Publisher Candidates may continue to receive data and perform automatic lease handoff under the current Owner-signed policy. The only unavailable actions while the Owner is offline are administrative: invite, revoke, scope/role change, policy renewal, and Owner transfer.

When the relay has detected that the final approved device connection has ended, it closes the live room: dispose all circuits and leases, delete in-memory membership/policy and connection state, retain no telemetry, and reject all old circuit identifiers/publication epochs. This is a live-session close, not deletion of each device's local room configuration.

Only the current Owner device may create the next live room instance by presenting a newly signed policy and new room-instance/publication epoch. A Viewer or Publisher Candidate cannot resurrect an empty room from cached policy. If the Owner key/device is permanently lost, the team creates a new room and re-invites members; V1.3 intentionally has no recovery phrase, cloud-copied Owner key, or automatic Owner promotion.

#### Pairing experience and device lifecycle

Remote pairing uses a shareable link, not QR as the primary flow. QR remains an optional convenient rendering of the same one-time invitation for in-person use.

1. The admin selects **Create viewer invite**. The app creates a high-entropy, opaque, single-use invitation bound to one prospective device and a short expiry (for example, ten minutes).
2. The admin copies the link to the intended teammate through their normal team channel. The link is an invitation capability, not a durable credential, room password, or data decryption key.
3. The receiving app opens the link, creates its own device key locally, and presents a pending pairing request. A friendly device name is convenience metadata, not identity.
4. The admin reviews the pending device, its platform/device label, and requested capability scope, then explicitly approves it. The invitation itself is Viewer-only; at approval the admin chooses **Team member** (the V1.3 default: Viewer plus Publisher Candidate when that app independently confirms direct in-car telemetry) or **View only**. Initial V1.3 scope is Active Team Car only. No voice code, shared room PIN, QR confirmation, or independent safety-phrase check is required.
5. The invitation is destroyed only after approval. The approved device reconnects using its own protected identity until revoked.

Do not use a permanent room PIN, a multi-use team link, shared client certificates, exported private keys, copied `.pfx` files, certificate-warning bypasses, auto-accepted devices, or an invitation that grants publisher privileges. The Team-member choice is a separate explicit owner approval, not an entitlement carried by the link. The application should offer immediate per-device revoke and a deliberate later admin-transfer flow with fresh confirmation.

This intentionally makes the relay-mediated approval experience a trusted enrollment control-plane dependency: a compromised relay could present the owner with a malicious pending device for approval, but cannot independently forge the owner's signed membership policy or decrypt existing payload-blind data-plane traffic. Keep invitations short-lived, Viewer-only, one-use on approval, and revocable; show the requested role/capabilities prominently and never auto-approve a device.

Private device material must use platform-protected storage (Windows protected key storage / macOS Keychain when supported). It must never be persisted in the ordinary app settings file, captured in diagnostics, written to raw capture/history, included in a shareable link, or printed in logs.

#### Transport and relay posture

Remote teammates need an outbound relay path so joining the room does not require router changes. Every client makes an outbound authenticated encrypted connection; there is no inbound public listener on the publisher machine.

- Use modern TLS with strict certificate/hostname validation, prefer TLS 1.3, never allow plaintext fallback or obsolete protocol versions, and do not use 0-RTT application payloads because Bridge messages are stateful and replay-sensitive.
- TLS protects each client-to-service channel; pairing and per-device authorization still define who may receive a room stream. Use proven platform/standard cryptographic libraries rather than custom TLS or cipher construction.
- The recommended endpoint is a payload-blind relay: it routes room envelopes and minimal membership/connection metadata but cannot read, mutate, or retain team telemetry payloads. Sender authenticity and recipient payload validation remain end-to-end responsibilities.
- A relay-visible interim data plane is out of scope for the first remote release. Any later proposal to terminate telemetry payload protection at the relay must be treated as a material security/product change, documented honestly, and never described as end-to-end encrypted or payload-blind merely because client-to-relay links use TLS.
- Membership/revocation must be checked at connection time and enforced by the publisher when selecting recipients. A revoked device must stop receiving new snapshots without requiring other teammates to rotate a shared room secret.

TLS supplies authenticated, confidential, integrity-protected channels; it does not itself define room authorization or payload semantics. Current guidance encourages TLS 1.3 and strict modern configurations; retain an explicit compatibility decision if supported Windows versions require a carefully configured TLS 1.2 fallback. See [RFC 8446](https://www.rfc-editor.org/rfc/rfc8446.html), [RFC 9325](https://www.rfc-editor.org/rfc/rfc9325.html), and [NIST SP 800-52r2](https://csrc.nist.gov/pubs/sp/800/52/r2/final).

#### Exact endpoint-to-endpoint cryptographic construction

**Decision (2026-07-18):** use platform TLS twice, not a custom payload cipher, shared room password, HPKE envelope format, MLS group protocol, or a custom Noise implementation.

1. Every application opens an ordinary, hostname-validated outer `wss://` TLS connection to the Oracle relay. This protects the Internet hop and carries minimal control-plane metadata plus bounded opaque circuit frames.
2. The relay creates an unguessable, two-endpoint virtual circuit for each Active Publisher-to-Viewer pair. It preserves byte order, enforces frame/queue/time limits, and cannot attach a third endpoint. A `BridgeVirtualCircuitStream` adapts that duplex byte circuit to `Stream` semantics; it does not inspect inner bytes.
3. The Active Publisher acts as the inner TLS server and each Viewer as the inner TLS client. Both run .NET `SslStream` over the virtual circuit and require a certificate from the other endpoint. `SslStream` is deliberately used because it authenticates and encrypts over an application-supplied `Stream`; it is not limited to a direct TCP `NetworkStream`. See [SslStream](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream).
4. Each approved device owns a non-exportable ECDSA P-256 private key and a self-signed X.509 leaf certificate. The Owner's signed room policy allowlists the exact device SPKI fingerprint, device identifier, role/capability scope, and expiry. Inner certificate validation accepts a self-signed leaf only when its key, validity, key usage, and policy binding exactly match the current verified policy; an arbitrary self-signed certificate is never trusted. This avoids a shared private CA and makes per-device revocation a policy update rather than a certificate-file rotation.
5. Inner TLS uses `Tls12 | Tls13`, `RequireEncryption`, mutual certificate authentication, disabled renegotiation, and a dedicated ALPN identifier such as `tmr-overlay-bridge/1`. TLS 1.3 is preferred where the operating system supports it; Windows 10 commonly negotiates TLS 1.2 while Windows 11 supports TLS 1.3, so TLS 1.2 is the intentional compatibility floor, not a downgrade path. See [Microsoft's TLS guidance](https://learn.microsoft.com/en-us/dotnet/framework/network-programming/tls).
6. Disable `SslStream` TLS session resumption for V1.3 with the .NET `System.Net.Security.DisableTlsResume=true` runtime option. Do not send any Bridge application bytes until inner `AuthenticateAs*Async` succeeds; do not use TLS early data. .NET documents this runtime option specifically for `SslStream` session resumption. See [.NET networking runtime configuration](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/networking).
7. Immediately after mutual TLS, both endpoints exchange a length-bounded `BridgeChannelHello` inside the protected channel. It binds protocol major/minor, room, stream, session binding, owner-policy hash/epoch, publisher lease/epoch, endpoint roles, circuit identifier, and a fresh circuit nonce. A mismatch, duplicate, unexpected role, expired policy, or stale nonce closes the circuit before it can carry facts.

The Oracle relay sees only outer transport and the minimum circuit/control metadata needed to route and serialize leases. It cannot decrypt a `SectorPublication`, synthesize a valid inner peer, or turn a captured encrypted frame into a valid publication on another circuit. The publisher encrypts the same semantic snapshot separately for each Viewer; this is a deliberate small-team tradeoff for simple membership/revocation and established TLS behavior.

On Windows, create the device key with a persistent CNG key storage provider and non-exportable policy, then use that same key to create a short-lived in-memory self-signed `X509Certificate2` leaf for `SslStream`. Do not use an ephemeral private key, persist/export a `.pfx`, or rely on the Windows certificate store as membership authority; CNG supports an explicit non-exportable key policy. See [CNG key creation parameters](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.cngkeycreationparameters) and [CNG export policies](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.cngexportpolicies). The Linux relay holds only its normal outer web certificate/private key; it holds no room/device inner private key.

Validate this construction with loopback circuit tests before connecting Oracle: successful mutual authentication, an unapproved certificate rejection, policy revocation, circuit/hello mixup, stale nonce/lease, reordered circuit frames, size/backpressure limits, reconnect without resumption, and a publisher-to-many-viewer confidentiality test. Windows CI must prove TLS 1.2 compatibility; a Windows 11 runner may additionally prove TLS 1.3.

#### Wire format and compatibility

**Decision (2026-07-18):** use canonical CBOR for every V1.3 Bridge wire object: Owner-signed room policy, control-plane request/response, `BridgeChannelHello`, lifecycle/lease message, and `SectorPublication`. Do not use ad hoc JSON, a shared serialization of app/Core models, or a second signing-only representation.

- Use integer map keys with a published field registry. Required fields are explicit; optional/additive fields have stable keys and are ignored only when the receiving minor protocol version permits them.
- Serialize every signed object in canonical CBOR before signing/verifying it. The Owner policy signature is over those exact canonical bytes, not a parsed/reformatted object or a JSON rendering.
- Every reader is an untrusted-input reader: enforce a whole-message limit before decoding, known maximum map/array counts, nesting depth, text/byte-string length, finite numeric/range checks, required-field uniqueness, and rejection of duplicate/unknown required keys. Never deserialize directly into a live model, settings file, or polymorphic runtime type.
- Keep protocol major/minor/capability fields in the outer envelope and the inner hello. Major mismatch rejects before fact parsing; a minor mismatch uses the mutually supported capabilities and skips only documented additive fields.
- Canonical CBOR does not make application ordering safe by itself. Publication/session/lease epochs, circuit nonce, snapshot identifier, and monotonic sequence checks remain mandatory before a decoded fact group can be resolved.

Use the .NET `System.Formats.Cbor` primitives behind a small Bridge-owned codec layer with no reflection-based serialization. The layer owns the field registry, validation, canonical writer settings, and negative fixtures. This keeps payload projection intentionally explicit and makes malformed/future-version behavior testable.

Bridge versioning participates in the repository's data-contract snapshot discipline. The V1.3 snapshot must record the Bridge protocol major/minor, fact-schema version, canonical-CBOR field-registry version, supported capability set, and bounds. A change to Bridge facts, their CBOR keys/meaning, capability semantics, or durable Bridge configuration increments the relevant Bridge contract version and adds/updates its versioned snapshot, compatible reader/migration decision, and compatibility tests.

Do **not** use the raw iRacing capture/SDK schema version as the Bridge compatibility counter. A raw field may appear or disappear without changing the normalized Bridge projection; that updates capture evidence/projector tests but not the Bridge contract. Conversely, a Bridge fact/CBOR semantic change must bump the Bridge fact schema and snapshot even when the SDK schema is unchanged. The publisher's source schema hash/version remains envelope diagnostics/provenance only; protocol/fact-schema/capability negotiation determines whether a receiver may consume the payload.

#### Selected relay host: Oracle Cloud Always Free

**Decision (2026-07-18):** operate the first Bridge relay on an Oracle Cloud Always Free VM. This gives the product a small, always-addressable .NET relay with its own control-plane behavior, rather than shaping the protocol around a third-party pub/sub service. Oracle supplies up to two AMD micro VMs or an Arm A1 allocation equivalent to two OCPUs and 12 GB memory in the tenancy's home region, subject to regional capacity. See [Oracle Always Free resources](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm).

This choice is free infrastructure for a small team, not a production availability promise. Always Free capacity can be temporarily unavailable, and an idle instance can be reclaimed under Oracle's published criteria. Treat a relay outage as a normal no-remote-data condition: the receiver hides expired Bridge groups and local overlays continue to work. Do not generate artificial load merely to avoid reclamation; monitor health and recreate the relay from documented infrastructure configuration if necessary.

The VM is an operational host only. It is not a team identity provider, a telemetry database, or a decryption endpoint. It may see source IPs, connection timing, room/circuit identifiers, byte counts, device enrollment/control metadata, and encrypted outer transport; it must never persist telemetry payloads, raw captures, local history, private device keys, invitation secrets, or decrypted end-to-end traffic.

**Oracle setup runbook (operator-owned, before any public Bridge release):**

1. Create an Oracle Cloud tenancy in the intended home region, enable MFA on the owner account, set a billing alert/budget, and create a dedicated `tmr-overlay-bridge` compartment. Keep the tenancy account operated by the product owner; teammates never need Oracle accounts.
2. Check Always Free capacity in that home region. Prefer one Ubuntu LTS Arm A1 Flex instance initially sized at **1 OCPU / 6 GB RAM**, leaving free-tier headroom. If A1 capacity is unavailable, retry another availability domain later rather than silently provisioning a paid shape. The AMD micro shape is a fallback only for a very small relay because its published allocation is much smaller.
3. Create a VCN with one public subnet and a network security group. Allow inbound **TCP 443** only for the relay's outer TLS/WebSocket endpoint. Keep SSH disabled after bootstrap or restrict TCP 22 to the operator's fixed administrative IP; do not expose a database, remote desktop, metrics dashboard, or an app debug port publicly. Oracle's [instance creation guide](https://docs.oracle.com/en-us/iaas/Content/Compute/Tasks/launchinginstance.htm) and [network security group guidance](https://docs.oracle.com/en-us/iaas/tools/oci-cli/latest/oci_cli_docs/cmdref/network/nsg.html) are the authoritative console references.
4. Give the relay a stable, operator-controlled DNS name and obtain a publicly trusted certificate for that hostname. Clients must validate the hostname and certificate; an IP-address URL, certificate-warning bypass, or self-signed outer certificate is not a release configuration. Domain registration itself is not included in Oracle's free VM allowance.
5. Install the narrowly scoped relay as a non-root system service with automatic restart, OS security updates, resource limits, bounded structured logs, and a health endpoint available only through the host or restricted administration path. The production process accepts outbound client connections, serializes policy-authorized publisher leases, and forwards opaque, length-bounded virtual-circuit bytes only.
6. Store only relay operational secrets/certificate automation material in protected host configuration or OCI Vault. Keep private device keys on client devices and owner-signed room policy in the Bridge protocol; do not make a cloud secret or database the authority for team membership.
7. Configure availability/expiry monitoring and an encrypted, minimal configuration backup/runbook. Alerts must contain no room identifiers, invitations, payload data, or device fingerprints beyond what is necessary to operate the host. Test a clean replacement VM and DNS/certificate cutover before relying on it for an endurance event.

The future relay repository/deployment definition must make these controls reproducible. CI remains entirely local/loopback for protocol tests: it must not require an Oracle tenancy, relay credentials, or an Internet race session. A separate, manually enabled Windows integration stage can use the Oracle test host after deterministic CI passes.

#### Local/remote capability composition

Remote data is a separate receiver-side read model, never a deserialized `LiveTelemetrySnapshot`, a call to `ILiveTelemetrySink`, raw-capture input, local user-history record, or ordinary local settings value. Existing overlays may consume a composed read model with per-group provenance, freshness, and availability.

Every Bridge capability is a versioned, source-neutral **facts contract**. The publisher projects bounded normalized facts; the receiver maps its local telemetry and fresh Bridge facts to the same Core input shape, resolves the whole capability group, then runs its own Core model/calculator. A capability must not transport raw SDK frames, renderer/view-model output, another teammate's private history, or a precomputed strategy recommendation when the receiver can derive the result from the facts. This keeps local direct telemetry authoritative and lets future Core work improve local and Bridge-backed behavior together.

**Bridge boundary (2026-07-18):** Bridge is a one-way team capability source for a receiver that lacks the active in-car/enhanced-telemetry view. It is not a multi-source telemetry repair, reconciliation, or field-completion system. When a receiver has confirmed fresh direct in-car telemetry, it consumes **no remote live-fact group**—including race context, spatial/traffic, environment, and active team-car facts. A separately accepted track-map document remains a local asset selected by `TrackMapStore` quality rules; it is not live teammate telemetry and does not change this boundary.

Composition rules:

1. Bridge fills only explicitly named missing capabilities while the receiver lacks direct in-car/enhanced telemetry. The primary V1.3 gap is active-team-car direct telemetry for an out-of-car teammate.
2. When the receiver obtains confirmed fresh direct in-car telemetry, suppress every remote live-fact group immediately rather than selecting a local winner per scalar or per car.
3. An authenticated accepted lifecycle boundary—declared unavailable, driver handoff, garage/spectator transition, source error, tombstone, revoke, a locally confirmed session transition, or direct-local-source precedence—makes the affected group immediately unavailable to calculation. Core may retain the last accepted group only in its separate read state so an overlay can present a bounded, non-calculating delayed/unavailable state; it must never re-enter composition or be silently estimated after a hard invalidation. By contrast, a malformed, wrong-scope/session, capability-denied, replay-disabled, sequence-regressed, or lease-mismatched packet is rejected without changing the last accepted group's receipt, cadence, or terminal state. That prior group remains usable only for its normal receiver-clock freshness window; an invalid packet must not either replace it or poison it.
4. Do not arbitrarily blend individual scalars from different sources. Resolve coherent capability groups, and expose source/age status where a normal overlay could otherwise be mistaken for local in-car telemetry.

**Intentional field-coverage boundary (2026-07-18):** a partial local all-car field is not, by itself, a degraded-data signal. iRacing's user-selected **Max Cars** and connection/bandwidth choices can intentionally restrict which opponent positions reach a client; the transmitted subset may change as the player moves through the field. The SDK's declared `CarIdx` array capacity likewise does not prove which cars are currently transmitted. Bridge must never infer consent to fill, union, or silently replace missing local cars from `LiveCoverageModel` counts, roster counts, array slots, or a peer's broader field snapshot.

V1.3 therefore has **no automatic remote whole-field augmentation for an in-car receiver**. This prohibition is distinct from an explicitly accepted map asset, which is a separately validated local document rather than live car telemetry. If a future product pass establishes a compelling use, it must be an off-by-default, plainly labelled, per-overlay **Team Field** mode with a separately granted capability and explicit user consent. It would select one atomic remote field presentation for that overlay; it must not merge remote rows into the normal local field, alter safety/radar behavior, or override direct local active-team-car facts.

**Open exception research — timed-race Fuel V2 leader witness:** the only candidate reason to revisit this boundary is a demonstrable strategy error when a deliberately limited local feed omits the *overall leader*. Timed-race lap-budget design uses the overall leader's progress and pace to determine the race finish event; without that evidence, [Fuel Calculator V2](fuel-calculator-v2.md) already classifies the result as `timed-live-clock-no-leader-progress` with lower confidence and must not use it for aggressive fuel/stop-deletion advice. Before creating any Bridge exception, collect paired controlled captures with the same timed/multiclass race at low versus full Max Cars/connection settings and compare: published laps-remaining/fixed-lap sources, leader presence/progress/pace, calculated strategy laps remaining, confidence band, reserve, and actionable recommendation. If the result is not materially different, retain the existing no-augmentation rule. If it is material, design only a separately consented, fuel-specific leader-witness capability with its own provenance/quality tests; do not import a broader remote field or merge car rows.

First remote-release capability matrix:

| Tier | Capability group | Content | Source and safety rule |
| --- | --- | --- |
| Essential | Active team-car facts | Active-driver/source state, team-car progress, driver-change/pit state, current fuel, capacity/rules, accepted clean-burn evidence, and repair/service facts | Publish only while the source is genuinely active/in-car. The receiver runs its own Fuel/Pit Core calculations; publisher strategy plans and private history do not cross the Bridge. Tombstone on driver change, garage/spectator transition, session change, or staleness. Never infer teammate fuel. |
| Likely, capture-confirmed | Session and environment facts | Session phase, flags, clock, track/session conditions, weather, track state, and rules | Add only after paired in-car/off-car captures prove an actual teammate capability gap. Lower-risk, session-scoped, freshness-bounded facts; receiver applies its own presentation and availability rules. |
| Research-gated | Overall-leader witness / field context | Narrow overall-leader progress/pace evidence first; broader class/position/progress/timing rows only if a concrete use survives capture review | No automatic in-car augmentation or row merge. The Fuel V2 leader-witness experiment is the only currently identified candidate. A broad field capability needs its own product/privacy/evidence decision. |
| Research-gated | Spatial/traffic facts | Semantic track position, relative car state, occupancy, pit/on-track status | Never alters in-car safety/radar behavior. Add only if real off-car needs prove a safe, cadence-appropriate use; keep separate from renderer geometry. |
| Separate opt-in asset | Map advertisement and accepted transfer | Local map identity, compatibility hash, quality, and later the explicit one-time asset offer | The receiver first resolves a matching local asset. A later accepted transfer is stored/selected as a local `TrackMapStore` document, not live telemetry. |
| Deferred | Identity labels | Driver/team names, car numbers, iRating, licence, account/team identifiers | Do not define or negotiate until a specific observed user-facing need passes a privacy/product review. |

The intended Core composition seams are:

```text
local normalized facts ─┐
                        ├─ capability-group resolver ─> receiver Core model/calculator ─> existing views
fresh Bridge facts ─────┘
```

For a receiver without direct active in-car telemetry, Bridge active-team-car facts feed the same Fuel V2 inputs as local facts. Capture-confirmed session/environment facts may feed the corresponding receiver Core inputs; field and spatial consumers remain research-gated. Map advertisement feeds a local map registry. Once direct in-car telemetry is confirmed, all remote live-fact groups are suppressed. An accepted remote lifecycle boundary or freshness expiry removes the relevant group as unavailable—not partially mixed with a different source. A rejected session/epoch/publisher validation failure instead leaves the prior accepted group subject to its ordinary receiver-age policy.

**Freshness composition decision (2026-07-18, implementation slice 2026-07-19):** the receiver Core retains each last accepted Bridge capability group in a Bridge-specific read state with its provenance, receipt time, publication/session/lease/sequence identity, cadence observations, and terminal admission reason where applicable. Sender wall-clock time is diagnostic provenance only; it must not be the receiver's age clock. The authenticated receiver ingress now takes an injected monotonic receiver clock; the production implementation anchors a diagnostic UTC origin once and advances all pipeline receipt/observation timestamps only with `Stopwatch` elapsed time, so host wall-clock rollback cannot extend a current window. A future remote host must use this ingress/clock boundary rather than supply ad hoc wall-clock values. This state remains separate from `LiveTelemetrySnapshot`, `ILiveTelemetrySink`, local history, and capture input.

Core supplies one clock-correct freshness/availability view, including immediate hard invalidation for an accepted tombstone/unavailable lifecycle state, revoke, a locally confirmed session transition, or direct-local-source precedence. A rejected source/session/lease mismatch or sequence regression leaves the prior accepted state intact and subject only to its normal receiver-clock age policy; it is diagnostic input, not a remote kill switch. Core does not impose one presentation timeout on every overlay. Each Core consumer instead declares and tests its own policy against the shared state: for example, Fuel may calculate from a current group, hold its last complete calculation during a short delayed window without reinterpreting facts, then show its documented unavailable state; a session-context view may retain a different non-calculating stale presentation. No consumer may bypass the capability-group resolver, recombine stale remote facts with local ones, or derive age from renderer/browser clocks.

The current Fuel source seam rechecks the receiver receipt against the composition-provided current window at calculation time, accepts only `Live` remote facts, and accepts direct-local plus remote candidates together so direct-local precedence cannot be bypassed through a remote-only calculator. Remote Fuel consumes no local history, race/session, or stop-plan inputs; its first bounded output is current fuel, accepted burn, and range only.

**Initial Fuel presentation policy:** while remote facts are current, Fuel remains visually quiet and the Bridge tab remains the persistent provenance surface. During the Fuel-specific held window, freeze the last complete calculation and add only a subtle delayed/team-source age signal. After that policy expires—or immediately after a hard invalidation—do not show stale numeric strategy/fuel output; retain a compact unavailable state rather than silently moving or removing the overlay. This presentation is a Fuel policy over the shared Core state, not a Bridge-wide expiry rule.

The initial field projection must not include raw `LatestSample`, iRacing SDK arrays/F2/estimated-time buffers, driver/team names, car numbers, user/team identifiers, iRating, licence, local display settings, paths, logs, raw captures, YAML/session-info files, private diagnostics, history, tokens, or credentials. Use session-scoped opaque car identifiers for logic. Any later identity-label capability needs a concrete observed product use plus an explicit privacy/product decision.

#### Snapshot, versioning, and cadence contract

V1.3 starts with bounded, compact full snapshots, not deltas. A full snapshot on join and at every sector boundary makes reconnection, loss, compatibility, and diagnostics straightforward.

Every envelope must carry at least:

- Bridge protocol major/minor version and supported capabilities.
- Non-authoritative app version/schema hash for diagnostics.
- Room/stream opaque identifiers, publisher device identity and lease/publication epoch, session identity, session epoch, canonical snapshot identifier, monotonic sequence, source mode (`live` or explicitly test-only `raw_capture_replay`), sector/lap context, publication time/age, and bounded payload size.
- Sender integrity/authenticity evidence appropriate to the selected relay trust model.

Compatibility policy:

- Major protocol mismatch: reject safely without attempting to parse the payload.
- Normal V1.3 schema increments are additive and backwards-compatible: CBOR keys are never reused or reinterpreted, a newer sender negotiates each peer's supported minor version/capabilities and omits unsupported additions, and older bounded readers skip documented optional fields. A missing new field preserves the older, lower-confidence behavior rather than breaking a calculation.
- A semantic rewrite or removal requires a new major version and an explicit incompatibility/migration decision. A security incident may still withdraw support for an unsafe old version.
- Schema hash/app version: diagnostic only; never a substitute for protocol/capability negotiation.
- Unknown capability, malformed value, duplicate/out-of-order sequence, invalid epoch, oversized message, or unsupported source mode: reject that message before it changes previously admitted composition state, and surface a safe health reason. Authenticated lifecycle controls (revoke/tombstone/direct-source precedence) are the only paths that may invalidate retained facts.

Cadence policy:

- **Decision (2026-07-18):** publish one bounded, complete, atomic `SectorPublication` at every sector boundary. It carries all mutually dependent V1.3 fact groups from one compatible capture/session/publisher-lease point; it is never a fuel-only ping. A joining viewer may receive one current complete snapshot immediately, then follows sector cadence. A lap boundary is naturally included when it is also a sector boundary.
- Do not add a parallel one-second fuel/pit heartbeat in V1.3. The intentional product behavior is data that is at most approximately one sector old, rather than apparently live data assembled from independently timed groups.
- Send immediate, bounded lifecycle/control messages only when eligibility or validity changes: driver handoff, session change, garage/spectator transition, disconnect, revoke, and tombstone. These messages may mark a remote group unavailable but must not update a subset of telemetry facts or create a partial calculation.
- Every remote-derived capability retains source mode, source device, sector/lap context, and receiver-observed age. The exact visual treatment can evolve, but the Bridge tab and any view that could otherwise be mistaken for direct local telemetry must be able to present this provenance. Core retains the shared cadence evidence and hard-invalidates unsafe groups; each consumer applies its tested cadence-appropriate current/held/unavailable policy rather than extrapolating after its own expiry.

#### Track-map assets and retained data

Built track maps are potentially useful team value, but are not sector-cadence telemetry payloads. V1.3 advertises a map identity/hash/quality so a receiver can determine whether it already has a compatible local asset.

**Design direction (2026-07-18):** if map transfer is added, it is a one-time, optional, publisher-to-receiver asset exchange, not an automatic room sync, cloud-retained asset, or per-lap/per-sector publication. The publisher must opt in to offer one specific map identity/hash; each receiver independently enables map offers and explicitly accepts the offered version before it is sent and cached locally. A matching cached hash must suppress a repeat transfer. Replacement, retry, or a later improved map requires a new explicit offer/accept action. The relay forwards the end-to-end protected bytes but stores neither map nor telemetry.

After explicit acceptance, a Bridge map must be seamlessly usable by the existing Track Map overlay: the importer validates/quarantines it, then atomically adds it to an app-owned accepted-Bridge cache (for example `%LOCALAPPDATA%\\TmrOverlay\\track-maps\\bridge`) as a `TrackMapStore` candidate. It must not fake an IBT input or take a renderer-specific route; `TrackMapStore` remains the single selection path for native and localhost renderers. Keep this cache distinct from locally generated `track-maps\\user` documents so diagnostics retain truthful provenance and a revoked/deleted Bridge asset can be removed precisely. Select among complete local, accepted-Bridge, and bundled candidates by the existing quality rules: higher confidence first, then fewer missing bins. An accepted Bridge map may fill a missing/incomplete map or replace a genuinely worse map, but it must not displace a better local map; when quality is equal, prefer the local map rather than a newer remote copy. The Bridge-map consumption setting is separate from the existing `track-map.build-from-telemetry` setting.

The eventual import path must use numeric-only structured validation, a bounded transfer and vertex count, content hashes, quarantine, app/track compatibility metadata, user approval, and no executable/path/capture import behavior. V1.3 starts with a **2 MiB maximum accepted asset** and a **25 MiB accepted-Bridge-map cache**; these cover the measured team-map range while keeping transfer and retention conservative. It must reject a map before it becomes a runtime candidate; it must never silently replace a receiver's local map. Transfer encoding and product timing remain deferred until team testing establishes the value.

Future durable Bridge configuration, when needed, belongs in its own versioned app-owned file such as `%LOCALAPPDATA%\\TmrOverlay\\settings\\overlay-bridge.json`. It should contain only configuration version, opaque room/device identifiers, display labels, public-key fingerprints, consent/role/scope, and safe expiry metadata. Private keys stay in OS-protected storage. No payloads, peer telemetry, raw captures, history, secret invitation values, or persistent peer network addresses belong there. Corrupt or future-version configuration fails closed.

The currently implemented Overlay Bridge settings tab is intentionally inert/read-only: unavailable, disabled, no listener, no pairing, no credentials, no persistence, and no telemetry export. It is the UI/evidence starting boundary, not an implied operating transport.

**Local validation workbench decision (2026-07-18, refined 2026-07-19):** before any Oracle work, add a developer-only browser-review fixture workbench with independent producer and consumer documents (which may be viewed side by side or in separate browser tabs). Its initial packs are explicitly labelled `synthetic-contract-fixture`; the separate Core loopback tests prove canonical CBOR encode/decode, TLS virtual circuits, and receiver admission. The static workbench must not claim that its browser data is an emitted production payload until a Core fixture exporter produces and provenance-binds those packs. Static browser JavaScript does not decode CBOR, use `BroadcastChannel` or exchange `postMessage`, retain shared producer/consumer state, connect a socket, call a Bridge API, or use `/api/snapshot`.

The separate route family `/review/bridge/local/*` is a developer-only two-browser workflow check, not an extension of the static workbench. It exchanges only `synthetic-browser-simulation-fixture` envelopes through same-browser-origin `BroadcastChannel`, with no storage, socket, app API, Core execution, live telemetry, capture, room secret, invite, pairing, cloud relay, or network connection. It is not production, Core, CBOR, TLS, relay, or transport evidence. The receiver displays each fixture's expected Core priority decision rather than evaluating it. Its deterministic cases prove the review labels for current remote, held remote, expired remote, direct-local precedence, tombstone, session mismatch, and sequence rejection. Expired and terminal results retain `Remote Bridge` provenance while withholding all facts from calculation; `None` is reserved for no accepted fact group. A session/sequence rejection itself provides no fields and does not refresh receipt age; a previously accepted remote group remains Current/Remote while its original receipt is still fresh, then follows ordinary held/expired policy. The test suite must assert that remote facts are atomic and never scalar-merged with local telemetry. The workbench and this simulation remain outside shipped overlay assets and localhost/OBS routes, and leave the inert Settings tab truthful.

#### Implementation and validation plan

1. **Record the design and threat model.** Keep this proposal, a concrete protocol/threat-model document, and a capability/redaction matrix aligned before network code. Preserve the selected payload-blind relay boundary; then lock the identity-label policy, room ownership transfer, exact end-to-end cryptographic implementation, and supported Windows TLS baseline.
2. **Build pure contracts and projection tests.** Add the Bridge envelope, protocol/capability declarations, source-neutral facts DTOs, redactor/projector, group provenance/freshness, receiver-side remote state, and capability resolver. The projector requires an already-normalized live `LiveTelemetrySnapshot.Models` graph; it does not invoke the legacy raw-sample fallback, and it never exports renderer output, private history, or strategy conclusions. Clean-burn evidence is additionally scoped to the publisher controller's current confirmed eligibility epoch: a handoff that begins mid-lap waits for the next wholly completed lap before any burn sample can export, and a new publisher begins with no exported burn samples. Prove that identical local and Bridge fact inputs yield identical receiver Core calculations.
3. **Prove replay composition offline.** Use `ReplayTelemetryHostedService`, `RawCaptureSemanticReplayReader`, and the existing replay/export tools to emulate a Windows publisher and one or more receiver sessions. Exercise sector-boundary atomic publications, immediate lifecycle invalidation, coordinated handoff, outgoing-publisher crash/lease expiry, delayed or conflicting claims, stale data, session mismatch, unsupported schema, invalid payload, and receiver local-source precedence.
4. **Add deterministic CI security/integration coverage.** Run pure mapper/redaction/schema tests plus loopback transport tests using synthetic fixtures and throwaway certificates. Test one publisher/many viewers, invitation expiry/reuse rejection, per-device approval/revoke, role enforcement, replay-source gating, sequence/epoch rejection, size/rate limits, and safe diagnostics redaction. CI proves deterministic protocol behavior, not real router/firewall/keychain/LAN behavior.
5. **Implement room configuration and pairing UX.** Add owner/device/role state, one-time Viewer-only invite links, explicit approval, revocation, safe diagnostics, and Settings native/browser evidence. Keep all network endpoints disabled until the user enables a room explicitly.
6. **Implement the selected relay transport.** Deploy the payload-blind .NET relay to the Oracle Always Free host using the runbook above. Use outbound connections only, enforce device authorization/capability negotiation, and keep source/age/provenance visible. Add full Windows build/screenshot validation and a real Windows publisher to separate monitor/client test before broad teammate testing.
7. **Validate live team races deliberately.** Capture enough in-car/off-car/driver-swap/pit/spectator data to prove the rules iRacing imposes. Do not use remote data to fill an unproven capability or silently relax a local overlay's in-car safety gate.

Preserve the PR Windows build-publish workflow throughout V1.3 so testers can download WIP installer artifacts. Browser review remains the local development surface, Windows native remains the production/iRacing and screenshot gate, and localhost remains strictly an OBS route rather than Bridge transport.

### v1.4 - Fuel Calculator V2

Goal: rebuild fuel strategy around team-stint evidence instead of stitched scalar estimates.
Detailed design notes now live in `docs/fuel-calculator-v2.md`, starting with
the Race Lap Budget Quality Gate for timed-race lap estimation.

Likely scope:

- Combine local measured fuel windows, team/focus progress, completed stint lengths, pit/service history, max-fuel constraints, and source labels.
- Reject impossible stint rhythms when current-session evidence and history disagree.
- Treat tire/repair/pit-service/setup-change evidence as input to strategy but avoid command-capable pit controls in this branch.
- Treat incident-count increases as suspected-damage candidates only. Confirm later with repair timers, fast-repair counters, or pit-service evidence when available, and estimate pace loss from post-event clean laps while controlling for fuel, tire age/compound, wetness, traffic, pit-out laps, and driver. Gap To Leader can eventually show timeline markers and pace-loss context, while Fuel can consume the simplified repair/unscheduled-stop consequence.
- Keep user-facing strategy recommendations conservative until enough teammate race data supports them.
- Use Gap To Leader, sector comparison, and stint laptime analysis as supporting model inputs for Fuel Calculator V2 rather than standalone v1.4 product surfaces.
- Rework gap-to-leader and gap-to-class behavior around race/session semantics where that evidence explains pit windows, pace loss, stint rhythm, or fuel feasibility.
- Add sector comparison and stint laptime analysis only after model-v2 timing contracts and replay evidence support them.
- Keep source/evidence UI available because these products derive meaning from telemetry rather than simply displaying direct values.
- Use replay and live diagnostics to validate edge cases before making advice prominent.

### Proposed follow-up - Shared Overlay Chrome And Race Context

Goal: replace the current single time-remaining header and intentionally empty
footer with a small, typed, cross-surface chrome contract. It should make an
overlay easier to read in context, not turn every overlay into a configurable
dashboard.

Current state and product decision:

- `HeaderItems` already carries the browser/localhost shape, but native reduces
  chrome to one text string. `ShowHeaderStatus` and `ShowFooterSource` are
  deliberately dormant, so the old status/source controls must not be revived
  as generic telemetry pickers.
- iOverlay demonstrates that header/footer slots are valuable, while RaceLab
  demonstrates compact decision-specific blocks and team-fuel context. TMR
  should take the slot idea, not copy either product's broad arbitrary-field
  configuration.
- Normal telemetry overlays stay quiet: source, confidence, and freshness stay
  diagnostic/manifest evidence unless the value is unavailable or derived.
  Fuel, Gap, and future strategy analysis may use a compact exceptional footer
  when it changes the meaning or safety of advice.

Likely scope:

- Add a Core-owned `OverlayChromeContext`/composer that maps one completed
  `LiveTelemetrySnapshot` plus resolved settings into typed, ordered chrome
  items for native, localhost/OBS, and browser review. Renderers must not
  independently choose their own facts or fit rules.
- Start with a constrained catalogue: session clock, normalized race phase,
  and a safe race-lap-budget item. The budget must promote the existing
  `LiveRaceLapBudget` source/confidence contract rather than display a bare
  estimated number. Do not expose raw `SessionState` values as product copy.
- Permit only descriptor-approved slots, normally at most two compact header
  items. Use analysis-only footer items for an actionable basis/degraded state,
  such as live versus qualified historical fuel evidence; do not show a
  permanent generic "source" footer on ordinary telemetry overlays.
- Replace dormant header-status/footer-source setting rows with additive,
  session-scoped keyed options for the approved slots. Preserve existing user
  settings and remove obsolete keys through the migrator; this is a settings
  contract change only if the persisted shape itself changes.
- Make rendered chrome presence, not merely an enabled option, drive native,
  localhost, and OBS recommended height. Put slot counts, lanes, fitting, and
  footer reserve geometry in the shared geometry contract.
- Add deterministic fixtures for pre-green/countdown, active timed race,
  fixed-lap race, checkered/degraded clock, and analysis-source fallback. Each
  must prove visible text and absent stale/misleading chrome across the three
  product surfaces.
- Keep `SessionTimeRemain`, finite `SessionLapsRemainEx`/`SessionLapsTotal`,
  race progress/projection, local fuel/pit state, timing, and weather as the
  initial data sources: they are already captured and represented in Core.
  Capture multi-pace-start and post-checkered windows before promoting any new
  phase mapping. No new iRacing SDK field is required for this first pass.

Explicit non-goals:

- No generic 32-field picker, expression language, user-authored layout
  builder, Overlay Bridge, or automatic session-layout switching.
- No permanent confidence/source chrome on straightforward telemetry windows.
- No service-overlap or pit-duration claim from `DCRuleSet` alone; it remains
  provenance until observed timing evidence proves the model.

### v1.5 - Track Map Expansion And QA

Goal: improve the v0.11 Track Map implementation with better assets, status reporting, and map-quality workflows after the basic local generation path has real usage.

Likely scope:

- Continue bundled-map QA as more `.ibt` sources are vetted; the current committed asset set is schema v2 and sector-capable.
- Expand settings/support status around current map source, quality, last generation result, and manual rebuild/replace actions.
- Add deterministic screenshot states for placeholder, preview/low confidence, high confidence, stale markers, and pit-lane marker placement.
- Improve pit-lane-aware marker placement when live telemetry exposes a reliable pit-lane progress signal.
- Use iRacing/Data API or other official/reference map sources only as QA references unless licensing and product rules justify bundled assets.

### v1.6 - Streaming And Broadcast Overlays

Goal: let the app support broadcast-style surfaces without coupling chat or web/widget rendering to the Windows collector.

Likely scope:

- Expand the current Streamlabs-widget localhost source and public Twitch channel native/localhost support into richer Twitch/YouTube chat overlays as a separate stream-facing feature set.
- Keep chat auth, tokens, moderation, reconnect behavior, and rate limits isolated from iRacing telemetry.
- Keep localhost stream overlays on the local `LocalhostOverlays` path unless they intentionally need peer data.
- Add deterministic offline preview states for chat-only and mixed telemetry/chat overlays.

### v1.8 - Overlay Builder And Designer Tooling

Goal: move toward configurable layouts only after the primitives and bridge contracts are stable.

Likely scope:

- Start as a local development/designer tool for arranging simple telemetry widgets, choosing shared theme tokens, and exporting deterministic previews.
- Generate or validate layouts against readability, content/header/footer session gates, stale-state handling, screenshot validation, and performance rules.
- Treat exported layouts as development artifacts that can inform V2.0 user-facing layout profiles, not as a full in-app profile manager yet.
- Keep production overlays hand-authored until generated layouts can meet the same quality bar.
- Treat DDU-style builder research as primitive/layout work, not as a reason to collapse purpose-built overlays into one configurable mega-widget.

## Suggested V2.X Roadmap

### v2.0 - Layout Profiles And Engineer Workspace

Goal: add scenario-specific overlay layouts plus a dedicated race engineer/spotter mode after the core app and first analysis products are stable.

Likely scope:

- Add named layout profiles for scenarios such as practice, qualifying, race, endurance stint, engineer/spotter, and broadcast review.
- Let a profile own overlay visibility, monitor/position/size, scale, opacity where supported, session gates, and per-overlay settings so a qualifying layout can differ from a race layout without hand-editing every overlay.
- Start with explicit user-selected profiles, then consider session-aware suggestions or switching once model-v2 session state and role state are reliable enough.
- Version profile files and migrate them like other AppData schemas; missing monitors or changed screen resolutions should fall back to a readable default layout instead of losing the profile.
- Validate saved profiles with screenshot and performance rules so a layout cannot silently produce unreadable tables, off-screen overlays, or too many expensive views.
- Start read-only: pit service state, fuel/repair/tire choices, stint/fuel analysis, driver-control context, team-car status, and useful spectator telemetry.
- Treat this as a mode/workspace, not just another tiny overlay. It may compose several approved widgets into a generated engineer layout once overlay-builder primitives are mature enough.
- Add an explicit pit-command service design before any simulator writes.
- Validate iRacing command behavior for active-car, teammate, spectator, and driver-swap states before promising remote/team control.
- Keep command-capable controls gated, obvious, and disabled by default if they ever ship.

### v2.N - VR Renderer / Headset Client

Goal: add VR support only after the desktop app, analysis products, model-v2 contracts, overlay bridge, and release/update path are stable enough to support a separate renderer.

Likely scope:

- Build VR as a dedicated renderer/client using compact model-v2 state through Overlay Bridge or a future snapshot boundary.
- Keep the Windows tray app as the telemetry, settings, storage, diagnostics, update, and release owner.
- Start with sparse local overlays: flag status, blindspot/radar warnings, and compact relative.
- Keep dense standings tables, gap graphs, strategy grids, long diagnostics, and chat-heavy surfaces desktop-first until they have a VR-specific interaction model.
- Treat VR frame budget and comfort as hard product requirements, not style polish. Avoid disk IO, JSON parsing, history lookup, network calls, image decode, or avoidable allocations in the render loop.
- Validate rendering at headset refresh targets before exposing it to teammates.

## Supporting Topic Notes

### Fuel Strategy V2

Rebuild strategy around a team-stint model rather than stitched scalar fuel. The model should combine local measured fuel windows, team/focus progress, completed stint lengths, pit/service history, max-fuel constraints, and explicit measured/model/source labels.

Do this before trusting time-saving stint suggestions. Strategy output should reject impossible or misleading stint rhythms when current-session stints and historical evidence disagree with a shorter suggestion.

### Local In-Car Radar V2

Keep the first radar v2 path simple by wiring it entirely to the local player while the user is in the car. In that mode, `CarLeftRight` and physically placed local proximity can be treated as direct telemetry for a compact warning surface instead of a broad focus-relative analysis product.

Hide or degrade the local radar when the user is not in the car, is spectating, is in replay/garage, or when the local-player telemetry needed for side/proximity display is unavailable. Do not try to explain teammate/spectator focus in this simple overlay. The current live proximity slice follows that rule by suppressing explicit non-player focus and pit/garage contexts.

Windows Car Radar now follows this v2 path by reading `LiveTelemetrySnapshot.Models.Spatial` for local side occupancy, physically placed local cars, and multiclass warning state. Timing-only nearby cars remain available to Relative and diagnostics, but they do not draw radar targets. The legacy `LiveProximitySnapshot` remains as an internal compatibility/diagnostic slice until parity and diagnostics no longer need it.

Post-session radar calibration now has a car-scoped history scaffold for clean `CarLeftRight` side-window durations and identity-backed body-length estimates, including useful `SessionState = 3` pre-grid rows where cars are paired on the way to the grid. Live radar uses exact bundled car specifications first, trusted user calibration for unknown cars second, and low-confidence bundled estimates only as fallback. Local IBT inspection did not expose car length, width, wheelbase, or similar dimension fields, so the bundled spec catalog is keyed by `CarID`/`CarPath` and learned calibration stays conservative.

### Radar Focus And Multiclass V2

Treat non-local focus, teammate focus, spectator mode, and multiclass warning as the advanced radar branch. Move those cases to model-v2 focus-relative evidence. Keep `CarLeftRight` local-player scoped, suppress or relabel it for non-player focus, and make teammate/team-car focus states explicit.

This branch should also define what the radar displays when spatial progress is missing but timing rows are valid.

Keep the collector looking for examples instead of dropping the evidence. `live-overlay-diagnostics.json` now records local-only radar suppression, pit/garage unavailability, local progress-missing frames, raw side signals suppressed for non-player focus, side-without-placement frames, timing-only placement rows, spatial placement rows, and multiclass approach frames so real captures can drive the advanced branch.

### Gap Graph V2

Split race-position gap behavior from practice/qualifying/test timing behavior. Race sessions can use leader/class gap semantics; non-race sessions need a separate timing mode or should stay hidden by default.

Improve readability for multi-lap gaps by separating leader-gap context from local-battle deltas, using lap-aware scaling, or moving threat/leader interpretation into future relative/standings/strategy overlays.

### Position Cadence And Timing Tables

Use raw-capture and live-overlay diagnostics to confirm whether `CarIdxPosition` and `CarIdxClassPosition` update intra-lap often enough for standings/relative overlays. The same diagnostics now count live lap-delta channel availability and best-effort sector-boundary intervals derived from session-info sectors plus `CarIdxLapCompleted`/`CarIdxLapDistPct`. If confirmed across enough sessions, promote position cadence, lap-delta readiness, and sector timing into explicit model-v2 timing-table assumptions.

### Session Bootstrap And Car Coverage

Treat mid-session joins as a first-class model-v2 availability case. The app should assume raw frame history starts when the local SDK connection starts, but current session context can still exist immediately through session YAML and current `CarIdx*` rows: roster, car classes, event/session metadata, current standings/result snapshots, completed laps, best/last laps where exposed, current session clock, and current track position for transmitted cars. A future diagnostics pass should compare a known mid-race join against a full-session capture and label which fields are real current-session context versus local-observation-only history.

Treat user-configured iRacing car coverage limits as a separate model-v2 completeness signal. Session YAML can describe the entered field, while live `CarIdx*` arrays may only carry currently transmitted cars. Standings, relative, gap, and post-race analysis should not silently treat missing live rows as retired or unknown competitors. Model v2 should expose roster count, live-row count, rows with timing, rows with spatial progress, missing-row reasons, and whether each overlay is showing full-field standings, nearby transmitted cars, or a partial mixed view.

### Parked Mac Overlay Replay

The deprecated mac harness records live overlay diagnostics from mock/demo snapshots, including the four-hour preview and capture-derived radar/gap demos. This is no longer the preferred replay direction. Future capture replay work should feed browser review and localhost first, then use Windows/native validation for product behavior.

Any replay provider should be a development tool only. It should read existing captures, skip or downsample aggressively, and avoid changing the Windows collector/runtime path.

### Browser And Windows Screenshot Parity Validation

Browser review is the fast local design and screenshot surface, localhost is the OBS/browser-source route surface, and Windows is the production/iRacing runtime. The browser-review screenshot generator captures `/review/app` and `/review/overlays/<id>` into `artifacts/browser-review-screenshots`. The localhost screenshot generator captures `/overlays/<id>` into `artifacts/localhost-screenshots`. A local `--surface all` run writes the combined review artifact to `artifacts/browser-localhost-screenshots`, but CI still validates browser review and localhost as separate jobs. The Windows-only screenshot generator renders the real WinForms forms with deterministic telemetry fixtures and uploads the resulting contact sheet plus per-state PNGs as GitHub Actions artifacts.

Use browser review, localhost, and Windows artifacts together as the parity gate. Browser screenshots prove local review layout and JavaScript behavior, localhost screenshots prove OBS route coverage from the same assets, and Windows artifacts prove the production forms still render, size, arrange, and behave under the WinForms runtime. The parity set should cover settings tabs plus the current production overlays: standings, fuel calculator, relative, track map, flags, session/weather, pit service, inputs, radar, gap to leader, and stream chat, with app status validated through Support and Garage Cover validated through its localhost route.

Keep the fixtures isolated from local history, app data, raw captures, and real machine paths. If a Windows screenshot state needs live telemetry, build it from normalized `LiveTelemetrySnapshot` data with explicit fixture values. If a future overlay needs replay evidence, add that through a separate capture-replay branch rather than letting the screenshot generator read private capture directories.

Use the parity artifacts to identify which visual differences are intentional platform rendering and which should become shared tokens. The likely shared set is color roles, title/status/table font sizes, row heights, padding, border opacity, state tones, graph grid alpha, and empty/error/waiting treatment. Font parity should start with a fallback policy rather than a bundled font or user-facing font picker: native defaults to `Segoe UI`, localhost follows the resolved app theme/CSS stack, and both should keep matching sizes/weights/line heights closely enough for review. If the screenshots still drift after token cleanup, evaluate bundling an OFL font such as Inter as a separate asset/licensing change.

### IBT-Derived Track Map Store

v0.11 pulled the first reusable derived-map path into the product branch. `TelemetryCaptureHostedService` can ask `IbtTrackMapBuilder` to derive compact track geometry after successful IBT analysis, and native/localhost Track Map overlays consume the result through `TrackMapStore` rather than reading `.ibt` files directly.

Generated user maps live in app-owned local storage, outside the iRacing telemetry folder and outside retention-managed capture directories. `Storage:TrackMapRoot` defaults under `%LOCALAPPDATA%\TmrOverlay\track-maps\user`, with user-discovered maps separated from bundled/baseline maps.

The first implementation keeps source `.ibt` files external and persists only compact derived geometry: schema version, generated time, track identity, source/provenance summary, quality metrics, coordinate-system metadata, and a resampled closed polyline in local meter coordinates with lap-distance percentages. Prefer normalized local coordinates over raw latitude/longitude in the reusable map file unless raw geographic values are explicitly needed for diagnostics.

Keep future work behind `IbtTrackMapBuilder` and `TrackMapStore` instead of extending overlays to read IBT files directly. The builder should continue selecting clean complete laps, filtering pit/outlap/noisy samples where possible, converting `Lat`/`Lon` to a local tangent-plane coordinate system, smoothing/resampling/simplifying the line, scoring coverage and closure quality, and merging only when a new source improves an existing map for the same track identity.

The remaining roadmap is hardening and asset QA: richer current-map status, manual rebuild/replace UX, continued bundled-map review from vetted sources, deterministic screenshot states for confidence/stale/pit-lane cases, and pit-lane-aware live marker placement when reliable live progress is available. The overlay should keep treating an IBT-derived map as the learned driven line for that track/config, not as official track boundaries.

### Uniform Model V2 Migration

Core overlays now consume completed `LiveTelemetrySnapshot.Models` where promoted contracts exist. Compatibility slices remain useful for diagnostics, older snapshots, and behavior stability, but they should not become the preferred path for new reusable telemetry fields.

Keep migration additive:

1. Move one clearly bounded consumer to completed model inputs behind tests.
2. Keep legacy slice fields stable until no production surface depends on them.
3. Compare browser review, localhost, Windows artifacts, and captured sidecars before removing old overlay-local interpretation.

### Overlay UI/Style V2

Model v2 does not standardize visual code by itself. Treat overlay UI/style v2 as the presentation language for model-v2 telemetry first, with evidence/source UI reserved for stale, unavailable, modeled, or derived values.

The 0.18.4 branch note is historical. That branch fixed blocking Windows validation issues found in screenshots and diagnostics: invisible/topmost overlay input behavior, clipped settings component crops, too-short Session / Weather and Pit Service windows, and blank Fuel Calculator rows. Future style work should be a deliberate V1.x or V2 pass with side-by-side browser review, localhost, and Windows screenshot evidence.

The alignment is:

- Data Model V2 defines normalized telemetry: stable rows, session context, direct iRacing values, availability, source, freshness, quality, usability, and missing reasons.
- Design Paradigm V2 renders simple telemetry windows by default: standings, relative, local in-car radar, flags, session/weather context, timing tables, and similar overlays should be dense, stable, and quiet unless data is stale, unavailable, modeled, or derived.
- Evidence/source UI is exception chrome for analysis products: fuel strategy, non-local radar focus/multiclass interpretation, gap graphs, stint planning, and other app-derived decisions can show measured/model/history labels, source footers, and deterministic unavailable states.
- Competitor overlay analysis validates the product shape: small purpose-built overlays, low-noise dark translucent styling, dense information layout, strong semantic color, and multiple overlays visible at once rather than one monolithic dashboard.

A separate UI/style branch should promote reviewed semantic theme tokens and reusable primitives into Windows/native, browser review, and localhost overlay code for headers, quiet status badges, metric rows, timing tables, relative tables, flag strips, compact weather widgets, optional header/footer context slots, validation/admin source footers, graph panels, borders, class/severity colors, text fitting, and empty/error/waiting states. Those primitives should be able to consume model-v2 source/evidence state directly, but the normal rendering path should not make confidence the center of the UI.

Use browser review as the design-v2 proving ground while model-v2 evidence is still being collected. The deprecated mac preview path still preserves legacy deterministic design-v2 states under `mocks/design-v2/`, but new screenshot review should be generated from browser fixtures and localhost route captures. Promote only the primitives and semantics that survive browser review, localhost, and Windows/native validation.

Migrate style one overlay at a time with screenshot validation.

### Overlay Bridge / External Overlay Platform

The detailed V1.3 team-data design lives in the V1.3 section above. Treat Overlay Bridge as a platform/source boundary, not as another in-process overlay or the local OBS/localhost server. Future external renderers, VR clients, and developer tools should consume the same versioned, redacted, provenance-aware Bridge contracts rather than reaching into raw telemetry, local history, or overlay-local calculations.

The receiver-side composition rule remains invariant for later platform clients: remote data can fill explicitly negotiated capability groups, but it must not silently overwrite canonical local telemetry, raw capture, private local history, or user settings.

### VR Renderer

Treat VR support as a future renderer/client, not as a tweak to the current WinForms desktop overlays. Keep the Windows tray app as the telemetry, settings, storage, diagnostics, and release owner; use the Overlay Bridge or a future model-v2 snapshot boundary for a separate VR renderer when the normalized contracts are stable enough.

The first VR candidates should be sparse and local: compact flag/status, blindspot/radar warnings, and a compact relative surface. Dense standings tables, gap graphs, strategy grids, and long text diagnostics should stay desktop-first until they have a VR-specific interaction model.

VR has stricter performance constraints than desktop overlays. At 90 Hz, the frame budget is about 11.1 ms; at 120 Hz, it is about 8.3 ms. Dropped frames are a comfort problem, not just a visual quality issue. A VR renderer should never perform disk IO, JSON parsing, history lookup, image decode, network calls, or avoidable allocations in the render loop. Precompute and double-buffer telemetry snapshots, cache/rasterize text only when values change, minimize transparent overdraw and many independent quads, and prefer stable low-motion positions with larger text and fewer simultaneous overlays.

The model-v2 implication is that VR needs compact, already-interpreted overlay state: local safety signals, current flag category, nearby relative rows, freshness, and unavailable reasons. It should not duplicate raw telemetry interpretation in a headset renderer.

### Streaming / Broadcast Overlays

Twitch and YouTube chat overlays belong in a streaming/broadcast group. They are not model-v2 telemetry primitives, but they can sit beside telemetry overlays as stream-facing presentation surfaces. The current product includes a narrow read-only native Twitch overlay plus the local localhost path: Streamlabs Chat Box widget embedding and public Twitch channel chat.

A future streaming branch should keep chat ingestion isolated from iRacing telemetry and define rate limits, authentication/storage, moderation controls, reconnect behavior, and deterministic offline preview states. Browser-based stream overlays should use `LocalhostOverlays` for local OBS capture; Overlay Bridge should only enter the design when a stream overlay intentionally needs trusted peer/shared data.

### Overlay Builder

An overlay builder is a future creator/development platform, not a prerequisite for the first Windows overlays. It should build on design-v2 primitives and the overlay bridge schema after both are stable.

Builder v1 should likely start as a local development tool for arranging simple telemetry widgets, choosing shared theme tokens, and exporting deterministic preview states. Only later should it become a user-facing editor for custom overlays. Keep the production Windows overlays hand-authored until the builder can generate layouts that meet the same readability, session-filter, stale-state, screenshot-validation, and performance expectations.

### Peer Reference: iRon DDU And Cover

The reviewed iRon DDU is useful product research, but it should not be interpreted as an immediate reason to build one configurable mega-overlay. In the code it is a hand-authored Direct2D dashboard with many compact information boxes, not a drag-and-drop user builder. The important lesson is the density and grouping of primitive race facts: gear, lap/session state, position, incidents, lap delta, fuel, tire/temperature-like readouts, bias, oil, and water can coexist in a compact lower-screen or secondary-display surface when each widget is small and predictable.

iRon's fuel block is the clearest functional reference. It averages recent valid green laps, ignores laps affected by pit road or caution-style flags, and applies a safety factor before estimating remaining laps and fuel-to-finish. TMR's fuel work should keep the richer stint/history/strategy model in purpose-built fuel and future engineer surfaces, but the DDU confirms that a compact "what do I need now" dashboard row can be valuable once those model-v2 facts are stable.

The iRon Cover overlay is deliberately just a blank rectangle. TMR's Garage Cover V1 is stronger as a streamer privacy feature because it keys off `IsGarageVisible`, stays opaque, uses app-owned imported artwork, and has bundled stock fallback art. The V2 opportunity is separate: a stream-facing garage/broadcast state can show safe session, standings, stint, sponsor, or team-art context while still covering setup details.

Product implication: keep pit release and garage privacy in V1 because they solve direct user pain now. Keep DDU-style layout composition, richer pit/engineer context, garage broadcast content, and user layout profiles in V2/design-v2, after the underlying model contracts and layout primitives are stable enough to make custom surfaces reliable.

### Layout Profiles

Scenario layout profiles are the user-facing version of configurable overlay sets. A profile should save the combination of overlays and their scenario-specific options, not only window placement. For example, qualifying may show relative, inputs, and lap delta with one set of scale/opacity/session gates, while race may show standings, relative, flags, radar, and pit-service context with different rows and placement.

Treat layout profiles as V2.0 because they need stable overlay metadata, durable settings schemas, monitor-aware placement, and validation. The first pass should be manual profile selection; automatic switching should wait until model-v2 session type, in-car/spectator role, driver-control state, and support diagnostics can explain why a profile changed.

### Custom Overlay Settings Slideout

A custom per-overlay settings slideout is V2 work, not part of the current V1-candidate patch branches. The V1 settings surface should stay on the shared flat regions that map directly to production behavior, such as General, Content, Header, Footer, Preview, and verified provider-specific tabs.

Use the V2 slideout for advanced overlay-specific controls after the settings schema and overlay metadata can explain them cleanly. Good candidates include Standings/Relative table column width/order controls, richer provider-specific stream controls, and future custom layout or profile editing. Do not expose those advanced controls in V1 unless they are already clearly wired, validated, and needed for the branch.

### Application Publishing

Publishing is app-platform work, not model-v2 overlay behavior. Current product tags drive Windows GitHub Release assets through the release workflow, including Velopack MSI/update assets plus the portable zip fallback.

A complete publishing path should still define signed Windows artifacts, installer and portable packaging, update-channel policy, rollback/compatibility expectations for durable user settings/history, diagnostics bundle expectations for tester builds, and passive update checks. The Windows executable icon is derived from `assets/brand/` into `src/TmrOverlay.App/Assets/`; future overlay-branding derivatives should follow the same source-to-platform-asset pattern.

### Brand Palette Refresh

Future design work should review `assets/brand/Team_Logo_4k_TMRBRANDING.png` before changing app or overlay color tokens. The image is a 3840x2160 fully opaque RGBA PNG with 227,192 unique RGB values, so the exact palette is mostly gradients, glow, antialiasing, snow/noise, and art texture rather than a small UI palette. Use the dominant flat colors and grouped palette candidates as discussion inputs instead of importing the full image palette. If an audit needs every exact hex, keep that as a generated CSV under ignored `artifacts/brand-palettes/`, not as tracked documentation.

Dominant exact image colors:

| Hex | Candidate use |
| --- | --- |
| `#FF2D97` | brand pink / primary action accent |
| `#11FFE3` | brand aqua / active cyan accent |
| `#2F004E` | deep purple hero or installer background |
| `#FFFFFF` | text, outlines, snow/highlight treatment |
| `#7B00FF` | electric purple accent / road stripe |
| `#FF2C42` | coral-red alert or tail-light accent |
| `#CF4E00` | sunset orange shadow |
| `#CA00F1` | neon violet-magenta |
| `#EA9C00` | amber/sun highlight |
| `#CE5751` | muted coral shadow |
| `#E6FEFB` | ice highlight |
| `#88FFF1` | aqua glow tint |
| `#111111` | near-black detail |
| `#009883` | teal shadow |
| `#242424` | dark neutral detail |
| `#6CFFEE` | secondary aqua tint |

Current Design V2 tokens are centralized in `shared/tmr-overlay-contract.json` and consumed by native overlays, browser review, and localhost CSS. Future palette experiments should update that shared contract first, then verify contrast, readability, browser review, localhost, and native parity before changing overlay-specific drawing code.

### Telemetry-First Overlay Branches

Do not wait for the deep-dive analysis products before building every overlay. Standings, relative, local in-car radar, flag display, session/weather, and timing-table overlays can be much simpler windows into normalized iRacing telemetry.

For these overlays, model v2 should prioritize stable row identity, column formatting, class/session labels, pit/flag/session state, freshness, and predictable unavailable states. It should still carry `LiveSignalEvidence`, but normal UI should only surface that evidence when the data is stale, unavailable, modeled, or derived.

The flag pass adds one model-v2 requirement: normalize flag categories rather than making each overlay inspect raw SDK bits. Preserve raw global `SessionFlags` and per-car `CarIdxSessionFlags`, but expose user-facing categories such as green start/resume, blue, yellow/debris/caution, finish/countdown, and critical driver flags. Treat `serviceable`, `start hidden`, and plain steady-state green running as background context unless combined with a displayable category.

Current telemetry-first readiness:

- Core overlays now have production native Windows, browser review, and localhost paths consuming completed `LiveTelemetrySnapshot.Models` where those contracts exist. Future design/model work should harden partial coverage, class labels/colors, focus behavior, larger-field edge cases, and degraded states rather than treating those overlays as unstarted.
- Flags, session/weather, pit-service snapshot, and input/car-state overlays consume `LiveTelemetrySnapshot.Models` directly. Flags and input/car-state use custom graphical forms while session/weather and pit-service continue through the simple telemetry shell.
- Sector comparison is a simple table visually, and live diagnostics now test whether sector metadata plus car progress can produce enough sector-boundary intervals. It still needs an explicit model-v2 row contract before it should be promoted beyond development review surfaces.
- Blindspot signal should stay local in-car only and can use the existing local-player `CarLeftRight`/proximity state without the advanced non-local radar branch.
- Laptime delta can now use diagnostics to confirm live delta-channel availability and `_OK` usability across sessions. Until that evidence is broad enough and represented in model v2, it remains a design/model target rather than a reliable Windows overlay.
- Stint laptime log can stay simple if it plots completed local lap times, resets on stint boundaries, and avoids strategy interpretation.

### Pit Crew / Engineer Overlay

Treat pit crew/engineer as a V2.0 operator mode/workspace, not as a hidden feature inside the read-only pit-service snapshot and not as a V1.0 core overlay. A spotter or engineer watching a team race needs a different telemetry surface than the in-car driver: pit stop request state, repair/fuel/tire choices, stint/fuel analysis, driver-control context, team-car status, and potentially command-capable controls for iRacing pit service variables.

Before adding command controls, isolate simulator writes behind an explicit pit-command service and UI state that makes scope clear. iRacing pit commands are active-car commands, so spectator/teammate behavior needs live validation before any team-operator workflow can promise control over the car being watched. The first pit-service overlay should therefore stay read-only while captures collect the pit/service/setup-change evidence needed for the V2.0 engineer product.

### Garage / Broadcast Context Surface

Garage Cover V1 is a privacy cover. V2 can use the same `IsGarageVisible` trigger as a stream-facing context state: show team art, session status, standings snippets, recent stint context, strategy notes, or sponsor-safe messaging while setup details are hidden.

Keep this separate from the native privacy requirement. The default cover must remain opaque and trustworthy; richer race information should be opt-in, deterministic, and sourced from model-v2 state that is already validated elsewhere. A future localhost version may fit OBS workflows better than only a native always-on-top window.
