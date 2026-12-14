import gzip
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from tools.analysis.benchmark_competitor_strategy import next_entry_outcome
from tools.analysis.competitor_scenario_cases import SCENARIOS, ContextUpdate, FeedGap, World
from tools.analysis.competitor_scenario_observations import public_checkpoint, scenario_rows, visible_context
from tools.analysis.competitor_scenario_trace import START, Phase, PitVisit, Trace
from tools.analysis.run_competitor_scenarios import generate


class CompetitorScenarioTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.rows = {(truth["scenario"], truth["variant"], float(observed["id"].rsplit("/", 1)[1])): (observed, truth)
                    for observed, truth in scenario_rows(1)}

    def row(self, family, variant, seconds=0):
        return self.rows[family, variant, seconds]

    def outcome(self, family, variant, horizon=120, seconds=0):
        observed, truth = self.row(family, variant, seconds)
        return next_entry_outcome(observed["sessionSeconds"], horizon, truth)

    def test_caution_access_defers_lapped_cars_and_counts_emergency_crossing(self):
        self.assertIs(self.outcome("caution-pit-access", "eligible-now"), True)
        self.assertIs(self.outcome("caution-pit-access", "leaders-then-lapped"), False)
        self.assertIs(self.outcome("caution-pit-access", "leaders-then-lapped", 300), True)
        self.assertIs(self.outcome("caution-pit-access", "emergency-crossing"), True)
        self.assertIs(self.outcome("caution-pit-access", "closed-through-finish", 300), False)

    def test_timed_finish_and_overtime_can_change_the_need_to_pit(self):
        self.assertIs(self.outcome("finish-and-overtime", "take-flag", 300), False)
        self.assertIs(self.outcome("finish-and-overtime", "class-extra-lap", 300), True)
        self.assertIs(self.outcome("finish-and-overtime", "finish-under-yellow", 300), False)
        self.assertIs(self.outcome("finish-and-overtime", "overtime-restart", 300), True)

    def test_equal_stall_does_not_reveal_actual_fuel_transfer(self):
        repair, repair_truth = self.row("equal-stall-different-service", "repair")
        routine, routine_truth = self.row("equal-stall-different-service", "routine-fill")
        self.assertEqual(repair | {"id": routine["id"]}, routine)
        self.assertGreater(routine_truth["fuelLiters"] - repair_truth["fuelLiters"], 30)
        _, short_truth = self.row("equal-stall-different-service", "short-fill")
        self.assertLessEqual(short_truth["fuelLiters"] - repair_truth["fuelLiters"], 12)

    def test_active_visit_and_horizon_boundaries(self):
        observed, _ = self.row("active-and-repeat-entries", "one-entry")
        self.assertTrue(observed["raceContext"]["onPitRoad"])
        self.assertEqual(len(observed["input"]["pitVisits"]), 1)
        self.assertIs(self.outcome("active-and-repeat-entries", "one-entry", 300), False)
        for horizon in (120, 300):
            self.assertIs(self.outcome("active-and-repeat-entries", f"repeat-{horizon}", horizon), True)
            self.assertIs(self.outcome("active-and-repeat-entries", f"repeat-after-{horizon}", horizon), False)

    def test_gap_can_hide_a_stop_and_truth_can_be_censored_or_confirmed(self):
        hidden, hidden_truth = self.row("gap-and-hidden-stop", "hidden-routine-fill")
        stayed, stayed_truth = self.row("gap-and-hidden-stop", "stay-out")
        self.assertEqual(hidden | {"id": stayed["id"]}, stayed)
        self.assertGreater(hidden_truth["fuelLiters"] - stayed_truth["fuelLiters"], 25)
        self.assertIsNone(self.outcome("gap-and-hidden-stop", "unresolved-recording", 300))
        self.assertIs(self.outcome("gap-and-hidden-stop", "known-retirement", 300), False)

    def test_identical_tracked_pace_can_mask_different_fuel_burn(self):
        traffic, traffic_truth = self.row("traffic-and-fuel-saving", "traffic-delay")
        saving, saving_truth = self.row("traffic-and-fuel-saving", "lift-and-coast")
        self.assertEqual(traffic["input"], saving["input"])
        self.assertNotEqual(traffic["raceContext"], saving["raceContext"])
        self.assertGreater(saving_truth["fuelLiters"], traffic_truth["fuelLiters"])

    def test_weather_and_timed_swaps_can_trigger_a_no_fuel_visit(self):
        self.assertIs(self.outcome("weather-and-driver-changes", "wet-crossover"), True)
        self.assertIs(self.outcome("weather-and-driver-changes", "stable-conditions"), False)
        no_fill, no_fill_truth = self.row("weather-and-driver-changes", "swap-no-refuel", 185)
        filled, filled_truth = self.row("weather-and-driver-changes", "swap-and-refuel", 185)
        self.assertEqual(no_fill | {"id": filled["id"]}, filled)
        self.assertGreater(filled_truth["fuelLiters"] - no_fill_truth["fuelLiters"], 25)

    def test_trace_pumps_fuel_only_during_service_and_stops_at_exhaustion(self):
        trace = Trace(90, 60, (Phase(START, 96, 3),), (PitVisit(-12, 8, 20, 10, 30, "routine"),))
        self.assertLess(trace.at(-4).fuel, trace.at(-12).fuel)
        self.assertAlmostEqual(trace.at(6).fuel - trace.at(-4).fuel, 15 - .06)
        empty = Trace(90, 1.5, (Phase(START, 96, 3),))
        self.assertEqual(empty.terminal_outcome(), (START + 48, "retirement"))

    def test_earlier_routine_service_preserves_planned_fuel_at_the_scenario_start(self):
        trace = Trace(90, 31, (Phase(START, 96, 3),))
        earlier = trace.with_earlier_service(3700, 78)
        self.assertLess(earlier.anchor, START)
        self.assertGreater(3700 + earlier.anchor, 0)
        self.assertEqual(earlier.at(earlier.anchor).fuel, 78)
        self.assertAlmostEqual(earlier.at(START).fuel, trace.at(START).fuel)

    def test_public_context_publishes_updates_only_at_their_observation_time(self):
        trace = Trace(90, 42, (Phase(START, 96, 3),))
        world = World("control", trace, {"traffic": "present"}, countdowns={"driverStintSecondsRemaining": 135},
                      context_updates=(ContextUpdate(80, values={"traffic": "clear"},
                                                     countdowns={"driverStintSecondsRemaining": 3600}),))
        self.assertEqual(visible_context(world, 79.5), {"traffic": "present", "driverStintSecondsRemaining": 55.5,
                                                       "onPitRoad": False})
        self.assertEqual(visible_context(world, 80), {"traffic": "clear", "driverStintSecondsRemaining": 3600,
                                                     "onPitRoad": False})
        self.assertEqual(visible_context(world, 82)["driverStintSecondsRemaining"], 3598)

    def test_future_feed_gap_is_published_only_after_it_starts(self):
        trace = Trace(90, 42, (Phase(START, 96, 3),))
        world = World("control", trace, gap=FeedGap(-145, 0))
        before = public_checkpoint(world, -145, "test-race", 1800, [])["input"]
        after = public_checkpoint(world, -140, "test-race", 1800, [])["input"]
        self.assertTrue(before["continuousProgress"])
        self.assertFalse(after["continuousProgress"])
        self.assertEqual(before["progress"], after["progress"])
        self.assertEqual(visible_context(world, -145), {"onPitRoad": False})
        self.assertEqual(visible_context(world, -140), {"interruptedCoverage": True})

    def test_all_families_have_blind_rows_without_future_visits_or_outcomes(self):
        with TemporaryDirectory() as folder:
            directory = Path(folder)
            generate(directory, seeds=2)
            with gzip.open(directory / "blind" / "holdout.jsonl.gz", "rt", encoding="utf-8") as source:
                public = list(map(json.loads, source))
            truth = [json.loads(line) for line in (directory / "opponent-truth.jsonl").read_text().splitlines()]
        self.assertEqual({row["scenario"] for row in truth}, SCENARIOS.keys())
        self.assertEqual(len(public), len(truth))
        self.assertEqual(len({row["id"] for row in public}), len(public))
        for observed, outcome in zip(public, truth, strict=True):
            self.assertLessEqual(outcome["fuelLiters"], observed["input"]["effectiveCapacityLiters"])
            self.assertNotIn("labels", observed)
            self.assertNotIn("fuelLiters", json.dumps(observed))
            self.assertNotIn("nextPitEntrySeconds", observed)
            self.assertTrue(all(visit["exitSeconds"] <= observed["sessionSeconds"] for visit in observed["input"]["pitVisits"]))


if __name__ == "__main__":
    unittest.main()
