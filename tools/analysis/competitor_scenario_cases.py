"""Controlled spectator counterfactuals for seven race situations."""

import random
from dataclasses import dataclass, replace

from tools.analysis.competitor_scenario_trace import START, Phase, PitVisit, Trace, scoring_crossing_at_or_after


@dataclass(frozen=True)
class World:
    name: str
    trace: Trace
    context: dict
    checkpoints: tuple[float, ...] = (0, 55)
    gap: bool = False
    recording_end: float | None = None


def pit(at, added=24, stall=22, kind="routine", queue=0):
    return PitVisit(at, 11 + queue, stall, 12, added, kind)


def caution_access(track, rng):
    green = track.phases[0]
    track = replace(track, phases=(replace(green, seconds_per_lap=49, liters_per_lap=2.65),
                                   Phase(-42, 79, 1.35, caution=True), Phase(230, 49, 2.65)), start_fuel=34)
    pit_opportunity = rng.uniform(66, 93)
    leaders_open = rng.uniform(124, 140)
    lapped_open = leaders_open + 79
    emergency = rng.uniform(59, 90)
    return [
        World("eligible-now", replace(track, visits=(pit(pit_opportunity),)), {"pitAccess": "open"}),
        World("leaders-then-lapped", replace(track, visits=(pit(lapped_open + 8, queue=8),)),
              {"pitAccess": "closed", "eligibleAfterSeconds": lapped_open, "lapGroup": "lapped"}),
        World("closed-through-finish", replace(track, terminal=194),
              {"pitAccess": "closed", "eligibleAfterSeconds": lapped_open}),
        World("emergency-crossing", replace(track, visits=(pit(emergency, 7, 10, "emergency"),)),
              {"pitAccess": "closed", "eligibleAfterSeconds": lapped_open}),
        World("lead-lap-wave", replace(track, visits=(pit(leaders_open + 6, queue=8),)),
              {"pitAccess": "closed", "eligibleAfterSeconds": leaders_open, "lapGroup": "lead"}),
    ]


def finish_and_overtime(track, rng):
    clock_expires = 31
    leader_flag = scoring_crossing_at_or_after(clock_expires, rng.uniform(-20, -9), rng.uniform(78, 85))
    focus_pace = track.phases[0].seconds_per_lap
    local_finish = scoring_crossing_at_or_after(leader_flag, leader_flag + 6, focus_pace)
    extra_finish = scoring_crossing_at_or_after(leader_flag, leader_flag - 6, focus_pace)
    splash = pit(extra_finish - 26, 9, 10, "splash")
    track = replace(track, start_fuel=23)
    oval = replace(track, start_fuel=29,
                   phases=(Phase(START, 53, 2.6), Phase(-110, 84, 1.2, caution=True), Phase(135, 53, 2.6)))
    return [
        World("take-flag", replace(track, terminal=local_finish), {"remainingClockSeconds": clock_expires, "extraLap": False}),
        World("class-extra-lap", replace(track, terminal=extra_finish + splash.exit - splash.entry, visits=(splash,)),
              {"remainingClockSeconds": clock_expires, "extraLap": True}),
        World("finish-under-yellow", replace(oval, terminal=112), {"overtimeDeclared": False}, (0, 60)),
        World("overtime-restart", replace(oval, terminal=305, visits=(pit(181, 12, 12, "splash"),)),
              {"overtimeDeclared": True}, (0, 60)),
    ]


def equal_service(track, rng):
    dwell = rng.uniform(20, 28)
    entry = -dwell - 38
    track = replace(track, start_fuel=22)
    service = (
        ("tires-only", 0, "tires", {"fuelAllowed": False}),
        ("repair", 0, "repair", {"fuelAllowed": True}),
        ("short-fill", rng.uniform(6, 11), "splash", {"fuelAllowed": True, "transferLimitLiters": 12}),
        ("routine-fill", rng.uniform(37, 50), "routine", {"fuelAllowed": True}),
    )
    result = []
    for name, amount, kind, context in service:
        stops = (pit(entry, amount, dwell, kind),)
        if amount < 2:
            stops += (pit(rng.uniform(122, 160)),)
        result.append(World(name, replace(track, visits=stops), context, (0, 80)))
    return result


def active_and_repeat(track, rng):
    first = pit(-12, 20, rng.uniform(19, 25), queue=8)
    return [World(name, replace(track, visits=(first,) + (() if second is None else (pit(second, 0, 5, "penalty"),))),
                  {}, (-13, 0, 1, 67))
            for name, second in (("one-entry", None), ("repeat-120", 120), ("repeat-after-120", 120.1),
                                 ("repeat-300", 300), ("repeat-after-300", 300.1))]


def gap_and_hidden_stop(track, rng):
    hidden_entry = rng.uniform(-110, -94)
    return [
        World("hidden-routine-fill", replace(track, visits=(pit(hidden_entry, 34),)), {}, (0, 106), gap=True),
        World("stay-out", replace(track, visits=(pit(154, 24),)), {}, (0, 106), gap=True),
        World("unresolved-recording", replace(track, visits=(pit(154, 24),)), {}, (0,), gap=True, recording_end=66),
        World("known-retirement", replace(track, terminal=55, terminal_kind="retirement"),
              {}, (0,), gap=True, recording_end=66),
    ]


def traffic_and_saving(track, rng):
    slow_pace = rng.uniform(98, 111)
    traffic_clear = -215 + 3.25 * slow_pace
    track = replace(track, start_fuel=23)
    phase = track.phases[0]
    traffic = replace(track, phases=(phase, Phase(-215, slow_pace, 3.4), replace(phase, start=traffic_clear)),
                      visits=(pit(139, 12, 10, "splash"),))
    saving = replace(track, phases=(phase, Phase(-215, slow_pace, 2.05)), terminal=302)
    return [
        World("traffic-delay", traffic, {"traffic": "behind-lapped-car"}, (0, 70, 192)),
        World("lift-and-coast", saving, {"traffic": "clear"}, (0, 70, 192)),
    ]


def weather_and_driver(track, rng):
    rain = replace(track, phases=(track.phases[0], Phase(47, 119, 2.55)),
                   visits=(pit(rng.uniform(77, 109), 0, 28, "tires"),))
    drying = replace(track, phases=(Phase(START, 108, 2.5), Phase(48, 93, 3.2)),
                     visits=(pit(rng.uniform(85, 115), 0, 28, "tires"),))
    driver_stop = rng.uniform(95, 119)
    return [
        World("wet-crossover", rain, {"rainTrend": "building"}, (0, 65, 185)),
        World("dry-crossover", drying, {"rainTrend": "clearing"}, (0, 65, 185)),
        World("stable-conditions", track, {"rainTrend": "stable"}, (0, 65, 185)),
        World("swap-no-refuel", replace(track, visits=(pit(driver_stop, 0, 32, "driver-change"),)),
              {"driverStintSecondsRemaining": 135}, (0, 65, 185)),
        World("swap-and-refuel", replace(track, visits=(pit(driver_stop, 36, 32, "driver-change"),)),
              {"driverStintSecondsRemaining": 135}, (0, 65, 185)),
        World("no-imminent-swap", track, {"driverStintSecondsRemaining": 420}, (0, 65, 185)),
    ]


SCENARIOS = {
    "caution-pit-access": caution_access,
    "finish-and-overtime": finish_and_overtime,
    "equal-stall-different-service": equal_service,
    "active-and-repeat-entries": active_and_repeat,
    "gap-and-hidden-stop": gap_and_hidden_stop,
    "traffic-and-fuel-saving": traffic_and_saving,
    "weather-and-driver-changes": weather_and_driver,
}


def history_rows(capacity, oval, rng):
    burn = 2.65 if oval else 3.1
    return [dict(greenBurnLitersPerLap=burn * rng.uniform(.93, 1.07), cautionBurnLitersPerLap=1.35 * rng.uniform(.86, 1.14),
                 gridFuelLiters=capacity * rng.uniform(.84, .99), routineExitFuelLiters=capacity * rng.uniform(.78, .96),
                 routineStopReserveLiters=rng.uniform(3, 5), laneTransitSeconds=rng.uniform(21, 27),
                 serviceSeconds=rng.uniform(20, 28)) for _ in range(8)]


def observed_visit(trace, visit, clock, race):
    return dict(raceId=race, entryId="focus", exitSeconds=clock + visit.exit,
                progressAtExit=trace.at(visit.exit).progress(), pitRoadSeconds=visit.exit - visit.entry,
                stallSeconds=visit.stall)


def public_checkpoint(world, seconds, race, clock, history):
    trace = world.trace
    as_of = -145 if world.gap and seconds <= 0 else seconds
    visits = [observed_visit(trace, visit, clock, race) for visit in trace.visits if visit.exit <= as_of
              and (not world.gap or not -145 < visit.entry < 0)]
    origin = dict(raceId=race, entryId="focus", exitSeconds=clock + trace.anchor,
                  progressAtExit=trace.at(trace.anchor).progress(), pitRoadSeconds=47, stallSeconds=24)
    oval = trace.phase_at(START).seconds_per_lap < 60
    snapshot = trace.at(as_of)
    return dict(sessionSeconds=clock + seconds, raceType="oval" if oval else "road",
                underCaution=trace.phase_at(as_of).caution,
                input=dict(raceId=race, entryId="focus", progress=snapshot.progress(),
                           effectiveCapacityLiters=trace.capacity, continuousProgress=not world.gap,
                           watchedFromGrid=True, historyMatchesCarLayoutBuildAndRules=True,
                           history=history, pitVisits=[origin, *visits], localCheckpoint=None))


def visible_context(world, seconds):
    if world.gap:
        return {"interruptedCoverage": True}
    context = world.context | {"onPitRoad": world.trace.pit_at(seconds) is not None}
    for key in ("remainingClockSeconds", "eligibleAfterSeconds", "driverStintSecondsRemaining"):
        if key in context:
            context[key] = max(0, context[key] - seconds)
    if context.get("traffic") == "behind-lapped-car" and seconds >= world.trace.phases[-1].start:
        context["traffic"] = "clear"
    if "driverStintSecondsRemaining" in context:
        completed_swap = next((visit for visit in world.trace.visits
                               if visit.kind == "driver-change" and visit.exit <= seconds), None)
        if completed_swap:
            context["driverStintSecondsRemaining"] = 3600 - (seconds - completed_swap.exit)
    return context


def scenario_rows(seeds):
    for scenario, factory in SCENARIOS.items():
        for seed in range(seeds):
            rng = random.Random(f"competitor-stress-v1/{scenario}/{seed}")
            race = f"stress-{scenario}-{seed}"
            clock = rng.uniform(3500, 4300)
            track = Trace(rng.uniform(72, 96), rng.uniform(37, 45), (Phase(START, rng.uniform(89, 101), 3.1),))
            worlds = factory(track, rng)
            histories = {oval: history_rows(track.capacity, oval, rng) for oval in (False, True)}
            refueled = track.capacity * rng.uniform(.83, .94)
            for world in worlds:
                world = replace(world, trace=world.trace.with_earlier_service(clock, refueled))
                end, terminal_kind = world.trace.terminal_outcome()
                oval = world.trace.phase_at(START).seconds_per_lap < 60
                for seconds in world.checkpoints:
                    if seconds >= end or (world.recording_end is not None and seconds > world.recording_end):
                        continue
                    state = world.trace.at(seconds)
                    next_pit = next((visit for visit in world.trace.visits if seconds < visit.entry <= end), None)
                    observation = public_checkpoint(world, seconds, race, clock, histories[oval])
                    row_id = f"{race}/{world.name}/{seconds}"
                    truth = dict(id=row_id, raceId=race, scenario=scenario, variant=world.name, fuelLiters=state.fuel,
                                 terminalSeconds=clock + end, terminal=terminal_kind, lapsUntilRoutineStop=None,
                                 nextPitEntrySeconds=clock + next_pit.entry if next_pit else None,
                                 nextPitKind=next_pit.kind if next_pit else None,
                                 recordingEndSeconds=clock + world.recording_end if world.recording_end is not None else None)
                    yield observation | {"id": row_id, "raceContext": visible_context(world, seconds)}, truth
