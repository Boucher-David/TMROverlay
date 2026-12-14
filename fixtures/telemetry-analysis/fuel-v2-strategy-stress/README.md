# Fuel V2 Strategy Stress Fixtures

`manifest.json` is the single catalogue for Fuel Calculator V2 stress cases.
It is intentionally broader than a normal test-fixture folder: Fuel needs the
same cases at race start, after live evidence changes, through pit service, and
in long-race interruptions.

Every case states its provenance and expected semantic result. Use it in three
ways:

- Core tests should consume `direct-core` cases or construct an equivalent
  normalized input. Those tests assert the actual selection, route, checkpoint,
  lifecycle, or scheduler contract.
- The V2 workbench should render the same normalized input with its provenance
  visible, so a captured fact, a history reference, and a constructed pressure
  test cannot be confused.
- Once the final V2 overlay owns a row, promote the appropriate case to
  deterministic browser-review, localhost/OBS, and Windows-native evidence.
  Hidden, unavailable, and degraded results are expected visual states.

Do not import a `capture-history-reference` or `archive-service-reference` into
`FuelV2HistoryImporter`. They are sanitized observation/reference material, not
classified format-2/format-3/format-4/format-5 learned history. Likewise, do not replace a raw
capture slice with a hand-authored model row: export a compact semantic slice
first, then attach it to the catalogue case.

The initial set intentionally records two evidence gaps:

- Current strict V2 intake does not produce a real continuous five/ten clean
  live-burn window from the retained 45-minute Dallara race. The synthetic
  selector cases lock the safety policy until a deliberate fragmented-lap
  intake decision is made.
- No retained archive proves a complete, box-scoped current-to-entry-to-box-to-
  pit-exit route. Daytona proves post-box fuel boundaries and incomplete stops;
  the complete route is a constructed Core contract until an exact raw capture
  can replace it.

## Seeded fuel and pace tests

The following command runs the race forecast, pit timeline, saving, and history checks.

```powershell
dotnet test tests/TmrOverlay.App.Tests/TmrOverlay.App.Tests.csproj --filter "FullyQualifiedName~FuelRaceForecastSweepTests|FullyQualifiedName~FuelFullCourseCautionSweepTests|FullyQualifiedName~SyntheticMidStintPitTimelineTests|FullyQualifiedName~FuelV2StintTargetsCalculatorTests|FullyQualifiedName~FuelV2SavingFeasibilityStressTests|FullyQualifiedName~FuelSavingOverlayPresentationTests|FullyQualifiedName~FuelStintPaceObservationTests|FullyQualifiedName~FuelV2HistoryNormalBurnQueryServiceTests|FullyQualifiedName~LiveTimedRaceFinishTests" --logger "console;verbosity=detailed"
```

- **Race forecast** runs 4,096 simulated finishes with fixed lap counts and
  45-minute, 2-hour, 4-hour, and 24-hour clocks. Each seed runs with empty and
  exact-combo history. The simulated finish and actual fuel used are calculated
  independently of the overlay. Forecast error, reserve misses, and needless
  stops are reported by duration and history mode. Reserve checks apply the
  simulated reserve to the numeric forecast. Extra controls start 64 fixed-lap
  and timed races with a comfortable fuel surplus.
- **Endurance** uses 10,000 seeds for each of 4, 6, 12, and 24 hours. Each
  two-car trajectory runs from green through checkered. Checkpoints at the
  start, early, middle, and late in the race use the same two history modes.
  The benchmark integrates fuel demand and uses independently selected tank
  levels at each checkpoint. Pit execution is covered by the separate
  timeline tests. Wilson intervals apply within each duration and checkpoint.
- **Pit timeline** runs 576 telemetry sequences twice through the live store
  and overlay model. It varies the stop type, duration, fuel load, and
  session capacity. It checks the tank reading, clean-lap burn, pit selection,
  and delivery separately. The endurance phase tests repeat bounded stops and
  saving checks in early, middle, and late race contexts.
- **Full-course caution** tests 1–8 yellow laps and the restart in fixed-lap
  and timed phases. Three 200-lap oval races test 20 separate yellow periods
  and measured refuels through a full fixed-lap finish.
- **Saving and display** repeats 768 generated cases with an additional
  exact-combo prior. It separately checks what the V2 workbench makes
  eligible and what the shipped V1 and developer-gated V2 presenters show.
  The pace cases compare avoiding a stop, shortening a fill, and saving
  fuel during a stop with another service setting its duration. Separate
  stint observations exercise lighter fuel, deliberate saving, and slow laps.
- **Historical range** checks the persisted 2.5–3.0 L/lap range, the 2.75
  L/lap historical mean selected for the normal burn bucket, and rejection
  of a different layout. The history reader and the displayed advice have
  separate gates.
- **Blind comparison** uses 512 race seeds and both history modes. Set
  `TMR_FUEL_BENCHMARK_DIRECTORY` to export `blind-observations.jsonl` for an
  independent forecaster. Keep `blind-answers.jsonl`, which contains the
  simulated outcomes and app forecasts, with the evaluator.

The generated car profiles represent plausible test inputs. The forecast
oracles know the complete scenario, while the overlay receives the evidence
available at the checkpoint. A forecast miss after an unobserved change in
pace or burn measures sensitivity to that change. The matching raw capture
and actual race outcome are needed to measure real-session accuracy.
