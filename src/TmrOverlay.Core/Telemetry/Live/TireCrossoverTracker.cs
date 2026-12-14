using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed record TirePaceScope(
    int TrackId, string Layout, string TrackVersion, string Car, string RuleSet, string Build,
    int Wetness, int TrackTemperatureBand, string SurfaceTrend);

internal sealed record TirePaceLap(TirePaceScope Scope, bool Wet, double LapSeconds);

internal sealed record TireCrossoverSessionEvidence(
    IReadOnlyList<TirePaceLap> Laps,
    IReadOnlyList<TireCrossoverEvent> Decisions);

internal sealed record TireCrossoverEvent(
    double SessionSeconds, TireCrossoverReport Decision, int SdkTick, int SessionInfoUpdate);

internal sealed class TirePaceHistory
{
    private readonly Dictionary<string, TireCrossoverSessionEvidence> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<TirePaceScope, double?> _projections = [];

    public void Add(string captureId, TireCrossoverSessionEvidence evidence)
    {
        lock (_sessions)
        {
            _sessions[captureId] = evidence;
            if (_sessions.Count > 32)
            {
                _sessions.Remove(_sessions.Keys.Min(StringComparer.Ordinal)!);
            }
            _projections.Clear();
        }
    }

    public double? Project(TirePaceScope scope)
    {
        lock (_sessions)
        {
            if (_projections.TryGetValue(scope, out var cached))
            {
                return cached;
            }

            var matching = _sessions.Values.Select(session => session.Laps.Where(lap =>
                    lap.Scope == scope && double.IsFinite(lap.LapSeconds) && lap.LapSeconds > 10).ToArray())
                .Where(laps => laps.Length > 0)
                .ToArray();
            var wet = matching.Where(laps => laps.Any(lap => lap.Wet)).ToArray();
            var slick = matching.Where(laps => laps.Any(lap => !lap.Wet)).ToArray();
            if (wet.Length < 2 || slick.Length < 2)
            {
                return _projections[scope] = null;
            }

            var wetLaps = wet.SelectMany(laps => laps).Where(lap => lap.Wet).Select(lap => lap.LapSeconds).ToArray();
            var slickLaps = slick.SelectMany(laps => laps).Where(lap => !lap.Wet).Select(lap => lap.LapSeconds).ToArray();
            return _projections[scope] = wetLaps.Length >= 4 && slickLaps.Length >= 4
                ? TireCrossoverTracker.Median(wetLaps) - TireCrossoverTracker.Median(slickLaps)
                : null;
        }
    }
}

internal sealed class TireCrossoverTracker(TirePaceHistory history)
{
    private const int NeutralizedFlags = 0xC318;
    private const double MaxObservationGapSeconds = 2;
    private readonly Dictionary<int, Runner> _runners = [];
    private readonly List<TirePaceLap> _laps = [];
    private readonly List<TireCrossoverEvent> _decisions = [];
    private readonly Dictionary<string, PaceWindow> _pace = new(StringComparer.OrdinalIgnoreCase);
    private double _latest = double.NegativeInfinity;
    private int? _surfaceCandidate;
    private double _surfaceCandidateSince;
    private int? _stableSurface;
    private string _surfaceTrend = "stable";
    private double _surfaceChangedAt;
    private TireCrossoverReport? _report;

    public TireCrossoverReport? Observe(HistoricalSessionContext context, HistoricalTelemetrySample sample, LiveRaceModels models)
    {
        var now = sample.SessionTime;
        if (!double.IsFinite(now) || !string.Equals(context.Session.SessionType, "Race", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (now < _latest - MaxObservationGapSeconds)
        {
            Reset();
        }

        if (now - _latest < 0.5)
        {
            return _report;
        }

        _latest = now;
        UpdateSurface(models.Weather.TrackWetness, now);
        var green = sample.SessionState == 4 && sample.SessionFlags is { } flags && (flags & NeutralizedFlags) == 0;
        if (!green)
        {
            foreach (var runner in _runners.Values)
            {
                runner.Interrupt();
            }
            _report = null;
            return null;
        }

        var compounds = models.TireCompounds.Cars
            .Where(car => car.Evidence.IsUsable)
            .ToDictionary(car => car.CarIdx);
        var drivers = context.Drivers.Where(driver => driver.CarIdx is >= 0 && !string.IsNullOrWhiteSpace(driver.CarPath))
            .GroupBy(driver => driver.CarIdx!.Value)
            .ToDictionary(group => group.Key, group => group.First().CarPath!);
        var allowedWets = models.TireCompounds.Definitions.Any(definition => Classify(definition.Label) == true);
        var allowedSlicks = models.TireCompounds.Definitions.Any(definition => Classify(definition.Label) == false);
        var player = models.Reference.PlayerCarIdx ?? sample.PlayerCarIdx;
        var focus = models.Reference.FocusCarIdx ?? player;
        foreach (var row in models.Timing.OverallRows)
        {
            if (!drivers.TryGetValue(row.CarIdx, out var car)
                || !compounds.TryGetValue(row.CarIdx, out var compound)
                || Classify(compound.Label) is not { } wet)
            {
                continue;
            }

            if (!_runners.TryGetValue(row.CarIdx, out var runner))
            {
                runner = new Runner(row.CarIdx, car);
                _runners[row.CarIdx] = runner;
            }

            runner.Observe(row, wet, now, Scope(context, models.Weather, car), _laps);
        }

        if (focus is not { } focusIdx || !drivers.TryGetValue(focusIdx, out var focusModel)
            || !allowedWets || !allowedSlicks)
        {
            _report = null;
            return null;
        }

        var peers = _runners.Values.Where(runner => runner.Car == focusModel && now - runner.SeenAt <= MaxObservationGapSeconds).ToArray();
        var wetCars = peers.Count(runner => runner.Wet);
        var slickCars = peers.Length - wetCars;
        var freshness = Math.Clamp((models.RaceProgress.RacePaceSeconds ?? 100d) * 2.5d, 180d, 1200d);
        var recent = peers.Where(runner => runner.CurrentLap is { } lap && now - lap.At <= freshness).ToArray();
        var wets = recent.Where(runner => runner.Wet).ToArray();
        var slicks = recent.Where(runner => !runner.Wet).ToArray();
        var switches = recent.Count(runner => runner.VerifiedSwitch);
        var oneVerifiedWet = wets.Length == 1 && SwitchHasMatchedPace(wets[0], slicks);
        var oneVerifiedSlick = slicks.Length == 1 && SwitchHasMatchedPace(slicks[0], wets);
        var enoughPeers = wets.Length >= 2 && slicks.Length >= 2
            || oneVerifiedWet && slicks.Length >= 2
            || oneVerifiedSlick && wets.Length >= 2;
        TirePaceComparison? comparison = enoughPeers
            ? new TirePaceComparison(Median(wets.Select(r => r.CurrentLap!.Seconds)) - Median(slicks.Select(r => r.CurrentLap!.Seconds)),
                wets.Length, slicks.Length, switches)
            : null;
        _pace.TryGetValue(focusModel, out var prior);
        var latestLap = enoughPeers ? recent.Max(runner => runner.CurrentLap!.At) : 0;
        if (comparison is { } measured && (prior is null || latestLap > prior.LatestLap))
        {
            var driverSet = recent.Where(runner => !runner.VerifiedSwitch).ToHashSet();
            var stableComparison = prior is not null
                && (driverSet.Count(runner => prior.Stayers.Contains(runner)) >= 3 || switches == 0 && prior.Stayers.SetEquals(driverSet));
            var sameDirection = stableComparison && Math.Sign(prior!.Value) == Math.Sign(measured.WetMinusSlickSeconds);
            var latestWet = wets.Max(runner => runner.CurrentLap!.At);
            var latestSlick = slicks.Max(runner => runner.CurrentLap!.At);
            var confirmation = sameDirection && (prior!.Confirmed
                || latestWet > prior.WetConfirmationStart && latestSlick > prior.SlickConfirmationStart);
            prior = new PaceWindow(latestLap, measured.WetMinusSlickSeconds,
                stableComparison ? prior!.EarlierAdvantage ?? prior.Value : null, confirmation,
                sameDirection ? prior!.WetConfirmationStart : latestWet,
                sameDirection ? prior!.SlickConfirmationStart : latestSlick, driverSet);
            _pace[focusModel] = prior;
        }

        var slowdowns = slicks.Where(runner => runner.EarlierSlickLap is not null && runner.PreviousLap is not null)
            .Select(runner => Math.Min(runner.CurrentLap!.Seconds, runner.PreviousLap!.Seconds) - runner.EarlierSlickLap!.Seconds)
            .ToArray();
        var slowdown = slowdowns.Length >= 2 && slowdowns.Count(delta => delta >= 0.8) >= (slowdowns.Length + 1) / 2
            ? Median(slowdowns)
            : (double?)null;
        var projection = comparison is null && Scope(context, models.Weather, focusModel) is { } scope
            ? history.Project(scope)
            : null;
        TireStopComparison? stop = null;
        if (comparison is { } current && player == focus && _runners.TryGetValue(focusIdx, out var local)
            && sample.IsOnTrack && local.IsOnCircuit && sample.PitsOpen == true
            && models.Session.SessionLapsRemain is > 0 and < 1000)
        {
            var losses = recent.Where(runner => runner.Wet == (current.WetMinusSlickSeconds < 0) && runner.StopLossSeconds.HasValue)
                .Select(runner => runner.StopLossSeconds!.Value)
                .ToArray();
            if (losses.Length >= 2)
            {
                var remainingLaps = models.Session.SessionLapsRemain.Value;
                if (models.Session.SessionTimeRemainSeconds is > 0 and < 604800
                    && models.RaceProgress.RacePaceSeconds is > 0)
                {
                    remainingLaps = Math.Min(remainingLaps,
                        (int)(models.Session.SessionTimeRemainSeconds.Value / models.RaceProgress.RacePaceSeconds.Value));
                }
                stop = new TireStopComparison(local.Wet, local.Wet ? allowedSlicks : allowedWets,
                    PitWindowOpen: true, remainingLaps, losses.Max());
            }
        }

        var decision = TireCrossoverDecision.Evaluate(_surfaceTrend, wetCars, slickCars, switches, slowdown,
            comparison, prior?.EarlierAdvantage, prior?.Confirmed == true, projection, stop) with
        {
            Audit = new TireCrossoverAudit(
                focusIdx, focusModel, models.Weather.TrackWetness, models.Weather.PrecipitationPercent,
                prior?.Confirmed == true, prior?.EarlierAdvantage, stop,
                recent.Select(runner => new TireComparatorLap(
                    runner.CarIdx, runner.Wet, runner.CurrentLap!.Seconds, runner.CurrentLap.At,
                    runner.VerifiedSwitch)).ToArray(), sample.SessionTick, sample.SessionInfoUpdate, now)
        };
        if (_report is null || _report.Status != decision.Status || _report.SurfaceTrend != decision.SurfaceTrend
            || _report.Evidence != decision.Evidence
            || _report.WetMinusSlickSeconds != decision.WetMinusSlickSeconds
            || _report.ActionRecommended != decision.ActionRecommended)
        {
            _decisions.Add(new TireCrossoverEvent(now, decision, sample.SessionTick, sample.SessionInfoUpdate));
            if (_decisions.Count > 2048)
            {
                _decisions.RemoveRange(0, 256);
            }
        }

        if (_laps.Count > 8192)
        {
            _laps.RemoveRange(0, 1024);
        }

        return _report = decision;
    }

    public TireCrossoverSessionEvidence Evidence() => new(_laps.ToArray(), _decisions.ToArray());

    public void Reset()
    {
        _runners.Clear();
        _pace.Clear();
        _laps.Clear();
        _decisions.Clear();
        _latest = double.NegativeInfinity;
        _surfaceCandidate = _stableSurface = null;
        _surfaceTrend = "stable";
        _report = null;
    }

    internal static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static bool SwitchHasMatchedPace(Runner switcher, IReadOnlyList<Runner> stayers)
    {
        if (switcher is not { VerifiedSwitch: true, PreviousLap: not null, PrePitPace: { } before })
        {
            return false;
        }

        var stayerChanges = stayers.Where(runner => !runner.VerifiedSwitch && runner.PreviousLap is not null)
            .Select(runner => runner.PreviousLap!.Seconds - runner.CurrentLap!.Seconds)
            .ToArray();
        return stayerChanges.Length >= 2 && before - switcher.CurrentLap!.Seconds - Median(stayerChanges) >= 0.8d;
    }

    private TirePaceScope? Scope(HistoricalSessionContext context, LiveWeatherModel weather, string car)
    {
        var track = context.Track;
        var session = context.Session;
        return track.TrackId is { } id && track.TrackName is { Length: > 0 } layout
            && track.TrackVersion is { Length: > 0 } version && session.DCRuleSet is { Length: > 0 } rules
            && session.BuildVersion is { Length: > 0 } build && weather.TrackWetness is > 0
            && weather.TrackTempCrewC is { } temp && double.IsFinite(temp)
            ? new TirePaceScope(id, layout, version, car, rules, build, weather.TrackWetness.Value,
                (int)Math.Floor(temp / 5), _surfaceTrend)
            : null;
    }

    private void UpdateSurface(int? wetness, double now)
    {
        if (wetness is null or <= 0)
        {
            _surfaceCandidate = _stableSurface = null;
            _surfaceTrend = "stable";
        }
        else if (_surfaceCandidate != wetness)
        {
            _surfaceCandidate = wetness;
            _surfaceCandidateSince = now;
        }
        else if (_stableSurface != wetness && now - _surfaceCandidateSince >= 15)
        {
            _surfaceTrend = _stableSurface is { } previous ? wetness < previous ? "drying" : "wetting" : "stable";
            _stableSurface = wetness;
            _surfaceChangedAt = now;
        }
        else if (now - _surfaceChangedAt > 240)
        {
            _surfaceTrend = "stable";
        }
    }

    private static bool? Classify(string label) => label.Trim().ToLowerInvariant() switch
    {
        "wet" or "wets" or "rain" or "wet tire" or "wet tyre" or "full wet" => true,
        "slick" or "slicks" or "dry" or "soft" or "medium" or "hard" or "supersoft" or "super soft" => false,
        _ => null
    };

    private sealed record PaceWindow(double LatestLap, double Value, double? EarlierAdvantage,
        bool Confirmed, double WetConfirmationStart, double SlickConfirmationStart, HashSet<Runner> Stayers);

    private sealed record MeasuredLap(double At, double Seconds);

    private sealed class Runner(int carIdx, string car)
    {
        private int? _lap;
        private double? _lapStart;
        private bool _clean;
        private int _skipThroughLap;
        private bool? _fittedWet;
        private bool? _pitEntryCompound;
        private double? _pitEntry;
        private double? _pitCycleStart;
        private double? _prePitPace;
        private int _pitStartLap;
        private double? _pitDuration;

        public string Car { get; } = car;
        public int CarIdx { get; } = carIdx;
        public bool Wet => _fittedWet == true;
        public bool IsOnCircuit { get; private set; }
        public bool VerifiedSwitch { get; private set; }
        public double SeenAt { get; private set; } = double.NegativeInfinity;
        public MeasuredLap? EarlierSlickLap { get; private set; }
        public MeasuredLap? PreviousLap { get; private set; }
        public MeasuredLap? CurrentLap { get; private set; }
        public double? StopLossSeconds { get; private set; }
        public double? PrePitPace => _prePitPace;

        public void Observe(LiveTimingRow row, bool wet, double now, TirePaceScope? scope, List<TirePaceLap> historyLaps)
        {
            if (row.LapCompleted is not { } lap || row.LapDistPct is not (>= 0 and <= 1))
            {
                Interrupt();
                return;
            }
            if (now - SeenAt > MaxObservationGapSeconds)
            {
                Interrupt();
            }

            var onPitRoad = row.OnPitRoad == true;
            var onCircuit = row.TrackSurface == 3 && row.OnPitRoad == false;
            if (IsOnCircuit && onPitRoad && _fittedWet is { } before)
            {
                StopLossSeconds = null;
                VerifiedSwitch = false;
                _pitEntry = now;
                _pitEntryCompound = before;
                _pitCycleStart = _lapStart;
                _pitStartLap = lap;
                _prePitPace = CurrentLap?.Seconds;
            }
            var confirmedChange = false;
            if (onCircuit && _pitEntry is { } entry)
            {
                _pitDuration = now - entry;
                confirmedChange = _pitEntryCompound != wet && _pitDuration > 1;
                VerifiedSwitch = confirmedChange;
                _skipThroughLap = lap + 1;
                _pitEntry = null;
            }

            if (_fittedWet != wet)
            {
                if (!confirmedChange)
                {
                    VerifiedSwitch = false;
                    StopLossSeconds = null;
                }
                _clean = false;
                CurrentLap = PreviousLap = EarlierSlickLap = null;
                _fittedWet = wet;
            }

            var cleanNow = onCircuit && row.IntervalSecondsToPreviousClassRow is not (> 0 and < 0.8);
            if (lap != _lap)
            {
                if (lap == _lap + 1 && lap > 1 && lap > _skipThroughLap && _clean && cleanNow
                    && _lapStart is { } started && row.LastLapTimeSeconds is > 10 and < 1200
                    && Math.Abs(row.LastLapTimeSeconds.Value - (now - started)) <= 1.2)
                {
                    var measured = new MeasuredLap(now, row.LastLapTimeSeconds.Value);
                    PreviousLap = CurrentLap;
                    CurrentLap = measured;
                    if (!wet)
                    {
                        EarlierSlickLap ??= measured;
                    }
                    if (scope is not null)
                    {
                        historyLaps.Add(new TirePaceLap(scope, wet, measured.Seconds));
                    }
                    if (VerifiedSwitch && StopLossSeconds is null && _pitCycleStart is { } cycle
                        && _prePitPace is { } oldPace && _pitDuration is { } duration && lap > _pitStartLap)
                    {
                        StopLossSeconds = Math.Max(duration, now - cycle - (lap - _pitStartLap) * Math.Min(oldPace, measured.Seconds));
                    }
                }

                _lapStart = _lap is not null && row.LapDistPct < 0.035 ? now : null;
                _lap = lap;
                _clean = cleanNow;
            }
            else
            {
                _clean &= cleanNow;
            }

            SeenAt = now;
            IsOnCircuit = onCircuit;
        }

        public void Interrupt()
        {
            _lap = null;
            _lapStart = _pitEntry = _pitCycleStart = _pitDuration = _prePitPace = null;
            IsOnCircuit = _clean = VerifiedSwitch = false;
            StopLossSeconds = null;
        }
    }
}
