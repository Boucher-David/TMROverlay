"""Hold out different burn regimes, partial observations, and whole caution fields."""

import random
from dataclasses import replace

from tools.analysis.competitor_scenario_cases import ContextUpdate, FeedGap, World, pit
from tools.analysis.competitor_scenario_observations import history_rows, scenario_rows, world_rows
from tools.analysis.competitor_scenario_trace import START, Phase, Trace


def history_drift(track, rng):
    pace = track.phases[0].seconds_per_lap
    solo_burn = rng.uniform(2.95, 3.15)
    draft_burn = solo_burn - rng.uniform(.45, .65)
    draft_start = START + pace
    release = draft_start + 17 * pace
    laps = (0, 5, 10, 17, 18, 20)
    track = replace(track, start_fuel=69, phases=(Phase(START, pace, solo_burn), Phase(draft_start, pace, solo_burn),
                                                 Phase(release, pace, solo_burn)), terminal=release + 4 * pace)
    checkpoints = tuple(draft_start + lap * pace for lap in laps)
    return [World("solo", track, checkpoints=checkpoints),
            World("draft-to-solo", replace(track, phases=(track.phases[0], replace(track.phases[1], liters_per_lap=draft_burn),
                                                          track.phases[2])), checkpoints=checkpoints)]


def interrupted_stop(track, rng):
    dwell = rng.uniform(24, 29)
    tire_only = pit(-90, added=0, stall=dwell, kind="tires", transfer_limit=0)
    refuel = replace(tire_only, fuel_added=34, kind="routine", observed_transfer_limit=None)
    pass_through = pit(28, added=0, stall=0, kind="drive")
    complete = pit(95, added=26)
    gap = FeedGap(tire_only.stall_start + 4, tire_only.exit)
    checkpoints = (gap.start, gap.start + 1, gap.end, pass_through.exit + 1, complete.exit - 1, complete.exit, 200)
    return [World(visit.kind, replace(track, visits=(visit, pass_through, complete)), checkpoints=checkpoints, gap=gap)
            for visit in (tire_only, refuel)]


def caution_field(seed):
    """Allocate pit-lane approach slots across cars racing on one caution clock."""
    rng = random.Random(f"competitor-caution-field/{seed}")
    pace = rng.uniform(47, 52)
    yellow_pace = rng.uniform(73, 83)
    lead_open = rng.uniform(32, 55)
    lapped_open = lead_open + yellow_pace
    restart = lapped_open + 1.3 * yellow_pace
    phases = (Phase(START, pace, 2.65), Phase(0, yellow_pace, 1.35, caution=True), Phase(restart, pace, 2.65))
    capacity = rng.uniform(74, 96)
    # Some fields favor new tires. In others, track position is worth keeping.
    # An individual car's fuel and decision still vary within each field.
    uptake = rng.uniform(.12, .85)
    slots = []
    arrivals = []
    for index in range(12):
        opening = lead_open if index < 7 else lapped_open
        rank = index if index < 7 else index - 7
        fuel = rng.uniform(39, 53)
        wants_stop = rng.random() < uptake + .22 * (fuel < 44)
        arrival = opening + 1.65 * rank + rng.uniform(.05, .55)
        # Some drivers who stay out under yellow still need a later green stop.
        late_stop = not wants_stop and rng.random() < .28
        if wants_stop or late_stop:
            arrival = restart + rng.uniform(22, 150) if late_stop else arrival
            if Trace(capacity, fuel, phases, terminal=arrival).at(arrival).seconds == arrival:
                arrivals.append((arrival, index, late_stop))
        slots.append((opening, rank, fuel))

    visits = {}
    next_lane_slot = 0.0
    for arrival, index, late_stop in sorted(arrivals):
        lane_slot = max(arrival, next_lane_slot)
        next_lane_slot = lane_slot + 2.8
        # The actual entry time is retained even while cars queue before service.
        visits[index] = pit(arrival, added=rng.uniform(18, 34), stall=rng.uniform(17, 26),
                            kind="routine" if late_stop else "caution", queue=lane_slot - arrival)

    worlds = []
    for index, (opening, rank, fuel) in enumerate(slots):
        peers = range(7) if index < 7 else range(7, 12)
        observed_entries = sorted(visits[peer].entry for peer in peers if peer != index and peer in visits)
        updates = tuple(ContextUpdate(time, values={"eligiblePeerEntries": count})
                        for count, time in enumerate(observed_entries, start=1))
        trace = Trace(capacity, fuel, phases, visits=(visits[index],) if index in visits else (), terminal=restart + 320)
        checkpoints = tuple(opening + offset for offset in (-8, 2, 5, 8, 12, 28))
        worlds.append(World(f"car-{index}", trace, dict(groupRank=rank, eligiblePeers=len(peers) - 1, eligiblePeerEntries=0),
                            checkpoints, countdowns={"eligibleAfterSeconds": opening, "restartAfterSeconds": restart},
                            context_updates=updates))
    return worlds


def field_rows(seeds, seed_offset, service_evidence=False):
    for seed in range(seed_offset, seed_offset + seeds):
        worlds = caution_field(seed)
        race = f"preflight-caution-field-{seed}"
        rng = random.Random(f"competitor-caution-history/{seed}")
        clock = rng.uniform(3500, 4300)
        history = history_rows(worlds[0].trace.capacity, True, rng)
        for world in worlds:
            trace = world.trace.with_earlier_service(clock, world.trace.capacity * rng.uniform(.82, .94))
            yield from world_rows(replace(world, trace=trace), race, "caution-field", clock, history, service_evidence,
                                  entry=world.name)


def preflight_rows(seeds, seed_offset, service_evidence=False):
    factories = {"matched-history-drift": history_drift, "interrupted-pit-service": interrupted_stop}
    yield from scenario_rows(seeds, seed_offset, service_evidence, factories=factories)
    yield from field_rows(seeds, seed_offset, service_evidence)
