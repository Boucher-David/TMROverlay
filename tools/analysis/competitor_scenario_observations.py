"""Project simulated race events into separate observer and outcome records."""

import random
from dataclasses import replace

from tools.analysis.competitor_scenario_cases import SCENARIOS
from tools.analysis.competitor_scenario_trace import START, Phase, Trace


def history_rows(capacity, oval, rng):
    burn = 2.65 if oval else 3.1
    return [dict(greenBurnLitersPerLap=burn * rng.uniform(.93, 1.07), cautionBurnLitersPerLap=1.35 * rng.uniform(.86, 1.14),
                 gridFuelLiters=capacity * rng.uniform(.84, .99), routineExitFuelLiters=capacity * rng.uniform(.78, .96),
                 routineStopReserveLiters=rng.uniform(3, 5), laneTransitSeconds=rng.uniform(21, 27),
                 serviceSeconds=rng.uniform(20, 28)) for _ in range(8)]


def observed_visit(trace, visit, clock, race, service_evidence):
    result = dict(raceId=race, entryId="focus", exitSeconds=clock + visit.exit,
                  progressAtExit=trace.at(visit.exit).progress(), pitRoadSeconds=visit.exit - visit.entry,
                  stallSeconds=visit.stall)
    if service_evidence and visit.observed_transfer_limit is not None:
        result["fuelTransferLimitLiters"] = visit.observed_transfer_limit
    return result


def started_gap(world, seconds):
    return world.gap if world.gap and world.gap.start < seconds else None


def public_checkpoint(world, seconds, race, clock, history, service_evidence=False):
    trace = world.trace
    gap = started_gap(world, seconds)
    as_of = gap.start if gap and seconds <= gap.end else seconds
    visits = [observed_visit(trace, visit, clock, race, service_evidence) for visit in trace.visits if visit.exit <= as_of
              and (not gap or not gap.start < visit.entry < gap.end)]
    origin = dict(raceId=race, entryId="focus", exitSeconds=clock + trace.anchor,
                  progressAtExit=trace.at(trace.anchor).progress(), pitRoadSeconds=47, stallSeconds=24)
    oval = trace.phase_at(START).seconds_per_lap < 60
    snapshot = trace.at(as_of)
    return dict(sessionSeconds=clock + seconds, raceType="oval" if oval else "road",
                underCaution=trace.phase_at(as_of).caution,
                input=dict(raceId=race, entryId="focus", progress=snapshot.progress(),
                           effectiveCapacityLiters=trace.capacity, continuousProgress=gap is None,
                           watchedFromGrid=True, historyMatchesCarLayoutBuildAndRules=True,
                           history=history, pitVisits=[origin, *visits], localCheckpoint=None))


def visible_context(world, seconds):
    if started_gap(world, seconds):
        return {"interruptedCoverage": True}
    context = world.context | {key: max(0, duration - seconds) for key, duration in world.countdowns.items()}
    for update in sorted(world.context_updates, key=lambda item: item.seconds):
        if update.seconds > seconds:
            break
        context.update(update.values)
        context.update({key: max(0, duration - (seconds - update.seconds)) for key, duration in update.countdowns.items()})
    context["onPitRoad"] = world.trace.pit_at(seconds) is not None
    return context


def scenario_rows(seeds, seed_offset=0, service_evidence=False):
    for scenario, factory in SCENARIOS.items():
        for seed in range(seed_offset, seed_offset + seeds):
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
                    observation = public_checkpoint(world, seconds, race, clock, histories[oval], service_evidence)
                    row_id = f"{race}/{world.name}/{seconds}"
                    truth = dict(id=row_id, raceId=race, scenario=scenario, variant=world.name, fuelLiters=state.fuel,
                                 terminalSeconds=clock + end, terminal=terminal_kind, lapsUntilRoutineStop=None,
                                 nextPitEntrySeconds=clock + next_pit.entry if next_pit else None,
                                 nextPitKind=next_pit.kind if next_pit else None,
                                 recordingEndSeconds=clock + world.recording_end if world.recording_end is not None else None)
                    yield observation | {"id": row_id, "raceContext": visible_context(world, seconds)}, truth
