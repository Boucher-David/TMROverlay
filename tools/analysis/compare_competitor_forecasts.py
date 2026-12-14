"""Score locked blind opponent forecasts against the same held-out races."""

import argparse
import gzip
import json
import math
import random
from collections import defaultdict
from pathlib import Path
from statistics import mean

from tools.analysis.benchmark_competitor_strategy import HORIZONS, blind_id, is_holdout, next_entry_outcome, pairs


def load_predictions(path):
    opener = gzip.open if path.suffix == ".gz" else open
    with opener(path, "rt", encoding="utf-8") as file:
        result = {}
        for item in map(json.loads, file):
            key = item["id"]
            if key in result:
                raise ValueError(f"Duplicate prediction {key} in {path}")
            result[key] = item
    return result


def checked_fuel(interval, capacity):
    if interval is None:
        return None
    low, high = interval["lowerLiters"], interval["upperLiters"]
    # Blind exports round an exact capacity endpoint to five or six decimal places.
    exceeds_capacity = high > capacity and high not in (round(capacity, 5), round(capacity, 6))
    if not math.isfinite(low) or not math.isfinite(high) or not 0 <= low <= high or exceeds_capacity:
        raise ValueError(f"Invalid interval {interval} for capacity {capacity}")
    return min(low, capacity), min(high, capacity)


def interval_result(bounds, actual):
    low, high = bounds
    width = high - low
    return low <= actual <= high, width, width + 20 * max(0, low - actual, actual - high)


def summarize_intervals(rows):
    return {"intervals": len(rows), "coverage": mean(row[0] for row in rows),
            "meanWidthLiters": mean(row[1] for row in rows), "intervalScore90": mean(row[2] for row in rows)} if rows else {"intervals": 0}


def race_bootstrap(by_race, reference, comparison):
    race_ids = sorted(by_race[reference])
    rng = random.Random(71950)
    differences = []
    for _ in range(1000):
        sample = rng.choices(race_ids, k=len(race_ids))
        errors = sum(by_race[reference][race][0] - by_race[comparison][race][0] for race in sample)
        count = sum(by_race[reference][race][1] for race in sample)
        differences.append(errors / count)
    differences.sort()
    return [differences[24], differences[974]]


def compare(directory, files, reference=None, all_checkpoints=False):
    first_party = load_predictions(directory / "opponent-forecasts.jsonl")
    blind = {path.name.split(".")[0]: load_predictions(path) for path in files}
    if reference is not None and reference not in blind:
        raise ValueError(f"Unknown forecast reference {reference}")
    fuel_methods = {name for name, predictions in {"ours": first_party, **blind}.items()
                    if any(record.get("conditionalFuel") is not None for record in predictions.values())}
    expected = {blind_id(key) for key in first_party}
    for name, records in blind.items():
        if records.keys() != expected:
            raise ValueError(f"{name} has {len(expected - records.keys())} missing and {len(records.keys() - expected)} extra predictions")

    errors = {h: defaultdict(lambda: defaultdict(lambda: [0.0, 0])) for h in HORIZONS}
    groups = {h: defaultdict(lambda: defaultdict(list)) for h in HORIZONS}
    availability = {h: defaultdict(int) for h in HORIZONS}
    actual_entries = {h: defaultdict(lambda: defaultdict(list)) for h in HORIZONS}
    fuel = defaultdict(list)
    same_fuel_checkpoints = defaultdict(list)
    common_interval_scores = defaultdict(lambda: defaultdict(lambda: [0.0, 0]))
    scored_fuel_checkpoints = defaultdict(lambda: defaultdict(list))
    scenario_fuel = defaultdict(lambda: defaultdict(list))
    scenario_counts = defaultdict(int)
    censored = defaultdict(int)

    for observed, truth in pairs(directory):
        evidence = observed["input"]
        race = evidence["raceId"]
        if not all_checkpoints and not is_holdout(race):
            continue
        key = observed["id"]
        own = first_party[key]
        scenario = truth.get("scenario")
        if scenario:
            scenario_counts[scenario] += 1
        methods = {"ours": own, **{name: values[blind_id(key)] for name, values in blind.items()}}
        fuel_rows = {}
        for name, estimate in methods.items():
            bounds = checked_fuel(estimate.get("conditionalFuel"), evidence["effectiveCapacityLiters"])
            if bounds:
                result = interval_result(bounds, truth["fuelLiters"])
                fuel[name].append(result)
                fuel_group = "after-visible-visit" if any(visit["stallSeconds"] > 0 for visit in evidence["pitVisits"]) else "before-visible-visit"
                scored_fuel_checkpoints[name][fuel_group].append(result)
                fuel_rows[name] = result
                if scenario:
                    scenario_fuel[scenario][name].append(result)
        if fuel_rows.keys() == fuel_methods:
            for name, result in fuel_rows.items():
                same_fuel_checkpoints[name].append(result)
                totals = common_interval_scores[name][race]
                totals[0] += result[2]
                totals[1] += 1

        for horizon in HORIZONS:
            outcome = next_entry_outcome(observed["sessionSeconds"], horizon, truth)
            if outcome is None:
                censored[horizon] += 1
                continue
            original = own["nextPitEntry"][str(horizon)]
            candidates = {"ours": original["stintAge"], "cohort-baseline": original["cohortRate"]}
            if "managedV2" in original:
                candidates["managed-v2-calibrated"] = original["managedV2"]
            candidates.update({name: item["nextPitEntry"].get(str(horizon)) for name, item in methods.items() if name != "ours"})
            for name, p in candidates.items():
                if p is not None:
                    if not math.isfinite(p) or not 0 <= p <= 1:
                        raise ValueError(f"Invalid probability {p} for {name}/{key}/{horizon}")
                    availability[horizon][name] += 1
                used = original["cohortRate"] if p is None else p
                squared_error = (used - outcome) ** 2
                totals = errors[horizon][name][race]
                totals[0] += squared_error
                totals[1] += 1
                for group in (observed["raceType"], "caution" if observed["underCaution"] else "green",
                              "from-grid" if evidence["watchedFromGrid"] else "late-join",
                              "matched-history" if evidence.get("historyMatchesCarLayoutBuildAndRules") else "no-matched-history",
                              "continuous-progress" if evidence.get("continuousProgress") else "interrupted-progress"):
                    groups[horizon][group][name].append(squared_error)
                if scenario:
                    groups[horizon][scenario][name].append(squared_error)
                    groups[horizon][f'{scenario}/{truth["variant"]}'][name].append(squared_error)
                if outcome:
                    actual_entries[horizon][truth["nextPitKind"]][name].append(used)

    pit_results = {}
    for horizon, methods in errors.items():
        n = sum(value[1] for value in methods["ours"].values())
        pit_results[horizon] = {"scored": n, "censored": censored[horizon], "methods": {
            name: {"brier": sum(pair[0] for pair in rows.values()) / n,
                   "probabilityCoverage": availability[horizon][name] / n,
                   **({"prototypeMinusThisRaceBootstrap95": race_bootstrap(methods, "ours", name)} if name != "ours" else {}),
                   **({"managedV2MinusThisRaceBootstrap95": race_bootstrap(methods, "managed-v2-calibrated", name)}
                      if name in blind and "managed-v2-calibrated" in methods else {}),
                   **({"referenceMinusThisRaceBootstrap95": race_bootstrap(methods, reference, name)}
                      if reference is not None and name != reference else {})}
            for name, rows in methods.items()
        }, "cohorts": {group: {"checkpoints": len(values["ours"]), "brier": {name: mean(scores) for name, scores in values.items()}}
                      for group, values in groups[horizon].items()},
            "positiveCasesByPitType": {kind: {"checkpoints": len(values["ours"]),
                                            "meanForecast": {name: mean(scores) for name, scores in values.items()}}
                                       for kind, values in actual_entries[horizon].items()}}
    common_fuel = {name: summarize_intervals(rows) for name, rows in same_fuel_checkpoints.items()}
    if reference in common_interval_scores:
        for name, scores in common_fuel.items():
            if name != reference:
                scores["referenceMinusThisRaceBootstrap95"] = race_bootstrap(common_interval_scores, reference, name)

    result = {"heldOutCheckpoints": len(first_party), "referenceModel": reference, "nextPitEntry": pit_results,
              "fuelIntervals": {name: {"availability": len(fuel[name]) / len(first_party), **summarize_intervals(fuel[name]),
                                        "byVisit": {group: summarize_intervals(sample) for group, sample in scored_fuel_checkpoints[name].items()}}
                                for name in ("ours", *blind)},
              "fuelIntervalsOnCommonCheckpoints": common_fuel,
              "fuelByScenario": {
                  scenario: {name: {"availability": len(scenario_fuel[scenario][name]) / count,
                                    **summarize_intervals(scenario_fuel[scenario][name])}
                             for name in ("ours", *blind)}
                  for scenario, count in scenario_counts.items()}}
    (directory / "opponent-blind-comparison.json").write_text(json.dumps(result, indent=2, allow_nan=False) + "\n")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("predictions", nargs="+", type=Path)
    parser.add_argument("--reference", help="Also compare each method against this forecast filename stem")
    args = parser.parse_args()
    print(json.dumps(compare(args.directory, args.predictions, args.reference), indent=2))
