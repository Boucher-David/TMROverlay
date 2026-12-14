using TmrOverlay.Core.History;

namespace TmrOverlay.Core.Telemetry.Live;

internal sealed class LiveFuelPerLapWindowEstimator
{
    private const int GreenSessionState = 4;
    private const int OffTrackSurface = 0;
    private const int OnTrackSurface = 3;
    private const double FinishLineApproach = 0.90d;
    private const double StartLineExit = 0.10d;
    private const int MaximumSampleCount = 10;
    private const int MaximumPaceSampleCount = 5;
    private const double MinimumFuelBurnLiters = 0.05d;
    private const double MaximumFuelBurnLitersPerLap = 40d;
    private const double MinimumLapSeconds = 20d;
    private const double MaximumLapSeconds = 1800d;

    private readonly Queue<LiveFuelPerLapAcceptedSample> _cleanSamples = new();
    private readonly Queue<(double ElapsedSeconds, DateTimeOffset FinishedAtUtc)> _recentLapPace = new();
    private readonly LiveFuelPerLapWindowOptions _options;
    private LapObservation? _previous;
    private LapObservation? _lapStart;
    private bool _hadOffTrackTime;
    private FuelEdgeAnchor? _edgeAnchor;

    public LiveFuelPerLapWindowEstimator(LiveFuelPerLapWindowOptions? options = null)
    {
        _options = options ?? LiveFuelPerLapWindowOptions.None;
    }

    public void Reset()
    {
        _cleanSamples.Clear();
        _recentLapPace.Clear();
        ResetLap();
        _edgeAnchor = null;
    }

    public LiveFuelPerLapWindow Update(HistoricalTelemetrySample sample)
    {
        var classification = Classify(sample);
        TrackEdgeFuel(sample, classification);

        if (classification == LiveFuelBurnBucket.GreenDriving && ReadObservation(sample) is { } current)
        {
            RecordLapObservation(current);
        }
        else
        {
            ResetLap();
        }

        return BuildWindow();
    }

    private void RecordLapObservation(LapObservation current)
    {
        var previousObservation = _previous;
        _previous = current;
        if (previousObservation is not { } previous)
        {
            return;
        }

        var lapDelta = current.LapCompleted - previous.LapCompleted;
        if (lapDelta < 0 || lapDelta > 1 || current.SessionTimeSeconds < previous.SessionTimeSeconds)
        {
            _lapStart = null;
            _hadOffTrackTime = false;
            return;
        }

        _hadOffTrackTime |= current.IsOffTrack;
        if (lapDelta == 0)
        {
            return;
        }

        // The SDK lap counter proves a crossing. When progress is available,
        // reject a counter change well past the line and interpolate closely
        // spaced observations across it. With only the counter, use its tick.
        if (current.LapDistance is > StartLineExit)
        {
            _lapStart = null;
            _hadOffTrackTime = false;
            return;
        }

        var crossing = StartFinishCrossing(previous, current);
        if (_lapStart is { } start && start.LapCompleted + 1 == crossing.LapCompleted)
        {
            RecordCompletedLap(start, crossing);
        }

        _lapStart = crossing;
        _hadOffTrackTime = current.IsOffTrack;
    }

    private void RecordCompletedLap(LapObservation start, LapObservation finish)
    {
        var elapsedSeconds = finish.SessionTimeSeconds - start.SessionTimeSeconds;
        var fuelUsedLiters = start.FuelLevelLiters - finish.FuelLevelLiters;
        if (elapsedSeconds is < MinimumLapSeconds or > MaximumLapSeconds
            || fuelUsedLiters is < MinimumFuelBurnLiters or > MaximumFuelBurnLitersPerLap
            || RecordPaceAndCheckForSlowOutlier(elapsedSeconds, start.CapturedAtUtc, finish.CapturedAtUtc))
        {
            return;
        }

        _cleanSamples.Enqueue(new LiveFuelPerLapAcceptedSample(
            FuelPerLapLiters: fuelUsedLiters,
            ProgressDeltaLaps: 1d,
            FuelUsedLiters: fuelUsedLiters,
            ElapsedSeconds: elapsedSeconds,
            StartedAtSessionTimeSeconds: start.SessionTimeSeconds,
            CompletedAtSessionTimeSeconds: finish.SessionTimeSeconds)
        {
            CompletedLapNumber = finish.LapCompleted,
            HadOffTrackTime = _hadOffTrackTime,
            FuelStartLiters = start.FuelLevelLiters,
            StartedAtUtc = start.CapturedAtUtc,
            CompletedAtUtc = finish.CapturedAtUtc
        });
        while (_cleanSamples.Count > MaximumSampleCount)
        {
            _cleanSamples.Dequeue();
        }
    }

    private bool RecordPaceAndCheckForSlowOutlier(
        double elapsedSeconds, DateTimeOffset startedAtUtc, DateTimeOffset finishedAtUtc)
    {
        while (_recentLapPace.TryPeek(out var oldest)
            && startedAtUtc - oldest.FinishedAtUtc > LiveRaceProjectionTracker.MaximumRollingWindow)
        {
            _recentLapPace.Dequeue();
        }

        var tooSlow = false;
        if (_recentLapPace.Count >= LiveRaceProjectionTracker.MinimumRollingLapCount)
        {
            var median = _recentLapPace.OrderBy(lap => lap.ElapsedSeconds)
                .ElementAt(_recentLapPace.Count / 2).ElapsedSeconds;
            tooSlow = elapsedSeconds > median * LiveRaceProjectionTracker.SlowLapOutlierMultiplier;
        }

        // Slow laps are excluded from burn, but help the pace reference adapt to a sustained change.
        _recentLapPace.Enqueue((elapsedSeconds, finishedAtUtc));
        if (_recentLapPace.Count > MaximumPaceSampleCount)
        {
            _recentLapPace.Dequeue();
        }

        return tooSlow;
    }

    private static LapObservation StartFinishCrossing(LapObservation previous, LapObservation current)
    {
        if (previous.LapDistance is not >= FinishLineApproach
            || current.LapDistance is not { } afterLine)
        {
            return current;
        }

        var beforeLine = 1d - previous.LapDistance.Value;
        var total = beforeLine + afterLine;
        var fraction = total > 0d ? beforeLine / total : 1d;
        return current with
        {
            SessionTimeSeconds = previous.SessionTimeSeconds
                + fraction * (current.SessionTimeSeconds - previous.SessionTimeSeconds),
            FuelLevelLiters = previous.FuelLevelLiters
                + fraction * (current.FuelLevelLiters - previous.FuelLevelLiters),
            CapturedAtUtc = previous.CapturedAtUtc + (current.CapturedAtUtc - previous.CapturedAtUtc) * fraction
        };
    }

    private void ResetLap()
    {
        _previous = null;
        _lapStart = null;
        _hadOffTrackTime = false;
    }

    private LiveFuelPerLapWindow BuildWindow()
    {
        var samples = _cleanSamples.ToArray();
        return new LiveFuelPerLapWindow(
            Last: samples.Length >= 1
                ? LiveFuelPerLapWindowValue.Live(samples[^1].FuelPerLapLiters, 1)
                : null,
            FiveLapAverage: samples.Length >= 5
                ? LiveFuelPerLapWindowValue.Live(samples.TakeLast(5).Average(sample => sample.FuelPerLapLiters), 5)
                : null,
            TenLapAverage: samples.Length >= 10
                ? LiveFuelPerLapWindowValue.Live(samples.TakeLast(10).Average(sample => sample.FuelPerLapLiters), 10)
                : null,
            Max: MaxWindow(samples),
            AcceptedSampleCount: samples.Length,
            CleanSamples: samples,
            FormationFuelUsedLiters: _edgeAnchor?.FormationFuelUsedLiters,
            PitOrEdgeFuelUsedLiters: _edgeAnchor?.PitOrEdgeFuelUsedLiters);
    }

    private LiveFuelPerLapWindowValue? MaxWindow(IReadOnlyCollection<LiveFuelPerLapAcceptedSample> samples)
    {
        if (samples.Count >= 1)
        {
            var liveMax = LiveFuelPerLapWindowValue.Live(samples.Max(sample => sample.FuelPerLapLiters), samples.Count);
            return _options.MaxSeed is { } seed && seed.FuelPerLapLiters > liveMax.FuelPerLapLiters
                ? seed
                : liveMax;
        }

        return _options.MaxSeed;
    }

    private static LiveFuelBurnBucket Classify(HistoricalTelemetrySample sample)
    {
        if (!IsPositiveFinite(sample.FuelLevelLiters) || !IsFinite(sample.SessionTime))
        {
            return LiveFuelBurnBucket.Unavailable;
        }

        if (sample.OnPitRoad
            || sample.PitstopActive
            || sample.PlayerCarInPitStall
            || sample.TeamOnPitRoad == true
            || sample.IsInGarage)
        {
            return LiveFuelBurnBucket.PitOrEdge;
        }

        if (sample.SessionState is null)
        {
            return LiveFuelBurnBucket.Unavailable;
        }

        if (sample.SessionState < GreenSessionState)
        {
            return LiveFuelBurnBucket.Formation;
        }

        if (sample.SessionState > GreenSessionState)
        {
            return LiveFuelBurnBucket.PitOrEdge;
        }

        if (LiveRaceControlFlags.HasYellowFamily(sample.SessionFlags))
        {
            return LiveFuelBurnBucket.Degraded;
        }

        if (!sample.IsOnTrack)
        {
            return LiveFuelBurnBucket.PitOrEdge;
        }

        if (sample.PlayerTrackSurface is not (null or OnTrackSurface or OffTrackSurface))
        {
            return LiveFuelBurnBucket.Degraded;
        }

        if (sample.PlayerCarIdx is { } playerCarIdx
            && sample.FocusCarIdx is { } focusCarIdx
            && playerCarIdx != focusCarIdx)
        {
            return LiveFuelBurnBucket.Degraded;
        }

        return LiveFuelBurnBucket.GreenDriving;
    }

    private void TrackEdgeFuel(HistoricalTelemetrySample sample, LiveFuelBurnBucket classification)
    {
        if (!IsPositiveFinite(sample.FuelLevelLiters) || !IsFinite(sample.SessionTime))
        {
            _edgeAnchor = null;
            return;
        }

        if (_edgeAnchor is not { } anchor)
        {
            _edgeAnchor = new FuelEdgeAnchor(sample.FuelLevelLiters, classification, null, null);
            return;
        }

        var fuelDelta = anchor.FuelLevelLiters - sample.FuelLevelLiters;
        var formationFuel = anchor.FormationFuelUsedLiters;
        var pitOrEdgeFuel = anchor.PitOrEdgeFuelUsedLiters;
        if (fuelDelta > 0d)
        {
            if (anchor.Bucket == LiveFuelBurnBucket.Formation)
            {
                formationFuel = (formationFuel ?? 0d) + fuelDelta;
            }
            else if (anchor.Bucket is LiveFuelBurnBucket.PitOrEdge or LiveFuelBurnBucket.Degraded)
            {
                pitOrEdgeFuel = (pitOrEdgeFuel ?? 0d) + fuelDelta;
            }
        }

        _edgeAnchor = new FuelEdgeAnchor(sample.FuelLevelLiters, classification, formationFuel, pitOrEdgeFuel);
    }

    private static LapObservation? ReadObservation(HistoricalTelemetrySample sample)
    {
        var lapCompleted = sample.TeamLapCompleted is >= 0
            ? sample.TeamLapCompleted
            : sample.LapCompleted;
        if (lapCompleted is not >= -1)
        {
            return null;
        }

        var lapDistPct = sample.TeamLapDistPct is { } teamLapDistPct && IsValidLapDistance(teamLapDistPct)
            ? teamLapDistPct
            : sample.LapDistPct;
        var distance = IsValidLapDistance(lapDistPct) ? Math.Clamp(lapDistPct, 0d, 1d) : (double?)null;
        return new LapObservation(
            lapCompleted.Value,
            distance,
            sample.FuelLevelLiters,
            sample.SessionTime,
            sample.CapturedAtUtc,
            sample.PlayerTrackSurface == OffTrackSurface);
    }

    private static bool IsValidLapDistance(double value) => value is >= 0d and <= 1.000001d;

    private static bool IsPositiveFinite(double value)
    {
        return IsFinite(value) && value > 0d;
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private readonly record struct LapObservation(
        int LapCompleted,
        double? LapDistance,
        double FuelLevelLiters,
        double SessionTimeSeconds,
        DateTimeOffset CapturedAtUtc,
        bool IsOffTrack);

    private sealed record FuelEdgeAnchor(
        double FuelLevelLiters,
        LiveFuelBurnBucket Bucket,
        double? FormationFuelUsedLiters,
        double? PitOrEdgeFuelUsedLiters);
}

internal sealed record LiveFuelPerLapWindowOptions(LiveFuelPerLapWindowValue? MaxSeed = null)
{
    public static LiveFuelPerLapWindowOptions None { get; } = new();
}

internal sealed record LiveFuelPerLapWindow(
    LiveFuelPerLapWindowValue? Last,
    LiveFuelPerLapWindowValue? FiveLapAverage,
    LiveFuelPerLapWindowValue? TenLapAverage,
    LiveFuelPerLapWindowValue? Max,
    int AcceptedSampleCount,
    IReadOnlyList<LiveFuelPerLapAcceptedSample> CleanSamples,
    double? FormationFuelUsedLiters,
    double? PitOrEdgeFuelUsedLiters)
{
    // CleanSamples is the existing capture/diagnostics name for accepted
    // green running. A completed lap can include off-track time.
    public static LiveFuelPerLapWindow Empty { get; } = new(
        Last: null,
        FiveLapAverage: null,
        TenLapAverage: null,
        Max: null,
        AcceptedSampleCount: 0,
        CleanSamples: [],
        FormationFuelUsedLiters: null,
        PitOrEdgeFuelUsedLiters: null);
}

internal sealed record LiveFuelPerLapWindowValue(
    double FuelPerLapLiters,
    int SampleCount,
    LiveFuelPerLapWindowSource Source,
    LiveFuelPerLapConfidence Confidence,
    string Label)
{
    public static LiveFuelPerLapWindowValue Live(double fuelPerLapLiters, int sampleCount)
    {
        return new LiveFuelPerLapWindowValue(
            FuelPerLapLiters: fuelPerLapLiters,
            SampleCount: sampleCount,
            Source: LiveFuelPerLapWindowSource.LiveCleanRace,
            Confidence: sampleCount >= 5
                ? LiveFuelPerLapConfidence.High
                : LiveFuelPerLapConfidence.Medium,
            Label: "live");
    }

    public static LiveFuelPerLapWindowValue QualifyingSeed(double fuelPerLapLiters)
    {
        return new LiveFuelPerLapWindowValue(
            FuelPerLapLiters: fuelPerLapLiters,
            SampleCount: 0,
            Source: LiveFuelPerLapWindowSource.QualifyingSeed,
            Confidence: LiveFuelPerLapConfidence.Low,
            Label: "quali");
    }

    public static LiveFuelPerLapWindowValue HistorySeed(double fuelPerLapLiters)
    {
        return new LiveFuelPerLapWindowValue(
            FuelPerLapLiters: fuelPerLapLiters,
            SampleCount: 0,
            Source: LiveFuelPerLapWindowSource.HistorySeed,
            Confidence: LiveFuelPerLapConfidence.Low,
            Label: "history");
    }
}

internal sealed record LiveFuelPerLapAcceptedSample(
    double FuelPerLapLiters,
    double ProgressDeltaLaps,
    double FuelUsedLiters,
    double ElapsedSeconds,
    double StartedAtSessionTimeSeconds,
    double CompletedAtSessionTimeSeconds)
{
    public int? CompletedLapNumber { get; init; }
    public bool? HadOffTrackTime { get; init; }
    public double? FuelStartLiters { get; init; }
    public DateTimeOffset? StartedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
}

internal enum LiveFuelBurnBucket
{
    Unavailable,
    Formation,
    GreenDriving,
    Degraded,
    PitOrEdge
}

internal enum LiveFuelPerLapWindowSource
{
    LiveCleanRace,
    QualifyingSeed,
    HistorySeed
}

internal enum LiveFuelPerLapConfidence
{
    High,
    Medium,
    Low
}
