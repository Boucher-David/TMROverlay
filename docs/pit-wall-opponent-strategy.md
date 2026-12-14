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
