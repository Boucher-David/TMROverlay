import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from tools.analysis.benchmark_competitor_strategy import (
    conditional_fuel_range,
    blind_id,
    is_holdout,
    next_entry_outcome,
    observed_stint_age,
)
from tools.analysis.compare_competitor_forecasts import checked_fuel, compare
from tools.analysis.benchmark_fuel_v2_observers import spotter_rows
from tools.analysis.competitor_fuel_evidence import fuel_hypotheses, service_hypotheses
from tools.analysis.forecast_competitor_strategy import reconcile_horizons


class CompetitorStrategyBenchmarkTests(unittest.TestCase):
    def test_capacity_normalization_only_accepts_rounding_precision(self):
        capacity = 73.73507691118263
        self.assertEqual(checked_fuel(dict(lowerLiters=45.11389, upperLiters=73.73508), capacity),
                         (45.11389, capacity))
        self.assertEqual(checked_fuel(dict(lowerLiters=33.390947, upperLiters=89.886442), 89.88644189816355),
                         (33.390947, 89.88644189816355))
        with self.assertRaises(ValueError):
            checked_fuel(dict(lowerLiters=45.11389, upperLiters=73.735081), capacity)

    def test_generated_observer_input_has_only_completed_visits_and_no_local_fuel(self):
        samples = spotter_rows(opponents=True)
        for _ in range(100):
            observed, truth = next(samples)
            self.assertIsNone(observed["input"]["localCheckpoint"])
            self.assertNotIn("fuelLiters", json.dumps(observed))
            self.assertNotIn("nextPitKind", json.dumps(observed))
            self.assertEqual(observed["id"], truth["id"])
            self.assertEqual(observed["input"]["raceId"], truth["raceId"])
            self.assertTrue(all(visit["exitSeconds"] <= observed["sessionSeconds"]
                                for visit in observed["input"]["pitVisits"]))
            if truth["nextPitEntrySeconds"] is not None:
                self.assertGreater(truth["nextPitEntrySeconds"], observed["sessionSeconds"])
        self.assertTrue(is_holdout("race-0010"))
        self.assertFalse(is_holdout("race-0011"))

    def test_cutoff_censors_unknown_followup_but_retirement_can_close_the_horizon(self):
        truth = dict(terminalSeconds=300, recordingEndSeconds=150, nextPitEntrySeconds=190)
        self.assertIsNone(next_entry_outcome(100, 120, truth))
        self.assertIs(next_entry_outcome(100, 120, truth | {"nextPitEntrySeconds": 140}), True)
        self.assertIs(next_entry_outcome(100, 120, truth | {"nextPitEntrySeconds": None, "terminalSeconds": 145}), False)

    def test_pit_entries_count_at_the_deadline_and_only_after_the_checkpoint(self):
        for horizon in (120, 300):
            with self.subTest(horizon=horizon):
                truth = dict(terminalSeconds=500, recordingEndSeconds=None, nextPitEntrySeconds=100)
                self.assertIs(next_entry_outcome(100, horizon, truth), False)
                self.assertIs(next_entry_outcome(100, horizon, truth | {"nextPitEntrySeconds": 100 + horizon}), True)
                self.assertIs(next_entry_outcome(100, horizon, truth | {"nextPitEntrySeconds": 100.1 + horizon}), False)

    def test_fresh_draw_keeps_whole_race_partitions_and_changes_checkpoint_ids(self):
        first, _ = next(spotter_rows(opponents=True))
        fresh, truth = next(spotter_rows(opponents=True, seed_offset=240000))
        self.assertNotEqual(first["id"], fresh["id"])
        self.assertNotEqual(first["input"]["effectiveCapacityLiters"], fresh["input"]["effectiveCapacityLiters"])
        self.assertEqual(fresh["id"], truth["id"])
        self.assertEqual(is_holdout(first["input"]["raceId"]), is_holdout(fresh["input"]["raceId"]))

    def test_service_mixture_retains_no_fuel_splash_and_routine_outcomes(self):
        history = dict(greenBurnLitersPerLap=3, routineStopReserveLiters=4,
                       routineExitFuelLiters=66, serviceSeconds=24)
        outcomes = service_hypotheses(5, 72, history, 24)
        amounts, weights = zip(*outcomes)
        self.assertEqual(amounts[0], 5)
        self.assertLess(amounts[0], amounts[1])
        self.assertLess(amounts[1], amounts[2])
        self.assertEqual(amounts[2], 66)
        self.assertTrue(all(weight > 0 for weight in weights))
        self.assertAlmostEqual(sum(weights), 1)
        self.assertEqual(service_hypotheses(5, 72, history, 0), [(5, 1.0)])

    def test_fuel_hypotheses_abstain_without_anchor_and_ignore_a_drive_through(self):
        sample = dict(greenBurnLitersPerLap=3, cautionBurnLitersPerLap=1, gridFuelLiters=68,
                      routineStopReserveLiters=4, routineExitFuelLiters=66, serviceSeconds=24)
        evidence = dict(continuousProgress=True, watchedFromGrid=True, historyMatchesCarLayoutBuildAndRules=True,
                        effectiveCapacityLiters=72, progress=dict(greenLaps=5, cautionLaps=2),
                        history=[sample], pitVisits=[])
        origin = fuel_hypotheses(evidence)
        self.assertEqual(origin.center, 51)
        pass_through = evidence | {"pitVisits": [dict(stallSeconds=0, progressAtExit=dict(greenLaps=4, cautionLaps=1))]}
        self.assertEqual(fuel_hypotheses(pass_through), origin)
        self.assertIsNone(fuel_hypotheses(pass_through | {"watchedFromGrid": False}))
        self.assertIsNone(fuel_hypotheses(evidence | {"continuousProgress": False}))

    def test_pit_horizons_are_ordered(self):
        self.assertEqual(reconcile_horizons([.25, .75]), [.25, .75])
        self.assertEqual(reconcile_horizons([.75, .25]), [.5, .5])

    def test_ambiguous_service_allows_two_different_fuel_outcomes_and_abstains_after_a_gap(self):
        visit = dict(exitSeconds=100, stallSeconds=9, progressAtExit=dict(greenLaps=10, cautionLaps=0))
        evidence = dict(continuousProgress=True, watchedFromGrid=False, historyMatchesCarLayoutBuildAndRules=True,
                        effectiveCapacityLiters=80, progress=dict(greenLaps=12, cautionLaps=0),
                        history=[dict(greenBurnLitersPerLap=2, cautionBurnLitersPerLap=1, gridFuelLiters=76)],
                        pitVisits=[visit, visit | {"exitSeconds": 170, "stallSeconds": 0}])
        observed = dict(sessionSeconds=200, input=evidence)
        self.assertEqual(observed_stint_age(observed), 100)
        band = conditional_fuel_range(observed)
        self.assertEqual(band["source"], "ambiguous-pit-service")
        for remaining in (4, 14):
            self.assertLessEqual(band["lowerLiters"], remaining)
            self.assertGreaterEqual(band["upperLiters"], remaining)
        self.assertIsNone(conditional_fuel_range(observed | {"input": evidence | {"continuousProgress": False}}))

    def test_blind_and_first_party_models_use_the_same_holdout_label(self):
        with TemporaryDirectory() as location:
            directory = Path(location)
            observed = dict(id="sample", sessionSeconds=100, raceType="road", underCaution=False,
                            input=dict(raceId="race-0000", watchedFromGrid=True, effectiveCapacityLiters=80,
                                       pitVisits=[]))
            truth = dict(id="sample", fuelLiters=12, nextPitEntrySeconds=160, nextPitKind="routine",
                         terminalSeconds=240, recordingEndSeconds=None)
            estimates = {str(horizon): dict(cohortRate=.2, stintAge=.8, managedV2=.7) for horizon in (120, 300)}
            bounds = dict(lowerLiters=8, upperLiters=16)
            first_party = dict(id="sample", nextPitEntry=estimates, conditionalFuel=bounds)
            blind = dict(id=blind_id("sample"), nextPitEntry={"120": .8, "300": .8}, conditionalFuel=bounds)
            timing_only = blind | {"conditionalFuel": None}
            for name, record in (("opponent-observations", observed), ("opponent-truth", truth),
                                 ("opponent-forecasts", first_party), ("blind-a", blind), ("timing-only", timing_only)):
                (directory / (name + ".jsonl")).write_text(json.dumps(record) + "\n", encoding="utf-8")
            result = compare(directory, [directory / "blind-a.jsonl", directory / "timing-only.jsonl"], reference="blind-a")
        methods = result["nextPitEntry"][120]["methods"]
        self.assertAlmostEqual(methods["ours"]["brier"], .04)
        self.assertEqual(methods["blind-a"]["brier"], methods["ours"]["brier"])
        self.assertEqual(methods["blind-a"]["prototypeMinusThisRaceBootstrap95"], [0, 0])
        self.assertEqual(result["fuelIntervalsOnCommonCheckpoints"]["blind-a"]["coverage"], 1)
        self.assertEqual(result["fuelIntervalsOnCommonCheckpoints"]["ours"]["referenceMinusThisRaceBootstrap95"], [0, 0])
        self.assertNotIn("timing-only", result["fuelIntervalsOnCommonCheckpoints"])


if __name__ == "__main__":
    unittest.main()
