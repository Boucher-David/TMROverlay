"""Fuel hypotheses from the observations available to a spectator."""

from dataclasses import dataclass
from statistics import median


@dataclass(frozen=True)
class FuelHypotheses:
    low: float
    center: float
    high: float
    after_service: bool


@dataclass(frozen=True)
class FuelBounds:
    lower: float
    upper: float

    def after_burn(self, burn):
        if burn.lower > self.upper:
            return None
        return FuelBounds(max(0.0, self.lower - burn.upper), self.upper - burn.lower)

    def after_service(self, maximum_added, capacity):
        return FuelBounds(self.lower, min(capacity, self.upper + maximum_added))


def burn_bounds(start, end, history):
    lower, upper = 0.0, 0.0
    for progress, burn in (("greenLaps", "greenBurnLitersPerLap"), ("cautionLaps", "cautionBurnLitersPerLap")):
        distance = end[progress] - start[progress]
        if distance < 0:
            return None
        samples = [sample[burn] for sample in history]
        lower += distance * min(samples) * .90
        upper += distance * max(samples) * 1.15
    return FuelBounds(lower, upper)


def service_hypotheses(arrival, capacity, history, stall_seconds):
    """A stationary car can take no fuel, a splash, or a routine fill."""
    if stall_seconds <= 0:
        return [(arrival, 1.0)]

    relative_duration = stall_seconds / history["serviceSeconds"]
    burn = history["greenBurnLitersPerLap"]
    reserve = history["routineStopReserveLiters"]
    fuel_pressure = max(0.0, min(1.0, (reserve + 4 * burn - arrival) / (4 * burn)))
    routine_duration = max(0.0, 1.0 - abs(relative_duration - 1.0) / 0.7)
    routine_weight = 0.05 + 0.80 * fuel_pressure * routine_duration
    splash_weight = 0.05 + 0.35 * max(0.0, 1.0 - abs(relative_duration - 0.6) / 0.6)
    splash_weight *= 1.0 - routine_weight
    splash = arrival + min(0.2 * capacity, max(burn, 0.22 * stall_seconds))
    routine = max(arrival, history["routineExitFuelLiters"])
    return [(arrival, 1.0 - routine_weight - splash_weight),
            (min(capacity, splash), splash_weight),
            (min(capacity, routine), routine_weight)]


def consumed_between(start, end, history):
    green = end["greenLaps"] - start["greenLaps"]
    caution = end["cautionLaps"] - start["cautionLaps"]
    if green < 0 or caution < 0:
        return None
    return green * history["greenBurnLitersPerLap"] + caution * history["cautionBurnLitersPerLap"]


def fuel_hypotheses(evidence):
    history = evidence["history"]
    if not evidence["continuousProgress"] or not evidence["historyMatchesCarLayoutBuildAndRules"] or not history:
        return None
    # A drive-through provides timing evidence and leaves the fuel anchor in place.
    stops = [visit for visit in evidence["pitVisits"] if visit["stallSeconds"] > 0]
    from_grid = evidence["watchedFromGrid"]
    if not from_grid and not stops:
        return None

    capacity = evidence["effectiveCapacityLiters"]
    candidates = []
    for sample in history:
        if from_grid:
            origins = [(sample["gridFuelLiters"], {"greenLaps": 0, "cautionLaps": 0})]
        else:
            # Arrival fuel at the first visible stop is unknown in a late join.
            origins = [(arrival, stops[0]["progressAtExit"])
                       for arrival in (sample["routineStopReserveLiters"], capacity / 2, capacity)]
        for remaining, origin in origins:
            if not stops:
                burned = consumed_between(origin, evidence["progress"], sample)
                if burned is None:
                    return None
                candidates.append((max(0.0, remaining - burned), 1.0))
                continue

            for stop in stops[:-1]:
                # Carry forward the weighted state at older stops. Keep the
                # separate fuel hypotheses at the most recent service.
                following = stop["progressAtExit"]
                burned = consumed_between(origin, following, sample)
                if burned is None:
                    return None
                outcomes = service_hypotheses(max(0.0, remaining - burned), capacity, sample, stop["stallSeconds"])
                remaining = sum(fuel * weight for fuel, weight in outcomes)
                origin = following

            latest = stops[-1]
            arrival_burn = consumed_between(origin, latest["progressAtExit"], sample)
            exit_burn = consumed_between(latest["progressAtExit"], evidence["progress"], sample)
            if arrival_burn is None or exit_burn is None:
                return None
            outcomes = service_hypotheses(max(0.0, remaining - arrival_burn), capacity, sample, latest["stallSeconds"])
            candidates.extend((max(0.0, fuel - exit_burn), weight) for fuel, weight in outcomes)

    ordered = sorted(candidates)
    total = sum(weight for _, weight in ordered)
    low, center, high = (weighted_quantile(ordered, total * fraction) for fraction in (.05, .5, .95))
    return FuelHypotheses(low, center, high, after_service=bool(stops))


def weighted_quantile(ordered, threshold):
    for value, weight in ordered:
        threshold -= weight
        if threshold <= 0:
            return value
    return ordered[-1][0]


def race_features(row, managed, fuel):
    evidence = row["input"]
    progress = evidence["progress"]
    visits = evidence["pitVisits"]
    stationary = [visit for visit in visits if visit["stallSeconds"] > 0]
    now = row["sessionSeconds"]
    distance = sum(progress.values())
    capacity = evidence["effectiveCapacityLiters"]
    history = evidence["history"]
    matched = evidence["historyMatchesCarLayoutBuildAndRules"] and bool(history)
    missing = float("nan")

    def history_median(key):
        return median(sample[key] for sample in history) if matched else missing

    def age(prior):
        if prior:
            visit = prior[-1]
            since = distance - sum(visit["progressAtExit"].values())
            return now - visit["exitSeconds"], since
        return (now, distance) if evidence["watchedFromGrid"] else (missing, missing)

    latest = stationary[-1] if stationary else None
    latest_seconds, latest_laps = age(visits)
    service_seconds, service_laps = age(stationary)
    stint_distances = [sum(b["progressAtExit"].values()) - sum(a["progressAtExit"].values())
                       for a, b in zip(stationary, stationary[1:])]
    lane_seconds = sum(visit["pitRoadSeconds"] for visit in visits)
    observed_pace = ((now - lane_seconds) / distance if distance and evidence["watchedFromGrid"]
                     and len(visits) < 8 else missing)
    live_stint_pace = service_seconds / service_laps if service_laps > 0 and visits and visits[-1] is latest else missing
    burn = history_median("greenBurnLitersPerLap")
    reserve = history_median("routineStopReserveLiters")
    cadence = (managed or {}).get("routineCadenceLaps")
    base = [row["raceType"] == "oval", row["underCaution"], now, distance,
            progress["cautionLaps"], evidence["watchedFromGrid"], evidence["continuousProgress"], matched, capacity,
            factor(managed, "expectedLaps"), factor(managed, "lowerLaps"), factor(managed, "upperLaps"),
            cadence if cadence is not None else missing]
    features = [latest_seconds, latest_laps, service_seconds, service_laps, observed_pace, live_stint_pace,
                latest["stallSeconds"] / history_median("serviceSeconds") if latest else missing,
                visits[-1]["stallSeconds"] if visits else missing, len(stationary),
                median(stint_distances) if stint_distances else missing,
                stint_distances[-1] if stint_distances else missing,
                history_median("gridFuelLiters") / capacity, history_median("routineExitFuelLiters") / capacity,
                burn, history_median("cautionBurnLitersPerLap"), reserve]
    if fuel:
        features += [fuel.low / capacity, fuel.center / capacity, fuel.high / capacity,
                     (fuel.center - reserve) / burn]
    else:
        features += [missing] * 4
    return base, features


def factor(value, key):
    return value[key] if value and value.get(key) is not None else float("nan")
