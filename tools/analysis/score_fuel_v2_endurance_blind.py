"""Score the managed 4/6/12/24-hour replay against the frozen blind estimators."""
import argparse
import gzip
import importlib.util
import json
import math
from collections import defaultdict
from pathlib import Path


def load_forecast(path):
    spec = importlib.util.spec_from_file_location(path.stem, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.forecast


def score(directory, blind_calls):
    result = defaultdict(dict)
    methods = ("V2", "Blind 1", "Blind 2")
    files = sorted(directory.glob("endurance-*-observations.jsonl.gz"))
    if len(files) != 16:
        raise ValueError(f"Expected 16 hour/horizon datasets, found {len(files)}.")
    for observations in files:
        case = observations.name.removesuffix("-observations.jsonl.gz")
        outcomes = observations.with_name(case + "-outcomes.jsonl.gz")
        with gzip.open(observations, "rt") as inputs, gzip.open(outcomes, "rt") as answers:
            by_history = {mode: {name: dict(exact=0, under=0, called=0, lapErrors=[], fuelErrors=[])
                                 for name in methods} for mode in ("cold", "warm")}
            row_count = 0
            for observed, answer in zip(inputs, answers, strict=True):
                row_count += 1
                o, expected = map(json.loads, (observed, answer))
                assert o["id"] == expected["id"]
                truth = expected["truth"]
                for mode, counters in by_history.items():
                    evidence = o if mode == "warm" else o | {"exactHistoryNormalLiters": None}
                    estimates = [expected[mode], *(predict(evidence) for predict in blind_calls)]
                    common_fuel = all(est["fuelLiters"] is not None for est in estimates)
                    for name, est in zip(methods, estimates, strict=True):
                        metrics = counters[name]
                        if est["crossings"] is not None:
                            error = est["crossings"] - truth["crossings"]
                            metrics["lapErrors"].append(abs(error))
                            metrics["exact"] += error == 0
                            metrics["under"] += error < 0
                        metrics["called"] += est["canAdvise"]
                        if common_fuel:
                            metrics["fuelErrors"].append(abs(est["fuelLiters"] - truth["fuelLiters"]))
            assert row_count == 10000

        for mode, counters in by_history.items():
            for metrics in counters.values():
                laps = sorted(metrics.pop("lapErrors"))
                fuel = sorted(metrics.pop("fuelErrors"))
                metrics["forecasts"] = len(laps)
                metrics["p95AbsoluteLaps"] = laps[math.ceil(.95 * len(laps)) - 1] if laps else None
                metrics["commonFuelForecasts"] = len(fuel)
                metrics["p95AbsoluteLiters"] = fuel[math.ceil(.95 * len(fuel)) - 1] if fuel else None
            result[case][mode] = counters
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("blind_1", type=Path)
    parser.add_argument("blind_2", type=Path)
    args = parser.parse_args()
    metrics = score(args.directory, (load_forecast(args.blind_1), load_forecast(args.blind_2)))
    (args.directory / "endurance-blind-results.json").write_text(json.dumps(metrics, indent=2) + "\n")
    for case, modes in metrics.items():
        print(case, {name: (result["exact"], round(result["p95AbsoluteLiters"], 3))
                     for name, result in modes["warm"].items()})
