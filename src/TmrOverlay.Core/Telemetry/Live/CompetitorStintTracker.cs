using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed class CompetitorStintTracker
{
    private const double MaximumObservationGapSeconds = 2;
    private const double MaximumContinuousProgressChange = 0.12;
    private const int MaximumEventsPerEntry = 4096;
    private const int Racing = 4;
    private const int InPitStall = 1;
    private readonly Dictionary<int, Entry> _entries = [];
    private CompetitorStintSnapshot _published = CompetitorStintSnapshot.Empty;
    private double? _lastTime;
    private int? _lastPhase;
    private int _epoch;

    public void Reset()
    {
        _entries.Clear();
        _lastTime = null;
        _lastPhase = null;
        _published = CompetitorStintSnapshot.Empty;
        _epoch++;
    }

    public CompetitorStintSnapshot Observe(HistoricalTelemetrySample sample, bool isRace,
        IReadOnlyList<LiveTimingRow>? timing = null, IReadOnlySet<int>? nonCompetitors = null)
    {
        var now = sample.SessionTime;
        if (!double.IsFinite(now) || now < 0) return _published;
        var phase = sample.SessionState;
        if ((_lastTime is { } last && now < last - MaximumObservationGapSeconds)
            || (isRace && _lastPhase is >= Racing && phase is > 0 and < Racing))
        {
            Reset();
        }
        if (_lastTime is { } latest && now <= latest) return _published;

        var observedStart = isRace && _lastPhase is > 0 and < Racing && phase == Racing
            && _lastTime is { } preStart && now - preStart <= MaximumObservationGapSeconds;
        if (phase is > 0) _lastPhase = phase;
        _lastTime = now;
        if (isRace && phase is < Racing) return _published;

        var caution = sample.SessionFlags.HasValue ? LiveRaceControlFlags.HasFullCourseCaution(sample.SessionFlags) : (bool?)null;
        var changed = false;
        if (nonCompetitors is not null)
        {
            foreach (var carIdx in nonCompetitors) changed |= _entries.Remove(carIdx);
        }
        foreach (var car in sample.AllCars ?? [])
        {
            if (nonCompetitors?.Contains(car.CarIdx) is true) continue;
            if (car.CarIdx < 0 || car.OnPitRoad is null || !IsInWorld(car))
            {
                if (car.TrackSurface == -1 && _entries.TryGetValue(car.CarIdx, out var missing)) changed |= missing.Interrupt();
                continue;
            }
            if (!_entries.TryGetValue(car.CarIdx, out var entry))
            {
                entry = new Entry(car.CarIdx);
                _entries.Add(car.CarIdx, entry);
                changed = true;
            }
            changed |= entry.Observe(car, now, observedStart, caution,
                isRace && phase > Racing && (car.SessionFlags.GetValueOrDefault() & LiveRaceControlFlags.Checkered) != 0,
                timing);
        }

        foreach (var entry in _entries.Values)
        {
            if (now - entry.LastSeen > MaximumObservationGapSeconds) changed |= entry.Interrupt();
        }

        if (changed || now - _published.SessionSeconds >= 1)
        {
            _published = new CompetitorStintSnapshot(_epoch, now,
                _entries.Values.Select(entry => entry.Snapshot(now)).ToArray());
        }
        return _published;
    }

    private static bool IsInWorld(HistoricalCarProximity car) => car.TrackSurface is >= 0 and <= 3
        && car.LapDistPct is >= 0 and <= 1;

    private sealed class Entry(int carIdx)
    {
        private readonly List<CompetitorStintEvent> _events = [];
        private IReadOnlyList<CompetitorStintEvent> _publishedEvents = [];
        private HistoricalCarProximity? _last;
        private double? _stintStart;
        private double? _lapStart;
        private bool _lapHadCaution;
        private bool? _lastCaution;
        private double _greenSeconds;
        private double _cautionSeconds;
        private int _stintLaps;
        private int _completedVisits;
        private int _laneEntries;
        private int _coverageGaps;
        private Visit? _visit;
        private double? _checkeredAt;

        public double LastSeen { get; private set; }

        public bool Observe(HistoricalCarProximity car, double now, bool observedStart, bool? caution, bool checkered,
            IReadOnlyList<LiveTimingRow>? timing)
        {
            if (_checkeredAt.HasValue) return false;
            var previous = _last;
            var elapsed = now - LastSeen;
            var changed = false;
            if (previous is not null && (elapsed > MaximumObservationGapSeconds || Discontinuous(previous, car)))
            {
                changed = Interrupt();
                previous = null;
            }
            var inPit = car.OnPitRoad is true;
            var wasInPit = previous?.OnPitRoad is true;
            if (previous is null && _coverageGaps > 0)
            {
                Add(new CompetitorStintEvent("coverage-resumed", now, car.LapCompleted, car.ClassPosition,
                    null, null, null, null, false));
                changed = true;
            }
            if (inPit)
            {
                if (!wasInPit)
                {
                    var entrySeconds = previous is null ? (double?)null : now;
                    _visit = new Visit(entrySeconds, now);
                    if (entrySeconds.HasValue) _laneEntries++;
                    _lapStart = null;
                    _lapHadCaution = false;
                    changed = true;
                }
                if (car.TrackSurface == InPitStall) _visit!.SawStall = true;
                if (wasInPit && previous?.TrackSurface == InPitStall && car.TrackSurface == InPitStall)
                {
                    _visit!.StallSeconds += elapsed;
                }
            }
            else if (wasInPit)
            {
                var visit = _visit!;
                var through = visit.EntrySeconds.HasValue && !visit.SawStall;
                var kind = through ? "pit-through" : visit.EntrySeconds.HasValue ? "pit-visit" : "pit-exit-only";
                AddWithGap(new CompetitorStintEvent(kind, now,
                    car.LapCompleted, car.ClassPosition, null, visit.EntrySeconds, visit.EntrySeconds is { } start ? now - start : null,
                    visit.StallSeconds > 0 ? visit.StallSeconds : null, false), timing);
                if (visit.EntrySeconds.HasValue) _completedVisits++;
                _visit = null;
                if (!through)
                {
                    ClearStint();
                    _stintStart = now;
                }
                changed = true;
            }
            else if (previous is not null)
            {
                if (_lastCaution is true) _cautionSeconds += elapsed;
                else if (_lastCaution is false) _greenSeconds += elapsed;
                _lapHadCaution |= caution is true;
                if (car.LapCompleted == previous.LapCompleted + 1 && car.LapCompleted > 0)
                {
                    var crossedLap = _lapStart is { } start && now - start >= 10 ? now - start : (double?)null;
                    var reportedLap = car.LastLapTimeSeconds is > 0 && car.LastLapTimeSeconds != previous.LastLapTimeSeconds
                        ? car.LastLapTimeSeconds : null;
                    AddWithGap(new CompetitorStintEvent("lap", now, car.LapCompleted, car.ClassPosition,
                        reportedLap ?? crossedLap, null, null, null, _lapHadCaution), timing);
                    if (_lapStart.HasValue || _stintStart.HasValue && previous.LapCompleted == 0) _stintLaps++;
                    _lapStart = now;
                    _lapHadCaution = caution is true;
                    changed = true;
                }
                else if (car.LapCompleted > previous.LapCompleted + 1)
                {
                    _lapStart = null;
                }
            }
            if (observedStart && !inPit && car.LapCompleted <= 0) _stintStart = now;
            if (checkered)
            {
                _checkeredAt = now;
                Add(new CompetitorStintEvent("checkered", now, car.LapCompleted, car.ClassPosition,
                    null, null, null, null, false));
                changed = true;
            }
            _last = car;
            _lastCaution = caution;
            LastSeen = now;
            return changed;
        }

        public bool Interrupt()
        {
            if (_last is null || _checkeredAt.HasValue) return false;
            if (_visit is { } visit)
            {
                Add(new CompetitorStintEvent("pit-interrupted", LastSeen, _last.LapCompleted, _last.ClassPosition,
                    null, visit.EntrySeconds, null, visit.StallSeconds > 0 ? visit.StallSeconds : null, false));
            }
            Add(new CompetitorStintEvent("coverage-gap", LastSeen, _last.LapCompleted, _last.ClassPosition,
                null, null, null, null, false));
            _coverageGaps++;
            _visit = null;
            _last = null;
            ClearStint();
            return true;
        }

        public CompetitorStintEntry Snapshot(double now) => new(carIdx, !_checkeredAt.HasValue && _last is not null,
            _last?.OnPitRoad, _last?.TrackSurface, LastSeen, _checkeredAt.HasValue,
            _stintStart, _stintStart.HasValue ? (_checkeredAt ?? now) - _stintStart.Value : null, _stintLaps, _laneEntries, _completedVisits,
            _coverageGaps, _greenSeconds, _cautionSeconds, _visit?.FirstSeen, _publishedEvents);

        private void ClearStint()
        {
            _stintStart = null;
            _lapStart = null;
            _lapHadCaution = false;
            _stintLaps = 0;
            _greenSeconds = 0;
            _cautionSeconds = 0;
        }

        private void Add(CompetitorStintEvent value)
        {
            if (_events.Count == MaximumEventsPerEntry) _events.RemoveAt(0);
            _events.Add(value);
            _publishedEvents = _events.ToArray();
        }

        private void AddWithGap(CompetitorStintEvent value, IReadOnlyList<LiveTimingRow>? timing)
        {
            if (timing is not null)
            {
                foreach (var row in timing)
                {
                    if (row.CarIdx != carIdx || !row.GapEvidence.IsUsable) continue;
                    Add(value with { ClassGapSeconds = row.GapSecondsToClassLeader, ClassGapLaps = row.GapLapsToClassLeader });
                    return;
                }
            }
            Add(value);
        }

        private static bool Discontinuous(HistoricalCarProximity previous, HistoricalCarProximity current)
        {
            var change = Math.Abs(previous.LapDistPct - current.LapDistPct);
            return Math.Min(change, 1 - change) > MaximumContinuousProgressChange
                || (previous.LapCompleted >= 0 && current.LapCompleted < previous.LapCompleted);
        }

        private sealed class Visit(double? entrySeconds, double firstSeen)
        {
            public double? EntrySeconds { get; } = entrySeconds;
            public double FirstSeen { get; } = firstSeen;
            public double StallSeconds { get; set; }
            public bool SawStall { get; set; }
        }
    }
}

internal sealed record CompetitorStintSnapshot(int Epoch, double SessionSeconds, IReadOnlyList<CompetitorStintEntry> Entries)
{
    public static CompetitorStintSnapshot Empty { get; } = new(0, 0, []);
}

internal sealed record CompetitorStintEntry(int CarIdx, bool Current, bool? OnPitRoad, int? TrackSurface,
    double LastSeenSeconds, bool Checkered,
    double? StintStartSeconds, double? StintSeconds, int ObservedStintLaps, int ObservedEntries, int CompleteVisits,
    int CoverageGaps, double ObservedGreenSeconds, double ObservedCautionSeconds, double? PitSeenSinceSeconds,
    IReadOnlyList<CompetitorStintEvent> Events);

internal sealed record CompetitorStintEvent(string Kind, double SessionSeconds, int Lap, int? ClassPosition,
    double? LapSeconds, double? EntrySeconds, double? LaneSeconds, double? StallSeconds, bool Caution,
    double? ClassGapSeconds = null, double? ClassGapLaps = null);
