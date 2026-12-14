"""Advance a synthetic car through track phases, pit visits, and fuel transfer."""

from dataclasses import dataclass, replace
from math import ceil


START = -480.0


def scoring_crossing_at_or_after(seconds, lap_anchor, lap_seconds):
    return lap_anchor + ceil((seconds - lap_anchor) / lap_seconds) * lap_seconds


@dataclass(frozen=True)
class Phase:
    start: float
    seconds_per_lap: float
    liters_per_lap: float
    caution: bool = False


@dataclass(frozen=True)
class PitVisit:
    entry: float
    inbound: float
    stall: float
    outbound: float
    fuel_added: float
    kind: str
    observed_transfer_limit: float | None = None

    @property
    def stall_start(self):
        return self.entry + self.inbound

    @property
    def stall_end(self):
        return self.stall_start + self.stall

    @property
    def exit(self):
        return self.stall_end + self.outbound


@dataclass(frozen=True)
class State:
    seconds: float
    fuel: float
    green_laps: float
    caution_laps: float

    def progress(self):
        return {"greenLaps": self.green_laps, "cautionLaps": self.caution_laps}


@dataclass(frozen=True)
class Trace:
    capacity: float
    start_fuel: float
    phases: tuple[Phase, ...]
    visits: tuple[PitVisit, ...] = ()
    terminal: float = 360.0
    terminal_kind: str = "finish"
    anchor: float = START
    prior_green_laps: float = 28.0

    def with_earlier_service(self, clock, refueled_liters):
        """Extend the prior green stint back to a plausible routine pit exit."""
        first = self.phases[0]
        extra_laps = (refueled_liters - self.start_fuel) / first.liters_per_lap
        anchor = START - extra_laps * first.seconds_per_lap
        return replace(self, start_fuel=refueled_liters, phases=(replace(first, start=anchor), *self.phases[1:]),
                       anchor=anchor, prior_green_laps=(clock + anchor) / first.seconds_per_lap)

    def phase_at(self, seconds):
        return next(phase for phase in reversed(self.phases) if phase.start <= seconds)

    def pit_at(self, seconds):
        return next((visit for visit in self.visits if visit.entry <= seconds < visit.exit), None)

    def at(self, seconds):
        end = min(seconds, self.terminal)
        marks = {self.anchor, end}
        marks.update(p.start for p in self.phases if self.anchor < p.start < end)
        for visit in self.visits:
            marks.update(t for t in (visit.entry, visit.stall_start, visit.stall_end, visit.exit) if self.anchor < t < end)
        times = sorted(marks)
        fuel = self.start_fuel
        green_laps, caution_laps = self.prior_green_laps, 0.0
        for start, stop in zip(times, times[1:]):
            midpoint = (start + stop) / 2
            phase = self.phase_at(midpoint)
            visit = self.pit_at(midpoint)
            if visit is None:
                progress_rate = 1 / phase.seconds_per_lap
                fuel_rate = -phase.liters_per_lap * progress_rate
            elif visit.stall_start <= midpoint < visit.stall_end:
                progress_rate = 0.0
                fuel_rate = visit.fuel_added / visit.stall - .006
            else:
                progress_rate, fuel_rate = .0025, -.012
            duration = stop - start
            depleted = fuel_rate < 0 and fuel + duration * fuel_rate <= 0
            if depleted:
                duration = fuel / -fuel_rate
                end = start + duration
            fuel = min(self.capacity, max(0.0, fuel + duration * fuel_rate))
            if phase.caution:
                caution_laps += duration * progress_rate
            else:
                green_laps += duration * progress_rate
            if depleted:
                break
        return State(end, fuel, green_laps, caution_laps)

    def terminal_outcome(self):
        end = self.at(self.terminal).seconds
        return end, self.terminal_kind if end == self.terminal else "retirement"
