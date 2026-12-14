import gzip
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from tools.analysis.competitor_fuel_guard import guard_forecasts, guard_interval, observed_transfer_limit
from tools.analysis.competitor_scenario_observations import scenario_rows


class CompetitorFuelGuardTests(unittest.TestCase):
    def setUp(self):
        self.evidence = dict(history=[dict(greenBurnLitersPerLap=3, cautionBurnLitersPerLap=1)],
                             effectiveCapacityLiters=80, continuousProgress=True,
                             historyMatchesCarLayoutBuildAndRules=True, watchedFromGrid=True,
                             progress=dict(greenLaps=26, cautionLaps=0), pitVisits=[
                                 dict(stallSeconds=24, progressAtExit=dict(greenLaps=3, cautionLaps=0)),
                                 dict(stallSeconds=24, progressAtExit=dict(greenLaps=25, cautionLaps=0)),
                             ])
        self.forecast = dict(lowerLiters=40, upperLiters=72)

    def test_disjoint_no_refuel_alternative_widens_fuel_range(self):
        result, reason = guard_interval(self.evidence, self.forecast)
        self.assertEqual(reason, "disjoint-low-fill")
        self.assertEqual(result, {"lowerLiters": 0, "upperLiters": 72})

    def test_overlapping_band_and_distance_that_excludes_a_splash_preserve_calibration(self):
        overlap = dict(lowerLiters=10, upperLiters=24)
        self.assertEqual(guard_interval(self.evidence, overlap), (overlap, "no-disjoint-low-fill-below-range"))
        advanced = self.evidence | {"progress": dict(greenLaps=41, cautionLaps=0)}
        forecast = dict(lowerLiters=3, upperLiters=18)
        self.assertEqual(guard_interval(advanced, forecast), (forecast, "progress-excludes-small-transfer"))

    def test_published_service_limit_bounds_post_stop_fuel(self):
        for limit, upper in ((0, 17.9), (12, 29.9)):
            with self.subTest(limit=limit):
                self.evidence["pitVisits"][-1]["fuelTransferLimitLiters"] = limit
                result, reason = guard_interval(self.evidence, self.forecast)
                self.assertEqual(reason, "observed-transfer-limit")
                self.assertAlmostEqual(result["lowerLiters"], 0)
                self.assertAlmostEqual(result["upperLiters"], upper)

    def test_discontinuous_or_physically_inconsistent_evidence_abstains(self):
        self.assertEqual(guard_interval(self.evidence | {"continuousProgress": False}, self.forecast),
                         (None, "unavailable"))
        self.evidence["pitVisits"][-1]["fuelTransferLimitLiters"] = 0
        self.evidence["progress"]["greenLaps"] = 41
        self.assertEqual(guard_interval(self.evidence, self.forecast), (None, "inconsistent-transfer-limit"))

    def test_drive_through_cannot_supply_a_new_fuel_anchor(self):
        expected = guard_interval(self.evidence, self.forecast)
        self.evidence["pitVisits"].append(dict(stallSeconds=0, fuelTransferLimitLiters=80,
                                              progressAtExit=dict(greenLaps=26, cautionLaps=0)))
        self.assertEqual(guard_interval(self.evidence, self.forecast), expected)

    def test_invalid_transfer_limits_are_unknown(self):
        for value in (True, -1, None, float("inf"), "12"):
            self.assertIsNone(observed_transfer_limit({"fuelTransferLimitLiters": value}))

    def test_guard_preserves_the_calibrated_range_and_pit_risk_in_output(self):
        with TemporaryDirectory() as folder:
            observations = Path(folder) / "observations.jsonl.gz"
            predictions = Path(folder) / "predictions.jsonl.gz"
            output = Path(folder) / "guarded.jsonl.gz"
            risk = {"120": .2, "300": .4}
            with gzip.open(observations, "wt", encoding="utf-8") as archive:
                print(json.dumps(dict(id="checkpoint", input=self.evidence)), file=archive)
            with gzip.open(predictions, "wt", encoding="utf-8") as archive:
                print(json.dumps(dict(id="checkpoint", nextPitEntry=risk, conditionalFuel=self.forecast)), file=archive)
            guard_forecasts(observations, predictions, output)
            with gzip.open(output, "rt", encoding="utf-8") as archive:
                guarded = json.loads(archive.readline())
            self.assertEqual(guarded["nextPitEntry"], risk)
            self.assertEqual(guarded["calibratedFuel"], self.forecast)
            self.assertEqual(guarded["conditionalFuel"], {"lowerLiters": 0, "upperLiters": 72})

            with gzip.open(observations, "wt", encoding="utf-8"):
                pass
            with self.assertRaisesRegex(ValueError, "predictions have no observation"):
                guard_forecasts(observations, predictions, output)
            with gzip.open(output, "rt", encoding="utf-8") as archive:
                self.assertEqual(json.loads(archive.readline()), guarded)
            self.assertCountEqual(Path(folder).iterdir(), [observations, predictions, output])

    def test_simulator_publishes_only_explicit_synthetic_transfer_limits(self):
        standard = list(scenario_rows(1))
        qualifying = list(scenario_rows(1, seed_offset=101, service_evidence=True))
        self.assertNotEqual(standard[0][0]["input"]["raceId"], qualifying[0][0]["input"]["raceId"])
        for row, _ in standard:
            self.assertTrue(all("fuelTransferLimitLiters" not in visit for visit in row["input"]["pitVisits"]))
        equal_stalls = [(row, truth) for row, truth in qualifying if truth["scenario"] == "equal-stall-different-service"]
        expected = {"tires-only": 0, "short-fill": 12, "repair": None, "routine-fill": None}
        for row, truth in equal_stalls:
            self.assertEqual(row["input"]["pitVisits"][-1].get("fuelTransferLimitLiters"), expected[truth["variant"]])


if __name__ == "__main__":
    unittest.main()
