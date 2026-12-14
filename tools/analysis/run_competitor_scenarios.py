"""Generate and score controlled competitor replays."""

import argparse
import gzip
import json
from collections import Counter, defaultdict
from pathlib import Path

from tools.analysis.benchmark_competitor_strategy import HORIZONS, blind_id, blind_observation, next_entry_outcome, pairs, score
from tools.analysis.compare_competitor_forecasts import compare, load_predictions
from tools.analysis.competitor_preflight_scenarios import preflight_rows
from tools.analysis.competitor_scenario_observations import scenario_rows


def generate(directory, seeds, seed_offset=0, service_evidence=False, *, preflight=False):
    blind = directory / "blind"
    blind.mkdir(parents=True, exist_ok=True)
    replay_rows = preflight_rows if preflight else scenario_rows
    with (directory / "opponent-observations.jsonl").open("w", encoding="utf-8") as public, (
        directory / "opponent-truth.jsonl").open("w", encoding="utf-8") as private, (
        gzip.open(blind / "holdout.jsonl.gz", "wt", encoding="utf-8")) as holdout:
        for observed, truth in replay_rows(seeds, seed_offset, service_evidence):
            for record, stream in ((observed, public), (truth, private), (blind_observation(observed), holdout)):
                print(json.dumps(record, allow_nan=False), file=stream)


def signatures(directory, prediction_paths):
    predictions = {path.name.split(".")[0]: load_predictions(path) for path in prediction_paths}
    exact_matches = defaultdict(list)
    context_matches = defaultdict(list)
    results = defaultdict(Counter)
    for observed, truth in pairs(directory):
        row_id = observed.pop("id")
        case = truth["scenario"]
        context = observed.pop("raceContext")
        signature = json.dumps(observed, sort_keys=True)
        disclosure = json.dumps(context, sort_keys=True)
        rates = tuple(predictions[name][blind_id(row_id)]["nextPitEntry"].get(str(horizon))
                      for name in predictions for horizon in HORIZONS)
        bands = tuple((band["lowerLiters"], band["upperLiters"]) if band else None for band in
                      (predictions[name][blind_id(row_id)].get("conditionalFuel") for name in predictions))
        outcomes = tuple(next_entry_outcome(observed["sessionSeconds"], h, truth) for h in HORIZONS)
        exact_matches[(case, signature, disclosure)].append((rates, bands, outcomes, truth["fuelLiters"]))
        context_matches[(case, signature)].append((disclosure, rates, bands))
        for h, outcome in zip(HORIZONS, outcomes):
            results[case][f"censored{h}"] += outcome is None
            results[case][f"entries{h}"] += outcome is True
        results[case]["checkpoints"] += 1
    for (case, _, _), rows in exact_matches.items():
        if len(rows) < 2:
            continue
        rates, bands, outcomes, fuel = zip(*rows)
        results[case]["identicalObservationGroups"] += 1
        results[case]["sameObservationDifferentOutcomes"] += len(set(outcomes)) > 1 or max(fuel) - min(fuel) > 1.0
        results[case]["invarianceViolations"] += len(set(rates)) > 1 or len(set(bands)) > 1
    for (case, _), rows in context_matches.items():
        context, rates, bands = zip(*rows)
        if len(set(context)) > 1:
            results[case]["otherwiseMatchedGroupsWithDifferentContext"] += 1
            results[case]["differentContextChangedForecast"] += len(set(rates)) > 1 or len(set(bands)) > 1
    return {case: dict(counts) for case, counts in sorted(results.items())}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("generate", "baseline", "score"))
    parser.add_argument("directory", type=Path)
    parser.add_argument("predictions", nargs="*", type=Path)
    parser.add_argument("--seeds", type=int, default=128, help="Counterfactual groups per scenario")
    parser.add_argument("--seed-offset", type=int, default=0, help="Starting seed for a disjoint draw")
    parser.add_argument("--service-evidence", action="store_true", help="Expose verified synthetic limits at completed visits")
    parser.add_argument("--preflight", action="store_true", help="Generate the three live-validation rehearsals")
    parser.add_argument("--training-directory", type=Path)
    args = parser.parse_args()
    if args.action == "generate":
        if args.seeds < 1:
            parser.error("--seeds must be positive")
        if args.seed_offset < 0:
            parser.error("--seed-offset cannot be negative")
        generate(args.directory, args.seeds, args.seed_offset, args.service_evidence, preflight=args.preflight)
    elif args.action == "baseline":
        if not args.training_directory:
            parser.error("baseline requires a previously generated --training-directory")
        score(args.directory, training_directory=args.training_directory)
    else:
        if not args.predictions:
            parser.error("score requires at least one locked prediction file")
        compare(args.directory, args.predictions, all_checkpoints=True)
        result = signatures(args.directory, args.predictions)
        (args.directory / "scenario-controls.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
        print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
