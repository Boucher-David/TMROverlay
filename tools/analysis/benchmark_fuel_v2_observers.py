"""Generate or score Fuel V2 spotter, split-spotter, and short-fill replays.

Prediction and outcome files are separate. The benchmark replays synthetic
prior history, visible track progress, and local measurements where available.
"""
import argparse
import json
import math
import random
from bisect import bisect_right
from collections import defaultdict
from pathlib import Path
from statistics import mean, median


def paired_rows(directory, suite):
    with (directory / f"{suite}-observations.jsonl").open() as observations, (
        directory / f"{suite}-truth.jsonl"
    ).open() as truth, (directory / f"{suite}-v2.jsonl").open() as forecasts:
        for row, outcome, estimate in zip(observations, truth, forecasts, strict=True):
            o, t, f = map(json.loads, (row, outcome, estimate))
            assert o["id"] == t["id"] == f["id"]
            yield o, t, f["forecast"]


def progress(lap, caution_laps):
    return dict(greenLaps=lap - caution_laps, cautionLaps=caution_laps)


def yellow_laps(rng, distance, oval):
    yellows = set()
    for _ in range(round(distance / (10 if oval else 55))):
        start = rng.randrange(distance)
        yellows.update(range(start, min(distance, start + rng.randint(2, 4))))
    return yellows


def spotter_rows(*, opponents=False, seed_offset=0):
    batch = f"{seed_offset}-" if seed_offset else ""
    for index in range(1024):
        rng = random.Random(733002 + index + seed_offset)
        group = ("road", "oval", "endurance-short-fill", "grip-shift")[index % 4]
        distance = (48, 96, 180, 360, 540, 900)[index // 4 % 6]
        oval = group == "oval"
        race = f"race-{batch}{index // 2:04}"
        entry = f"car-{index % 2}"
        capacity = rng.uniform(60, 105)
        base = rng.uniform(2.6, 3.8)
        caution = base * rng.uniform(.35, .55)
        grid = rng.uniform(.54, .87) if group == "endurance-short-fill" else rng.uniform(.88, 1)
        typical_exit = rng.uniform(.60, .88) if group == "endurance-short-fill" else rng.uniform(.86, .99)
        lane = rng.uniform(15, 32)
        service = rng.uniform(16, 38)
        reserve = rng.uniform(2.0, 4.5)
        history = [dict(
            greenBurnLitersPerLap=base * rng.uniform(.91, 1.12),
            cautionBurnLitersPerLap=caution * rng.uniform(.83, 1.18),
            gridFuelLiters=capacity * min(1, grid * rng.uniform(.91, 1.08)),
            routineExitFuelLiters=capacity * min(1, typical_exit * rng.uniform(.90, 1.10)),
            routineStopReserveLiters=reserve * rng.uniform(.72, 1.32),
            laneTransitSeconds=lane * rng.uniform(.94, 1.06), serviceSeconds=service * rng.uniform(.76, 1.25),
        ) for _ in range(8)]
        yellow = yellow_laps(rng, distance, oval)
        extra = {rng.randrange(2, distance - 1): rng.choice(("drive", "tire", "repair", "splash"))
                 for _ in range(max(1, distance // 38))}
        visits, routine = [], []
        fuel = min(capacity, capacity * grid * rng.uniform(.92, 1.08))
        current_burn = base * rng.uniform(.94, 1.07)
        caution_count = 0
        checkpoint = None
        local_burn = []
        timeline = []
        clock_rng = random.Random(853499 + index + seed_offset)
        terminal_lap = distance // 2 + 1 if opponents and index % 31 == 0 else distance
        cut_lap = min(terminal_lap - 1, distance * 3 // 4) if opponents and index % 23 == 0 else None
        lap_seconds = clock_rng.uniform(37, 53) if oval else clock_rng.uniform(70, 115)
        clock = 0.0
        observed_until = None
        entries = []
        for lap in range(1, terminal_lap):
            if opponents:
                clock += lap_seconds * clock_rng.uniform(.95, 1.08) * (1.65 if lap - 1 in yellow else 1)
            caution_count += lap - 1 in yellow
            shifted = 1.09 if group == "grip-shift" and lap > distance // 2 else 1
            burned = (caution if lap - 1 in yellow else current_burn * shifted) * rng.uniform(.95, 1.05)
            fuel -= burned
            lap_progress = progress(lap, caution_count)
            really_needs_fuel = fuel < reserve * rng.uniform(.92, 1.15) + current_burn * shifted
            need = really_needs_fuel and (distance - lap) * current_burn * shifted > fuel
            other = extra.get(lap)
            visited = need or other
            if visited:
                observed_duration = lane * rng.uniform(.95, 1.05)
                transit = observed_duration
                if need:
                    routine.append(lap)
                    last_fill = min(1, typical_exit * rng.uniform(.89, 1.12)) * capacity
                    fuel = max(fuel, min(last_fill, (distance - lap) * current_burn * shifted * 1.10 + reserve))
                    observed_duration += service * rng.uniform(.72, 1.28)
                elif other == "tire":
                    observed_duration += service * rng.uniform(.45, 1.04)
                elif other == "repair":
                    observed_duration += service * rng.uniform(1.2, 3.6)
                elif other == "splash":
                    fuel = min(capacity, fuel + rng.uniform(3, 14))
                    observed_duration += service * rng.uniform(.42, .83)
                visit = dict(raceId=race, entryId=entry, progressAtExit=lap_progress,
                             pitRoadSeconds=observed_duration)
                if opponents:
                    entries.append((lap, clock, "routine" if need else other))
                    clock += observed_duration
                    visit.update(exitSeconds=clock, stallSeconds=observed_duration - transit)
                visits.append(visit)
                local_burn = []
            # Alternate local and spotter windows, independent of fuel/stop outcomes.
            # Offset the boundary so both mid-stint exits and returns are exercised.
            local = (lap + index % 11) % 30 < 13
            if local and lap - 1 not in yellow and not visited:
                local_burn = (local_burn + [burned])[-5:]
            if local:
                checkpoint = dict(raceId=race, entryId=entry, progress=lap_progress,
                                  fuelLiters=max(0, fuel), recentGreenBurnSamples=local_burn[:])
            elif (lap + index % 11) % 30 == 13:
                local_burn = []
            # The checkpoint never uses a later sample. Visits are copied before
            # appending later service, including tire-only and drive-through stops.
            if lap % 5 == index % 5:
                timeline.append((lap, lap_progress, visits[-8:], checkpoint, local, clock, max(0, fuel)))
            if lap == cut_lap:
                observed_until = clock
        terminal_time = clock + lap_seconds
        history_matches = index % 19 != 0
        late_join = index % 17 == 0
        entry_laps = [lap for lap, _, _ in entries]
        for lap, observable, visible_stops, known, local, session_seconds, remaining in timeline:
            if late_join and lap <= distance // 3:
                continue
            if late_join:
                visible_stops = [v for v in visible_stops
                                 if sum(v["progressAtExit"].values()) > distance // 3]
            next_idx = bisect_right(routine, lap)
            next_stop = routine[next_idx] - lap if next_idx < len(routine) else None
            if opponents:
                if observed_until is not None and session_seconds >= observed_until:
                    continue
                next_entry = bisect_right(entry_laps, lap)
                following = entries[next_entry] if next_entry < len(entries) else None
                row_id = f"{batch}{index:04}-{lap:04}-opponent"
                evidence = dict(raceId=race, entryId=entry, progress=observable, effectiveCapacityLiters=capacity,
                                continuousProgress=(lap + index) % 39 != 0, watchedFromGrid=not late_join,
                                historyMatchesCarLayoutBuildAndRules=history_matches, history=history if history_matches else [],
                                pitVisits=visible_stops, localCheckpoint=None)
                yield dict(id=row_id, input=evidence, sessionSeconds=session_seconds, raceType="oval" if oval else "road",
                           underCaution=lap - 1 in yellow), dict(
                    id=row_id, raceId=race, fuelLiters=remaining, lapsUntilRoutineStop=next_stop,
                    nextPitEntrySeconds=following[1] if following else None, nextPitKind=following[2] if following else None,
                    terminalSeconds=terminal_time, terminal="finish" if terminal_lap == distance else "retirement",
                    recordingEndSeconds=observed_until)
                continue
            for mode, anchor in (("spotter", None), ("split", known if not local else None)):
                if mode == "split" and local:
                    continue
                if mode == "split" and index % 29 == 0 and anchor is not None:
                    anchor = anchor | {"entryId": "different-entry"}
                row_id = f"{batch}{index:04}-{lap:04}-{mode}"
                evidence = dict(raceId=race, entryId=entry, progress=observable, effectiveCapacityLiters=capacity,
                                continuousProgress=(lap + index) % 39 != 0, watchedFromGrid=not late_join,
                                historyMatchesCarLayoutBuildAndRules=history_matches, history=history if history_matches else [],
                                pitVisits=visible_stops, localCheckpoint=anchor)
                yield dict(id=row_id, input=evidence), dict(id=row_id, mode=mode, family=group, lapsUntilStop=next_stop,
                    race=index, paired=not local and known is not None and index % 29 != 0)


def fill_rows():
    for scenario in range(1536):
        rng = random.Random(918510 + scenario)
        family = ("fixed", "timed-extra", "cautions", "mixed-service", "changing-grip", "limited-cap")[scenario % 6]
        capacity = rng.uniform(50, 100) * (0.83 if family == "limited-cap" else 1)
        baseline = rng.uniform(2.5, 3.6)
        reserve = rng.uniform(1.5, 3)
        legs = (2, 4, 8, 12)[scenario // 6 % 4]
        for leg in range(legs):
            nominal = rng.randint(4, max(5, int((capacity - reserve) / baseline * .94)))
            maximum = nominal + int(family == "timed-extra" and rng.random() < .7)
            bound = baseline * (1.075 if family == "changing-grip" else 1.04)
            upper_loss = 1.35 if leg and family == "mixed-service" else 0
            observed_arrival = 0 if not leg else rng.uniform(0.8, min(capacity * .44, 27))
            known = scenario % 27 != 0 or leg % 4 != 0
            actual_distance = nominal + int(family == "timed-extra" and maximum > nominal and rng.random() < .48)
            burn = sum(baseline * rng.uniform(.965, 1.045) for _ in range(actual_distance))
            if family == "changing-grip":
                burn *= rng.uniform(1.015, 1.075)
            if family == "cautions":
                burn *= rng.uniform(.58, 1)
            actual_loss = rng.uniform(.2, 1.4) if upper_loss else 0
            row_id = f"{scenario:04}-{leg:02}"
            yield dict(id=row_id, pointBurn=baseline, pointDistance=nominal,
                       input=dict(arrivalFuelLiters=observed_arrival, effectiveCapacityLiters=capacity,
                maximumDistanceLaps=maximum, upperBurnLitersPerLap=bound, reserveLiters=reserve,
                maximumUnderdeliveryLiters=upper_loss, horizonQualified=known)), dict(
                id=row_id, family=family, phase="grid" if leg == 0 else "stop", burn=burn, deliveryLoss=actual_loss)


def make_inputs(directory):
    for suite, generate in (("spotter", spotter_rows), ("fill", fill_rows)):
        with (directory / f"{suite}-observations.jsonl").open("w") as observations, (
            directory / f"{suite}-truth.jsonl"
        ).open("w") as outcomes:
            for observation, truth in generate():
                observations.write(json.dumps(observation, allow_nan=False) + "\n")
                outcomes.write(json.dumps(truth, allow_nan=False) + "\n")


def independent_spotter(o, use_tank):
    """Point baselines based on prior median stint length or a median fuel budget."""
    history = o["history"]
    if not o["historyMatchesCarLayoutBuildAndRules"] or not history or not o["continuousProgress"]:
        return None
    midpoint = lambda name: median(row[name] for row in history)
    checkpoint = o["localCheckpoint"]
    if checkpoint and (checkpoint["raceId"], checkpoint["entryId"]) != (o["raceId"], o["entryId"]):
        checkpoint = None
    age = lambda position: sum(o["progress"].values()) - sum(position.values())
    service = next((row for row in reversed(o["pitVisits"]) if row["pitRoadSeconds"]
                    >= midpoint("laneTransitSeconds") + 4), None)
    if not o["watchedFromGrid"] and not service and not checkpoint:
        return None
    base_burn = midpoint("greenBurnLitersPerLap")
    if checkpoint and (not service or age(checkpoint["progress"]) <= age(service["progressAtExit"])):
        origin = checkpoint["progress"]
        initial = checkpoint["fuelLiters"]
    elif service:
        origin = service["progressAtExit"]
        initial = o["effectiveCapacityLiters"] if use_tank else midpoint("routineExitFuelLiters")
    else:
        origin = progress(0, 0)
        initial = o["effectiveCapacityLiters"] if use_tank else midpoint("gridFuelLiters")
    if use_tank:
        elapsed = (o["progress"]["greenLaps"] - origin["greenLaps"]
                   + (o["progress"]["cautionLaps"] - origin["cautionLaps"])
                   * midpoint("cautionBurnLitersPerLap") / base_burn)
    else:
        elapsed = age(origin)
    expected = max(0, (initial - midpoint("routineStopReserveLiters")) / base_burn - elapsed)
    return dict(expectedLaps=expected, lowerLaps=max(0, expected - 2), upperLaps=expected + 2,
                signal=2 if expected <= 2 else 1)


def evaluate_spotter(items):
    answered = [(truth, forecasts) for truth, forecasts in items if forecasts is not None]
    comparable = [(truth["lapsUntilStop"], f) for truth, f in answered if truth["lapsUntilStop"] is not None]
    errors = sorted(abs(actual - row["expectedLaps"]) for actual, row in comparable)
    windows = [(truth, f) for truth, f in answered if f["signal"] == 2]
    correct = sum(truth["lapsUntilStop"] in (1, 2) for truth, _ in windows)
    early = sum(truth["lapsUntilStop"] in (1, 2) for truth, _ in items)
    return dict(checkpoints=len(items), races=len({t["race"] for t, _ in items}), estimates=len(answered),
                scoredForecasts=len(comparable), maeLaps=mean(errors) if errors else None,
                p95Laps=errors[math.ceil(0.95 * len(errors)) - 1] if errors else None,
                covered=sum(f["lowerLaps"] <= n <= f["upperLaps"] for n, f in comparable),
                meanBandLaps=mean(f["upperLaps"] - f["lowerLaps"] for _, f in comparable) if errors else None,
                windowCalls=len(windows), correctWindows=correct, actualWindows=early)


def evaluate_fill(items):
    rows = []
    for o, truth, request in items:
        if request is None:
            continue
        room = o["effectiveCapacityLiters"] - o["arrivalFuelLiters"]
        received = max(0, min(room, request) - truth["deliveryLoss"])
        fuel_remaining = o["arrivalFuelLiters"] + received - truth["burn"]
        rows.append((room - request, fuel_remaining, o["reserveLiters"]))
    return dict(decisions=len(items), quoted=len(rows), shortFilled=sum(saved > 1e-6 for saved, _, _ in rows),
                savedLiters=sum(saved for saved, _, _ in rows), ranDry=sum(fuel < 0 for _, fuel, _ in rows),
                missedReserve=sum(fuel + 1e-6 < reserve for _, fuel, reserve in rows))


def score_output(directory):
    spotter, fill = defaultdict(lambda: defaultdict(list)), defaultdict(lambda: defaultdict(list))
    for suite, groups in (("spotter", spotter), ("fill", fill)):
        for row, t, f in paired_rows(directory, suite):
            o = row["input"]
            if suite == "spotter":
                methods = {"V2": f, "Median stint": independent_spotter(o, False),
                           "Median burn/full tank": independent_spotter(o, True)}
                scopes = [t["mode"], f'{t["mode"]}/{t["family"]}']
                if t["paired"]:
                    scopes.append(t["mode"] + "/paired")
                for scope in scopes:
                    for name, prediction in methods.items():
                        groups[scope][name].append((t, prediction))
            else:
                room = o["effectiveCapacityLiters"] - o["arrivalFuelLiters"]
                point = max(0, min(room, row["pointBurn"] * row["pointDistance"] + o["reserveLiters"] - o["arrivalFuelLiters"]))
                methods = {"V2": f["requestedAddLiters"] if f else None,
                           "Always fill": room, "Point fill": point}
                for scope in ("all", t["phase"], t["family"]):
                    for name, prediction in methods.items():
                        groups[scope][name].append((o, t, prediction))
    result = {"spotter": {scope: {name: evaluate_spotter(rows) for name, rows in methods.items()}
                         for scope, methods in spotter.items()},
              "fill": {scope: {name: evaluate_fill(rows) for name, rows in methods.items()}
                       for scope, methods in fill.items()}}
    (directory / "observer-results.json").write_text(json.dumps(result, indent=2) + "\n")
    for suite, scopes in result.items():
        print(suite)
        for scope in (("spotter", "split") if suite == "spotter" else ("grid", "stop")):
            print(scope, scopes[scope])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("generate", "score"))
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    args.directory.mkdir(parents=True, exist_ok=True)
    (make_inputs if args.action == "generate" else score_output)(args.directory)
