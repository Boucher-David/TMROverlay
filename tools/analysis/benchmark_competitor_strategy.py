"""Replay synthetic competitor observations with fuel and outcomes withheld."""

import argparse
import gzip
import hashlib
import json
from collections import Counter, defaultdict
from pathlib import Path
from statistics import mean

from tools.analysis.benchmark_fuel_v2_observers import spotter_rows


HORIZONS = (120, 300)


def generate(directory, seed_offset=0):
    with (directory / "opponent-observations.jsonl").open("w") as observations, (
        directory / "opponent-truth.jsonl"
    ).open("w") as outcomes:
        for observation, truth in spotter_rows(opponents=True, seed_offset=seed_offset):
            observations.write(json.dumps(observation, allow_nan=False) + "\n")
            outcomes.write(json.dumps(truth, allow_nan=False) + "\n")


def pairs(directory):
    with (directory / "opponent-observations.jsonl").open() as observations, (
        directory / "opponent-truth.jsonl"
    ).open() as outcomes:
        for observation, outcome in zip(observations, outcomes, strict=True):
            observed, truth = json.loads(observation), json.loads(outcome)
            if observed["id"] != truth["id"]:
                raise ValueError(f"Mismatched simulation checkpoint {observed['id']}")
            yield observed, truth


def blind_id(value):
    return hashlib.sha256(f"competitor-forecast/v1/{value}".encode()).hexdigest()[:24]


def blind_observation(observed):
    evidence = observed["input"]
    race_id = evidence["raceId"]
    race, entry = blind_id(race_id), blind_id(f'{race_id}/{evidence["entryId"]}')
    return observed | {"id": blind_id(observed["id"]), "input": evidence | {
        "raceId": race, "entryId": entry,
        "pitVisits": [visit | {"raceId": race, "entryId": entry} for visit in evidence["pitVisits"]]
    }}


def blind_pack(directory):
    destination = directory / "blind"
    destination.mkdir(exist_ok=True)
    (destination / "README.md").write_text(
        """# Blind opponent forecast challenge

Each line is a checkpoint for one simulated competitor. `input` contains only the scoped prior history and spectator observations available at that checkpoint. `progress` reports green and caution laps. `pitVisits` contains completed, visible visits through the checkpoint. Its stall duration is observed, and service type is hidden. `sessionSeconds`, `raceType`, and `underCaution` are public. `localCheckpoint` is always null. The opaque race, entry, and checkpoint IDs are for grouping and matching.

`training.jsonl.gz` includes `labels` with `pit120` and `pit300` (true, false, or null for a censored outcome) and actual `fuelLiters`. `holdout.jsonl.gz` has the same inputs with no labels. The split is by whole race. Use only the labeled training races and the current checkpoint's supplied evidence. Future observations from the held-out race are excluded from forecast inputs.

Produce one JSON object per holdout checkpoint in a gzip JSONL file:

```json
{"id":"<copy from input>","nextPitEntry":{"120":0.2,"300":0.45},"conditionalFuel":{"lowerLiters":28.0,"upperLiters":53.0}}
```

The probability refers to any next driven pit entry, regardless of reason. A finish or retirement can close the window without an entry. Null probabilities and a null fuel interval indicate an abstention. Intervals refer to fuel remaining at the checkpoint. Use only this directory. Keep forecasts fixed before scoring, and describe the features, calibration and uncertainty assumptions in your notes.
""", encoding="utf-8")
    with gzip.open(destination / "training.jsonl.gz", "wt", compresslevel=3) as training, (
        gzip.open(destination / "holdout.jsonl.gz", "wt", compresslevel=3)
    ) as holdout:
        for observed, truth in pairs(directory):
            evidence = observed["input"]
            race_id = evidence["raceId"]
            packet = blind_observation(observed)
            if is_holdout(race_id):
                holdout.write(json.dumps(packet, allow_nan=False) + "\n")
            else:
                packet["labels"] = {f"pit{horizon}": next_entry_outcome(observed["sessionSeconds"], horizon, truth)
                                    for horizon in HORIZONS} | {"fuelLiters": truth["fuelLiters"]}
                training.write(json.dumps(packet, allow_nan=False) + "\n")


def is_holdout(race_id):
    return int(race_id.rsplit("-", 1)[1]) % 5 == 0


def next_entry_outcome(now, horizon, truth):
    deadline = min(now + horizon, truth["terminalSeconds"])
    available_to = truth["recordingEndSeconds"]
    next_entry = truth["nextPitEntrySeconds"]
    if next_entry is not None and now < next_entry <= deadline and (available_to is None or next_entry <= available_to):
        return True
    if available_to is not None and available_to < deadline:
        return None
    return False


def last_observed_service_opportunity(evidence):
    return next((visit for visit in reversed(evidence["pitVisits"]) if visit["stallSeconds"] > 0), None)


def observed_stint_age(observed):
    evidence = observed["input"]
    if not evidence["continuousProgress"]:
        return None
    visit = last_observed_service_opportunity(evidence)
    if visit is not None:
        return observed["sessionSeconds"] - visit["exitSeconds"]
    return observed["sessionSeconds"] if evidence["watchedFromGrid"] else None


def conditional_fuel_range(observed):
    """Conservative fuel bounds conditioned on synthetic comparable-car priors."""
    evidence = observed["input"]
    history = evidence["history"]
    if not evidence["continuousProgress"] or not evidence["historyMatchesCarLayoutBuildAndRules"] or not history:
        return None
    capacity = evidence["effectiveCapacityLiters"]
    visit = last_observed_service_opportunity(evidence)
    if visit is None:
        if not evidence["watchedFromGrid"]:
            return None
        origin = {"greenLaps": 0, "cautionLaps": 0}
        starts = [row["gridFuelLiters"] for row in history]
        initial_low, initial_high = min(starts) * .90, min(capacity, max(starts) * 1.10)
        source = "synthetic-grid-priors"
    else:
        origin = visit["progressAtExit"]
        initial_low, initial_high = 0, capacity
        source = "ambiguous-pit-service"

    minimum_used, maximum_used = 0, 0
    for lap_kind, burn_key in (("greenLaps", "greenBurnLitersPerLap"), ("cautionLaps", "cautionBurnLitersPerLap")):
        laps = evidence["progress"][lap_kind] - origin[lap_kind]
        if laps < 0:
            return None
        burn = [row[burn_key] for row in history]
        minimum_used += laps * min(burn) * .90
        maximum_used += laps * max(burn) * 1.15
    if initial_high < minimum_used:
        return None
    return {"lowerLiters": max(0, initial_low - maximum_used), "upperLiters": initial_high - minimum_used, "source": source}


def cohort_keys(observed):
    coarse = observed["raceType"], observed["underCaution"]
    age = observed_stint_age(observed)
    return coarse, None if age is None else (*coarse, min(8, int(age // 300)))


def managed_key(coarse, forecast):
    return ("managed", *coarse, min(8, int(forecast["expectedLaps"] // 3))) if forecast else None


def train(directory, managed):
    counts = {horizon: defaultdict(Counter) for horizon in HORIZONS}
    for observed, truth in pairs(directory):
        if is_holdout(observed["input"]["raceId"]):
            continue
        coarse, detailed = cohort_keys(observed)
        managed_group = managed_key(coarse, managed.get(observed["id"]))
        for horizon, groups in counts.items():
            outcome = next_entry_outcome(observed["sessionSeconds"], horizon, truth)
            if outcome is None:
                continue
            groups[()][outcome] += 1
            groups[coarse][outcome] += 1
            if detailed is not None:
                groups[detailed][outcome] += 1
            if managed_group is not None:
                groups[managed_group][outcome] += 1
    return counts


def probability(counts, prior, weight):
    return (counts[True] + prior * weight) / (counts.total() + weight)


def pit_probabilities(observed, counts, managed_forecast=None):
    coarse, detailed = cohort_keys(observed)
    base = probability(counts[()], .5, 2)
    cohort = probability(counts[coarse], base, 16)
    age = counts.get(detailed, Counter())
    conditional = probability(age, cohort, 24) if age.total() >= 24 else None
    managed = counts.get(managed_key(coarse, managed_forecast), Counter())
    return {"fleetRate": base, "cohortRate": cohort, "stintAge": conditional,
            "managedV2": probability(managed, cohort, 24) if managed.total() >= 24 else None}


def managed_forecasts(directory, *, required=False):
    measures = directory / "opponent-v2.jsonl"
    if not required and not measures.exists():
        return {}
    with measures.open(encoding="utf-8") as forecasts:
        return {record["id"]: record["forecast"] for record in map(json.loads, forecasts)}


def score(directory, training_directory=None):
    metrics = {horizon: {"scored": 0, "censored": 0, "positives": 0, "ageEstimates": 0,
                         "squaredError": Counter(), "calibration": defaultdict(Counter)} for horizon in HORIZONS}
    ranges, intervals = Counter(), defaultdict(list)
    test_races = set()
    observed_kinds = Counter()
    terminal_kinds = Counter()
    v2 = managed_forecasts(directory, required=training_directory is not None)
    if training_directory is None:
        counts = train(directory, v2)
    else:
        if directory.resolve() == training_directory.resolve():
            raise ValueError("Controlled scoring requires a separate training directory")
        counts = train(training_directory, managed_forecasts(training_directory, required=True))
    v2_errors = []
    with (directory / "opponent-forecasts.jsonl").open("w") as forecasts:
        for observed, truth in pairs(directory):
            race = observed["input"]["raceId"]
            if training_directory is None and not is_holdout(race):
                continue
            test_races.add(race)
            terminal_kinds[truth["terminal"]] += 1
            if truth["nextPitKind"] is not None:
                observed_kinds[truth["nextPitKind"]] += 1
            fuel = conditional_fuel_range(observed)
            ranges["samples"] += 1
            if fuel:
                source = fuel["source"]
                ranges["estimated"] += 1
                intervals[source].append((fuel["lowerLiters"] <= truth["fuelLiters"] <= fuel["upperLiters"],
                                          fuel["upperLiters"] - fuel["lowerLiters"]))
            point = v2.get(observed["id"])
            if point and truth["lapsUntilRoutineStop"] is not None:
                v2_errors.append(abs(point["expectedLaps"] - truth["lapsUntilRoutineStop"]))
            report = {"id": observed["id"], "conditionalFuel": fuel, "nextPitEntry": {}}
            for horizon, stats in metrics.items():
                estimates = pit_probabilities(observed, counts[horizon], point)
                report["nextPitEntry"][str(horizon)] = estimates
                outcome = next_entry_outcome(observed["sessionSeconds"], horizon, truth)
                if outcome is None:
                    stats["censored"] += 1
                    continue
                stats["scored"] += 1
                stats["positives"] += outcome
                age = estimates["stintAge"]
                stats["ageEstimates"] += age is not None
                # The strongest simple baseline fills abstentions for full-field scoring.
                forecast = estimates["cohortRate"] if age is None else age
                for name, p in {"fleetRate": estimates["fleetRate"], "cohortRate": estimates["cohortRate"],
                                "stintAgeWithFallback": forecast,
                                "managedV2WithFallback": estimates["cohortRate"] if estimates["managedV2"] is None else estimates["managedV2"]}.items():
                    stats["squaredError"][name] += (p - outcome) ** 2
                band = stats["calibration"][min(9, int(forecast * 10))]
                band["count"] += 1
                band["positives"] += outcome
                band["probabilitySum"] += forecast
            forecasts.write(json.dumps(report, allow_nan=False) + "\n")

    for stats in metrics.values():
        stats["brier"] = {name: total / stats["scored"] for name, total in stats.pop("squaredError").items()}
        stats["calibration"] = {key: {"count": value["count"], "forecastMean": value["probabilitySum"] / value["count"],
                                      "observedRate": value["positives"] / value["count"]}
                                for key, value in sorted(stats["calibration"].items())}
    result = {"heldOutRaces": len(test_races), "fuelRanges": dict(ranges), "nextPitEntry": metrics,
              "upcomingPitTypeCheckpoints": dict(observed_kinds), "terminalTypeCheckpoints": dict(terminal_kinds),
              "fuelBySource": {source: {"count": len(rows), "coverage": mean(covered for covered, _ in rows),
                                        "meanWidthLiters": mean(width for _, width in rows)}
                               for source, rows in intervals.items()},
              "existingV2RoutineStop": {"count": len(v2_errors), "meanAbsoluteLaps": mean(v2_errors) if v2_errors else None}}
    (directory / "opponent-results.json").write_text(json.dumps(result, indent=2, allow_nan=False) + "\n")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("generate", "blind", "score"))
    parser.add_argument("directory", type=Path)
    parser.add_argument("--seed-offset", type=int, default=0, help="Shift simulation seeds and identifiers for a fresh race draw")
    args = parser.parse_args()
    if args.seed_offset < 0 or (args.seed_offset and args.action != "generate"):
        parser.error("Use a nonnegative --seed-offset with generate")
    args.directory.mkdir(parents=True, exist_ok=True)
    if args.action == "generate":
        generate(args.directory, args.seed_offset)
    elif args.action == "blind":
        blind_pack(args.directory)
    else:
        print(json.dumps(score(args.directory), indent=2))
