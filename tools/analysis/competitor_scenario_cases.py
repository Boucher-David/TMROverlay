"""Controlled spectator counterfactuals for seven race situations."""

from dataclasses import dataclass, field, replace

from tools.analysis.competitor_scenario_trace import START, Phase, PitVisit, Trace, scoring_crossing_at_or_after


@dataclass(frozen=True)
class ContextUpdate:
    seconds: float
    values: dict[str, object] = field(default_factory=dict)
    countdowns: dict[str, float] = field(default_factory=dict)


@dataclass(frozen=True)
class FeedGap:
    start: float
    end: float


@dataclass(frozen=True)
class World:
    name: str
    trace: Trace
    context: dict[str, object] = field(default_factory=dict)
    checkpoints: tuple[float, ...] = (0, 55)
    gap: FeedGap | None = None
    recording_end: float | None = None
    countdowns: dict[str, float] = field(default_factory=dict)
    context_updates: tuple[ContextUpdate, ...] = ()


def pit(at, added=24, stall=22, kind="routine", queue=0, *, transfer_limit=None):
    return PitVisit(at, 11 + queue, stall, 12, added, kind, transfer_limit)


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
              {"pitAccess": "closed", "lapGroup": "lapped"}, countdowns={"eligibleAfterSeconds": lapped_open}),
        World("closed-through-finish", replace(track, terminal=194),
              {"pitAccess": "closed"}, countdowns={"eligibleAfterSeconds": lapped_open}),
        World("emergency-crossing", replace(track, visits=(pit(emergency, 7, 10, "emergency"),)),
              {"pitAccess": "closed"}, countdowns={"eligibleAfterSeconds": lapped_open}),
        World("lead-lap-wave", replace(track, visits=(pit(leaders_open + 6, queue=8),)),
              {"pitAccess": "closed", "lapGroup": "lead"}, countdowns={"eligibleAfterSeconds": leaders_open}),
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
        World("take-flag", replace(track, terminal=local_finish), {"extraLap": False},
              countdowns={"remainingClockSeconds": clock_expires}),
        World("class-extra-lap", replace(track, terminal=extra_finish + splash.exit - splash.entry, visits=(splash,)),
              {"extraLap": True}, countdowns={"remainingClockSeconds": clock_expires}),
        World("finish-under-yellow", replace(oval, terminal=112), {"overtimeDeclared": False}, (0, 60)),
        World("overtime-restart", replace(oval, terminal=305, visits=(pit(181, 12, 12, "splash"),)),
              {"overtimeDeclared": True}, (0, 60)),
    ]


def equal_service(track, rng):
    dwell = rng.uniform(20, 28)
    entry = -dwell - 38
    track = replace(track, start_fuel=22)
    service = (
        ("tires-only", 0, "tires", 0, {"fuelAllowed": False}),
        ("repair", 0, "repair", None, {"fuelAllowed": True}),
        ("short-fill", rng.uniform(6, 11), "splash", 12, {"fuelAllowed": True, "transferLimitLiters": 12}),
        ("routine-fill", rng.uniform(37, 50), "routine", None, {"fuelAllowed": True}),
    )
    result = []
    for name, amount, kind, limit, context in service:
        stops = (pit(entry, amount, dwell, kind, transfer_limit=limit),)
        if amount < 2:
            stops += (pit(rng.uniform(122, 160)),)
        result.append(World(name, replace(track, visits=stops), context, (0, 80)))
    return result


def active_and_repeat(track, rng):
    first = pit(-12, 20, rng.uniform(19, 25), queue=8)
    return [World(name, replace(track, visits=(first,) + (() if second is None else (pit(second, 0, 5, "penalty"),))),
                  checkpoints=(-13, 0, 1, 67))
            for name, second in (("one-entry", None), ("repeat-120", 120), ("repeat-after-120", 120.1),
                                 ("repeat-300", 300), ("repeat-after-300", 300.1))]


def gap_and_hidden_stop(track, rng):
    hidden_entry = rng.uniform(-110, -94)
    gap = FeedGap(start=-145, end=0)
    return [
        World("hidden-routine-fill", replace(track, visits=(pit(hidden_entry, 34),)), checkpoints=(0, 106), gap=gap),
        World("stay-out", replace(track, visits=(pit(154, 24),)), checkpoints=(0, 106), gap=gap),
        World("unresolved-recording", replace(track, visits=(pit(154, 24),)),
              checkpoints=(0,), gap=gap, recording_end=66),
        World("known-retirement", replace(track, terminal=55, terminal_kind="retirement"),
              checkpoints=(0,), gap=gap, recording_end=66),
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
        World("traffic-delay", traffic, {"traffic": "behind-lapped-car"}, (0, 70, 192),
              context_updates=(ContextUpdate(traffic_clear, values={"traffic": "clear"}),)),
        World("lift-and-coast", saving, {"traffic": "clear"}, (0, 70, 192)),
    ]


def weather_and_driver(track, rng):
    rain = replace(track, phases=(track.phases[0], Phase(47, 119, 2.55)),
                   visits=(pit(rng.uniform(77, 109), 0, 28, "tires"),))
    drying = replace(track, phases=(Phase(START, 108, 2.5), Phase(48, 93, 3.2)),
                     visits=(pit(rng.uniform(85, 115), 0, 28, "tires"),))
    driver_stop = rng.uniform(95, 119)
    swap_without_fuel = pit(driver_stop, 0, 32, "driver-change")
    swap_with_fuel = pit(driver_stop, 36, 32, "driver-change")
    new_stint = ContextUpdate(swap_without_fuel.exit, countdowns={"driverStintSecondsRemaining": 3600})
    return [
        World("wet-crossover", rain, {"rainTrend": "building"}, (0, 65, 185)),
        World("dry-crossover", drying, {"rainTrend": "clearing"}, (0, 65, 185)),
        World("stable-conditions", track, {"rainTrend": "stable"}, (0, 65, 185)),
        World("swap-no-refuel", replace(track, visits=(swap_without_fuel,)), checkpoints=(0, 65, 185),
              countdowns={"driverStintSecondsRemaining": 135}, context_updates=(new_stint,)),
        World("swap-and-refuel", replace(track, visits=(swap_with_fuel,)), checkpoints=(0, 65, 185),
              countdowns={"driverStintSecondsRemaining": 135}, context_updates=(new_stint,)),
        World("no-imminent-swap", track, checkpoints=(0, 65, 185), countdowns={"driverStintSecondsRemaining": 420}),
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
