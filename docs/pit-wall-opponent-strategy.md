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
