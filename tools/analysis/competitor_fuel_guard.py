"""Keep plausible low-fuel outcomes inside a spectator fuel interval."""

import argparse
import gzip
import json
from math import isfinite
from pathlib import Path
from tempfile import NamedTemporaryFile

from tools.analysis.compare_competitor_forecasts import checked_fuel, load_predictions
from tools.analysis.competitor_fuel_evidence import FuelBounds, burn_bounds


def observed_transfer_limit(visit):
    """Only a published service limit constrains the amount that could be added."""
    limit = visit.get("fuelTransferLimitLiters")
    if type(limit) in (int, float) and isfinite(limit) and limit >= 0:
        return float(limit)
    return None


def guard_interval(evidence, interval, *, cover_all_low_fill=False):
    if interval is None:
        return interval, "unavailable"
    history = evidence["history"]
    if not evidence["continuousProgress"] or not evidence["historyMatchesCarLayoutBuildAndRules"] or not history:
        return None, "unavailable"

    stations = [visit for visit in evidence["pitVisits"] if visit["stallSeconds"] > 0]
    if not stations:
        return (interval, "no-stationary-visit") if evidence["watchedFromGrid"] else (None, "unavailable")

    capacity = evidence["effectiveCapacityLiters"]
    # The oldest retained visit may follow earlier, unobserved visits.
    # Use an unknown arrival at that visit and let later progress constrain it.
    origin = stations[0]["progressAtExit"]
    arriving = FuelBounds(0.0, capacity)

    for visit in stations[:-1]:
        progress = visit["progressAtExit"]
        burn = burn_bounds(origin, progress, history)
        arriving = arriving.after_burn(burn) if burn else None
        if arriving is None:
            return None, "inconsistent-progress"
        maximum_added = observed_transfer_limit(visit)
        arriving = arriving.after_service(capacity if maximum_added is None else maximum_added, capacity)
        origin = progress

    visit = stations[-1]
    progress = visit["progressAtExit"]
    pre_service_burn = burn_bounds(origin, progress, history)
    subsequent_burn = burn_bounds(progress, evidence["progress"], history)
    arriving = arriving.after_burn(pre_service_burn) if pre_service_burn else None
    if arriving is None or subsequent_burn is None:
        return None, "inconsistent-progress"

    maximum_added = observed_transfer_limit(visit)
    if maximum_added is not None:
        reachable = arriving.after_service(maximum_added, capacity).after_burn(subsequent_burn)
        return fuel_interval(reachable), "observed-transfer-limit" if reachable else "inconsistent-transfer-limit"

    ordinary_low, ordinary_high = checked_fuel(interval, capacity)
    no_refuel = arriving.after_burn(subsequent_burn)
    # Use the same fractional tank limit as the splash hypothesis. This
    # describes a low-fuel alternative, with total transfer still unknown.
    splash = arriving.after_service(.20 * capacity, capacity).after_burn(subsequent_burn)
    low_fill = splash if cover_all_low_fill or no_refuel is None else no_refuel
    if low_fill is None:
        return interval, "progress-excludes-small-transfer"
    if not cover_all_low_fill and low_fill.upper >= ordinary_low:
        return interval, "no-disjoint-low-fill-below-range"
    # A disjoint low-fuel explanation deserves representation even where
    # the statistical model favors a larger refill.
    guarded = FuelBounds(min(low_fill.lower, ordinary_low), max(low_fill.upper, ordinary_high))
    return fuel_interval(guarded), "disjoint-low-fill" if not cover_all_low_fill else "all-plausible-low-fill"


def fuel_interval(bound):
    return dict(lowerLiters=bound.lower, upperLiters=bound.upper) if bound else None


def guard_forecasts(observations, predictions, output, *, cover_all_low_fill=False):
    if output.resolve() in (observations.resolve(), predictions.resolve()):
        raise ValueError("Write guarded forecasts to a separate output file")
    records = load_predictions(predictions)
    with NamedTemporaryFile(dir=output.parent, prefix=f".{output.name}.", delete=False) as temporary_file:
        temporary = Path(temporary_file.name)
    try:
        with (gzip.open(observations, "rt", encoding="utf-8") as archive,
              gzip.open(temporary, "wt", encoding="utf-8") as destination):
            for row in map(json.loads, archive):
                prediction = records.pop(row["id"])
                bounds, reason = guard_interval(row["input"], prediction.get("conditionalFuel"),
                                                cover_all_low_fill=cover_all_low_fill)
                result = prediction | {"calibratedFuel": prediction.get("conditionalFuel"),
                                       "conditionalFuel": bounds, "fuelRangeBasis": reason}
                print(json.dumps(result, allow_nan=False), file=destination)
            if records:
                raise ValueError(f"{len(records)} predictions have no observation")
        temporary.replace(output)
    finally:
        temporary.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("observations", type=Path, help="Blind holdout JSONL gzip archive")
    parser.add_argument("predictions", type=Path, help="Locked calibrated forecast file")
    parser.add_argument("output", type=Path)
    parser.add_argument("--cover-all-low-fill", action="store_true",
                        help="Compare against an interval that includes the whole plausible low-fill band")
    arguments = parser.parse_args()
    guard_forecasts(arguments.observations, arguments.predictions, arguments.output,
                    cover_all_low_fill=arguments.cover_all_low_fill)
