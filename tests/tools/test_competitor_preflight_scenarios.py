import unittest

from tools.analysis.competitor_fuel_guard import guard_interval
from tools.analysis.competitor_preflight_scenarios import caution_field, field_rows, preflight_rows


class CompetitorPreflightScenarioTests(unittest.TestCase):
    def test_same_history_and_pace_can_hide_a_sustained_burn_change(self):
        rows = list(preflight_rows(1, 0))
        solo, draft = ([row for row in rows if row[1]["variant"] == variant]
                       for variant in ("solo", "draft-to-solo"))
        self.assertEqual(len(solo), 6)
        self.assertEqual(len(draft), 6)
        for (observed, actual), (matched, matched_actual) in zip(solo, draft, strict=True):
            self.assertEqual(observed | {"id": matched["id"]}, matched)
            self.assertGreaterEqual(matched_actual["fuelLiters"], actual["fuelLiters"])
        self.assertGreater(draft[-1][1]["fuelLiters"] - solo[-1][1]["fuelLiters"], 7.5)
        advantage_at_release = draft[3][1]["fuelLiters"] - solo[3][1]["fuelLiters"]
        self.assertAlmostEqual(draft[-1][1]["fuelLiters"] - solo[-1][1]["fuelLiters"], advantage_at_release)

    def test_interrupted_stall_is_not_published_as_service_and_a_drive_through_does_not_restore_fuel(self):
        rows = list(preflight_rows(1, 0, service_evidence=True))
        tires, routine = ([row for row in rows if row[1]["scenario"] == "interrupted-pit-service"
                           and row[1]["variant"] == variant] for variant in ("tires", "routine"))
        self.assertEqual(len(tires), 7)
        band = dict(lowerLiters=20, upperLiters=50)
        self.assertTrue(tires[0][0]["raceContext"]["onPitRoad"])
        for (observed, _), (matched, _) in zip(tires[1:5], routine[1:5], strict=True):
            self.assertEqual(observed | {"id": matched["id"]}, matched)
            self.assertFalse(observed["input"]["continuousProgress"])
            self.assertIsNone(guard_interval(observed["input"], band)[0])
            self.assertTrue(all("fuelTransferLimitLiters" not in visit for visit in observed["input"]["pitVisits"]))
        self.assertGreater(routine[2][1]["fuelLiters"] - tires[2][1]["fuelLiters"], 30)

        recovered = tires[5][0]["input"]
        self.assertTrue(recovered["continuousProgress"])
        self.assertFalse(recovered["watchedFromGrid"])
        self.assertEqual(len(recovered["pitVisits"]), 2)
        self.assertEqual(recovered["pitVisits"][0]["stallSeconds"], 0)
        self.assertEqual(recovered["pitVisits"][-1]["exitSeconds"], tires[5][0]["sessionSeconds"])
        self.assertIsNotNone(guard_interval(recovered, band)[0])

    def test_fields_share_lane_slots_and_publish_only_earlier_same_group_entries(self):
        worlds = caution_field(29)
        by_entry = {world.name: world for world in worlds}
        all_visits = sorted((visit for world in worlds for visit in world.trace.visits), key=lambda visit: visit.entry)
        self.assertTrue(any(visit.inbound > 11 for visit in all_visits))
        for first, second in zip(all_visits, all_visits[1:]):
            self.assertGreaterEqual(second.stall_start - first.stall_start, 2.8 - 1e-9)

        counts = []
        for observed, _ in field_rows(1, 29):
            _, entry, seconds = observed["id"].split("/")
            eligible_count = observed["raceContext"]["eligiblePeers"]
            peers = [world for world in worlds if world.name != entry and world.context["eligiblePeers"] == eligible_count]
            known = sum(visit.entry <= float(seconds) for world in peers for visit in world.trace.visits)
            self.assertLessEqual(known, eligible_count)
            self.assertEqual(observed["raceContext"]["eligiblePeerEntries"], known)
            self.assertEqual(observed["raceContext"]["onPitRoad"], by_entry[entry].trace.pit_at(float(seconds)) is not None)
            counts.append(known)
        self.assertEqual(min(counts), 0)
        self.assertGreater(max(counts), 1)


if __name__ == "__main__":
    unittest.main()
