# Competitor strategy in Pit Wall

The **Competitor strategy** Pit Wall layout shows observed stints, lap times, class gaps, and pit visits. Choose an entry independently of the simulator camera, then use Older and Newer to page through its history. The collector owns the history, so it survives reloads and layout changes. Replay reconstructs the history from the saved telemetry prefix and exports the entry timelines for browsing on the Mac. Competitor fuel, tires, repairs, and stop motives require evidence beyond public timing.

## What the captures establish

| Capture | Observed | Use in validation |
| --- | --- | --- |
| Paul Ricard human race | The first 11 cars by last observed position completed seven scored laps each without a recorded pit visit. Two in-race pit sequences ended without an observed driven exit. | Verify a no-stop race and incomplete pit sequences. Neither sequence establishes refueling. |
| Daytona practice, predominantly AI | Two AI cars completed at least eight full laps after pit exit. A third car spent about 80 seconds in the lane, including about 45 stationary, before returning to the track. | Verify stint distance, pit travel and dwell, and an observed return. Keep AI practice out of human race calibration. |

Three independent analyses used the spectator captures and synthetic examples without access to the existing fuel implementation. Their common result was that a visit duration or a pace change can fit several strategies. In one synthetic case a nine-second stop fit tires, fuel, or both. Completing six subsequent laps implied at least four additional liters only because that fixture independently bounded pre-stop fuel and subsequent consumption. The live captures provide no such bound for those competitors.

## Reconstruct the race from timing

- Build one Core event history for each entry. Identify an entry within a race epoch, preserve it across driver swaps, and open a new epoch on a verified race restart even if the SDK session number repeats. Use scoring, valid lap crossings, pit-lane transitions, stall evidence, flags, and class at each observation. Changing the camera should leave the per-entry history intact.
- Track laps, green and caution time, clean pace, class position, and gaps within each stint. Use an observed exit or verified start as a stint boundary. Keep uncertainty when recording starts late or skips a transition. Record lane transit and stationary time separately when both can be supported. Preserve pit entry without exit, retirement, finish, and recording cutoff as distinct outcomes.
- Keep a conditional fuel envelope for cars with independently supported car and race-context priors. Carry plausible starting fuel, partial fills, green and caution consumption, and pit rule sets. Eliminate a scenario if the car completed more running than it allows. Preserve several plausible scenarios when they fit the observed race and leave fuel range unavailable when the envelope is uninformative. A likely next entry has its own model because penalties, cautions, traffic, tires, or repairs can prompt an early stop.

## Present the evidence in Pit Wall

The optional panel can be added to any layout. The field table shows class position and gap, observed stint time, complete pit visits, and pit status. The timeline records lap pace, qualified class gap, lane and stall time, checkered observations, and coverage gaps. A driven pass through pit road with no observed stall preserves the stint. Entry-only and exit-only observations keep their missing boundary visible. A car with interrupted timing is shown as unavailable until fresh telemetry returns. A race restart opens a new history even if the SDK reuses the session number. The collector retains up to 4,096 timeline events per entry per session.

After validation, add the probability of entering pit road within a common horizon such as the next two race minutes. Show availability and the cohort or evidence behind each estimate. The detail view can show a likely window, the probability of staying out through that window, and a separate conditional fuel-limit range where justified. Keep the original pre-stop forecast alongside the observed outcome for post-race review.

The 2027 Season 1 schema check covered Paul Ricard and Daytona. The existing variable-length car arrays supply the lap, progress, pit-road, surface, and last-lap signals used here. The newly observed pace-control fields are outside this feature. [iRacing 2027 Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-) · [SDK availability corpus](../fixtures/telemetry-analysis/sdk-field-availability-corpus.json)

## Validate before showing predictions

1. Replay whole races in order. Use the Paul Ricard and Daytona sequences to verify event detection. Add synthetic scenarios for missed entry or exit, drive-throughs, repairs or tire-only stops, full and partial refuels, cautions, multiclass pace, driver swaps, reconnects, and same-session-number restarts. Verify that changing cameras and adding future data leaves earlier forecasts intact.
2. Gather complete human races with several stop cycles across track, class, length, and rule sets. Hold out whole races. Score next-entry probabilities against class and condition base rates and an elapsed-stint baseline. Report Brier score, calibration, timing error, interval coverage and width, and how often an estimate is available. A verified finish or retirement can preclude a visit. A capture cut or unresolved gap censors the outcome.
3. Validate fuel envelopes in consented races with separate fuel and service logs withheld from the predictor. Score range coverage and width against actual fuel. Keep predictions in development capture until they outperform the strongest stop-timing baseline on held-out races with credible calibration and useful coverage. Keep unsupported cohorts on observation-only timelines.

## Synthetic opponent benchmark

The opponent benchmark extends the Fuel V2 observer simulator with a spectator-only stream. It records visible pit visits, green and caution distance, public race context, and explicitly scoped synthetic priors. The private outcome file keeps actual fuel, the next pit time and reason, retirement or finish, and the recording cutoff. Pit-entry labels cover any reason over 120 and 300 seconds. Cutoffs that leave the answer unknown are censored.

From the repository root, generate the inputs, make a split by whole race, and run the managed Fuel V2 baseline:

```bash
out="$PWD/artifacts/test-validation/competitor-forecast-simulation"
python3 -m tools.analysis.benchmark_competitor_strategy generate "$out"
python3 -m tools.analysis.benchmark_competitor_strategy blind "$out"
TMR_FUEL_COMPETITOR_BENCHMARK_DIRECTORY="$out" dotnet test tests/TmrOverlay.Core.Tests --filter ExportCompetitorBenchmarks
python3 -m tools.analysis.benchmark_competitor_strategy score "$out"
```

Give reviewers only the `blind/` README and the two gzip input files. The labeled archive contains training races. The held-out archive contains observations with opaque IDs and no outcomes. Once predictions are locked, score their JSONL gzip files against the same held-out races:

```bash
python3 -m tools.analysis.compare_competitor_forecasts "$out" "$out"/blind/blind-*.jsonl.gz
```

The comparison uses Brier score for pit-entry probabilities, with the same cohort fallback for abstentions, and estimates uncertainty by resampling whole races. It reports interval coverage and width on each method's issued estimates and on the intersection of checkpoints. Fuel V2's existing forecast targets routine stops in laps. The benchmark calibrates that model's output to the all-entry time horizons using training races only, and also reports its native routine-stop error separately. Synthetic results compare approaches to the same simulated conditions. Real-world qualification still uses complete human races and independent service logs.

### Direct pit-entry and fuel range trial

Use a fresh seed offset and a separate output directory. Run the same `blind`, managed `ExportCompetitorBenchmarks`, and `score` commands against that directory, and rerun the frozen blind scripts on its public training and holdout inputs.

```bash
out="$PWD/artifacts/test-validation/competitor-forecast-simulation-v2"
python3 -m tools.analysis.benchmark_competitor_strategy generate "$out" --seed-offset 240000
python3 -m tools.analysis.benchmark_competitor_strategy blind "$out"
TMR_FUEL_COMPETITOR_BENCHMARK_DIRECTORY="$out" dotnet test tests/TmrOverlay.Core.Tests --filter ExportCompetitorBenchmarks
python3 -m tools.analysis.benchmark_competitor_strategy score "$out"
OMP_NUM_THREADS=2 uv run --no-project --with scikit-learn==1.10.0 python -m tools.analysis.forecast_competitor_strategy "$out" "$out/fuel-v2-revised.jsonl.gz"
OMP_NUM_THREADS=2 uv run --no-project --with scikit-learn==1.10.0 python -m tools.analysis.forecast_competitor_strategy "$out" "$out/without-visit-features.jsonl.gz" --without-visits
python3 -m tools.analysis.compare_competitor_forecasts "$out" "$out"/blind/blind-*.jsonl.gz "$out/fuel-v2-revised.jsonl.gz" "$out/without-visit-features.jsonl.gz" --reference fuel-v2-revised
```

The revision fits a probability for each time horizon using the managed routine-stop prediction, observed visit and stint timing, caution, and matched history. It calibrates with predictions from held-out training folds and orders the two horizons. A second fit leaves out the added visit and fuel features to measure their combined contribution. Both fits use only the public training labels and the unlabeled holdout evidence. The seed offset changes random draws and opaque identifiers while retaining the scenario templates and split. The comparison uses offsets `240000`, `480000`, and `720000`. Each split group holds two independently generated competitor traces. Shared race-control timelines, pit waves, and traffic interactions need a simulator that advances the field together.

The fuel estimate carries no-fuel, splash, and routine-fill hypotheses through an observed stop. Stall duration and the estimated arrival fuel shift their relative weights. A drive-through leaves the fuel anchor intact. The model then learns corrections to the fuel quantiles from labeled training checkpoints. It issues intervals only with matched history and continuous progress, plus an observed grid start or visible stationary service. Stop timing alone leaves actual fuel transfer uncertain. This experiment uses synthetic history and supports the offline benchmark. The live competitor panel shows measured timing and pit events.

### Controlled race scenarios

Independent spotter reviewers assessed the public input pack. It already represents generic caution exposure, short and long stalls, incomplete observation, and terminal events in the scoring labels. The controlled suite adds these seven scenario families.

| Scenario | What to expose at the checkpoint | What to test |
| --- | --- | --- |
| Oval pit closure and reopening | Lane access, announcement time, and car eligibility when known | Score closing and reopening separately. Count a driven emergency or penalized entry when it occurs. |
| Timed finish, overtime, and multiclass extra lap | Race clock, declared overtime, and whether a class car's scoring crossing falls before the leader's flag | Score terminal closure and a late splash independently. Extend a caution finish into a restart when overtime is declared. |
| Same stall time with different service | Comparable dwell and known service restrictions, plus independently observed fueling constraints where available | Pair tire-only, repair, short fill, and routine fill. Check that the interval respects known transfer limits, with adequate coverage across ambiguous pairs. |
| Active visit, queues, and repeat entries | Entry time and current pit-road state as they were visible at the checkpoint | Count each distinct driven entry once. Include just before, at, and after 120- and 300-second boundaries. |
| Hidden stop during a feed gap | Stale or interrupted progress, with observations restored mid-stint | Pair unseen refuel and stay-out outcomes. Require identical predictions from identical evidence and censor unresolved horizons. |
| Traffic slowdown and fuel saving | Equal observed pace with traffic present or clear | Pair different fuel burn at the same pace. Compare pit timing and range coverage after the traffic clears. |
| Rain transitions and timed driver changes | Timestamped wetness and recent pace, or publicly known driver-stint rules and clock | Score tire-only and no-fuel stops alongside strategic refuels. Check pit probability around public transitions or deadlines. |

Each family uses 128 seeded groups by default. Variants share a session clock and historical car data within each group. The target stint begins after a simulated routine fill that matches its historical range and runs long enough to reach the scenario fuel state. The trace advances fractional laps and consumes fuel by pace and flag phase, with separate pit transit, stationary service, and fuel delivery. Fixtures supply caution release clocks and a simplified traffic pace so each effect can be isolated. A synchronized multi-car field and live SDK availability checks are follow-on coverage.

| Task | Where to work |
| --- | --- |
| Describe a race situation | [Scenario definitions](../tools/analysis/competitor_scenario_cases.py) own the variants, checkpoint times, and explicitly timed public announcements. A driver change can publish a new stint countdown once the stop is complete. |
| Change how the car moves or uses fuel | [Trace simulator](../tools/analysis/competitor_scenario_trace.py) advances the clock, fuel, lap progress, and pit service. |
| Decide what the spectator can see | [Observation builder](../tools/analysis/competitor_scenario_observations.py) projects evidence through each checkpoint and writes separate private outcomes for scoring. Add a before-and-after test when publishing a new signal. |
| Check results | [Scenario runner](../tools/analysis/run_competitor_scenarios.py) writes the blind inputs and checks matched observations. The [forecast comparison](../tools/analysis/compare_competitor_forecasts.py) scores prediction accuracy. |

All controlled rows are held out. Fit the existing models on the earlier ordinary simulation training races and keep the controls out of training. The controlled scorer reports Brier scores by family and variant, range availability and coverage, and identical-observation checks. The optional `raceContext` describes what the richer hypothetical feed exposes. Current forecasts use the existing inputs and leave that new context available for future experiments. The season release documents changes to car array length and session text encoding. This suite constructs simulator observations directly at the forecasting boundary. [iRacing season release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-)

```bash
train="$PWD/artifacts/test-validation/competitor-forecast-simulation-v2"
out="$PWD/artifacts/test-validation/competitor-scenario-stress-v2"
python3 -m tools.analysis.run_competitor_scenarios generate "$out" --seeds 128
TMR_FUEL_COMPETITOR_BENCHMARK_DIRECTORY="$out" dotnet test tests/TmrOverlay.Core.Tests --filter ExportCompetitorBenchmarks
python3 -m tools.analysis.run_competitor_scenarios baseline "$out" --training-directory "$train"
OMP_NUM_THREADS=2 uv run --no-project --with scikit-learn==1.10.0 python -m tools.analysis.forecast_competitor_strategy "$out" "$out/fuel-v2-revised.jsonl.gz" --training-directory "$train"
python3 -m tools.analysis.run_competitor_scenarios score "$out" "$out/fuel-v2-revised.jsonl.gz"
```

To include the frozen blind models, give each model the earlier `training.jsonl.gz` and the new `holdout.jsonl.gz` from `$out/blind`. Keep the private truth file outside the blind inputs and pass the locked prediction files to the final scoring command.

### Guarding a range after ambiguous service

The calibrated range estimates fuel under the service patterns in its training races. The equal-stall trial showed how that range can exclude a viable tire-only, repair, or small-fill outcome. The guard carries forward a conservative fuel balance from completed visits and subtracts qualified green and caution burn. It restores a separate low-fuel explanation when the calibrated range excludes that explanation entirely. Subsequent laps can rule out a low-fill outcome when their minimum burn exceeds what the car could have had after that service.

A published fuel-transfer limit applies to the completed visit that supplied it. A zero limit preserves pre-stop depletion, and a known splash cap limits the upper end. A drive-through leaves the previous service anchor in place. Missing progress or a fuel balance inconsistent with the observations yields an unavailable range. The guarded result carries the original `calibratedFuel` interval, the guarded `conditionalFuel` interval, and the reason for selecting it. This lets an analyst see when the range widened because the amount transferred was uncertain. The limit field is simulated evidence. Live SDK availability is still to be verified.

After exporting the calibrated forecasts for a draw, apply the two guard policies to its blind observations and score them against the same outcomes.

```bash
python3 -m tools.analysis.competitor_fuel_guard "$out/blind/holdout.jsonl.gz" "$out/fuel-v2-revised.jsonl.gz" "$out/fuel-v2-disjoint.jsonl.gz"
python3 -m tools.analysis.competitor_fuel_guard "$out/blind/holdout.jsonl.gz" "$out/fuel-v2-revised.jsonl.gz" "$out/fuel-v2-guarded.jsonl.gz" --cover-all-low-fill
```

For the paired transfer-limit evaluation, generate a controlled draw twice with the same `--seed-offset`. Add `--service-evidence` to one copy to publish the synthetic limits only after the applicable stop completes. Both copies use the same actual race outcomes and calibrated forecasts. Evaluate the effect of revealing service limits separately from the effect of widening an uncertain interval. Keep the revised pit-entry probabilities as a separate forecast throughout this pass.

### Rehearsals for live validation

Run the following checks before using these forecasts on live data.

| Replay | Comparison | Evidence to capture live |
| --- | --- | --- |
| Drafting with matched solo history | Pair the same running pace and matched history with different fuel burn. Check the driver's response when the live burn falls and then rises. Compare spectator interval coverage at the same points with fuel hidden. | A single driver with sustained solo and draft segments, tank readings, lap crossings, and gaps to the cars ahead. Preserve the prior history that was available when the race started. |
| Shared caution and pit queue | Advance a 12-car field through one yellow, staggered access, and a shared queue for pit-lane approach slots. Compare predictions trained on the same earlier fields using own-car evidence and race control, then add only already observed entries in the same eligibility group. | Capture a human oval race from before yellow through the restart, including stay-outs, both groups' pit entry and exit times, and race or pace flags. Capture reference service from a participating teammate when possible. |
| Coverage loss during service | Pair a tire-only service and a refuel with equal visible timing. Withhold fuel through the interruption and any subsequent drive-through. Re-anchor on a fully observed stationary stop and score how well the reopened range covers both possible fuel states. | Record the approach, stationary frames, and exit. A consented local car provides reference fuel. Replaying the saved feed with the service frames omitted creates the interruption while preserving the reference in the original capture. |

Use a separate seed range for the field model's training and evaluation. The 120- and 300-second field forecasts use the same rows, phase and fuel evidence in both models. The scored checkpoints occur before the target car's first entry. The uncertainty calculation resamples whole fields.

```bash
training="$PWD/artifacts/test-validation/competitor-preflight-training"
out="$PWD/artifacts/test-validation/competitor-preflight"
python3 -m tools.analysis.run_competitor_scenarios generate "$training" --preflight --seeds 256
python3 -m tools.analysis.run_competitor_scenarios generate "$out" --preflight --seeds 256 --seed-offset 20000 --service-evidence
OMP_NUM_THREADS=2 uv run --no-project --with scikit-learn==1.10.0 python -m tools.analysis.compare_caution_field_forecasts "$training" "$out" > "$out/field-score.json"
```

Use the ordinary simulation training directory for the managed and calibrated forecasts on `$out`, following the controlled scoring commands above. The rehearsal estimates use simulated gate timings and peer groups. The raw archive already records session flags, car lap progress, pit-road state, and surface. The 2027 Season 1 ruleset changes require no schema work for these synthetic checks. Live verification still needs to establish when the race-control and timing evidence supports the simulated gates. [SDK availability corpus](../fixtures/telemetry-analysis/sdk-field-availability-corpus.md) · [iRacing 2027 Season 1 release notes](https://support.iracing.com/support/solutions/articles/31000180089-2027-season-1-initial-release-notes-2026-12-08-01-)
