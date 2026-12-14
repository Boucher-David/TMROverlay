using Microsoft.Extensions.Logging;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.PitService;
using TmrOverlay.Core.Telemetry.Live;
using TmrOverlay.Core.TrackMaps;

namespace TmrOverlay.App.History;

internal sealed class PitRejoinProjectionQueryService
{
    private const int MaximumStopSamples = 8;
    private static readonly TimeSpan EvidencePollInterval = TimeSpan.FromSeconds(1);
    private readonly FuelV2HistoryOptions _options;
    private readonly FuelV2HistoryStore _store;
    private readonly IFuelV2CurrentSessionEvidenceSource? _currentSessionEvidenceSource;
    private readonly ILogger<PitRejoinProjectionQueryService>? _logger;
    private readonly object _sync = new();
    private CachedHistory? _cachedHistory;
    private Task<CachedHistory>? _historyLoad;
    private CachedLive? _cachedLive;

    public PitRejoinProjectionQueryService(FuelV2HistoryOptions options, FuelV2HistoryStore store,
        IFuelV2CurrentSessionEvidenceSource? currentSessionEvidenceSource = null,
        ILogger<PitRejoinProjectionQueryService>? logger = null)
    {
        _options = options;
        _store = store;
        _currentSessionEvidenceSource = currentSessionEvidenceSource;
        _logger = logger;
    }

    public TrackMapPitRejoinProjection? Lookup(LiveTelemetrySnapshot snapshot, DateTimeOffset now)
    {
        if (!_options.Enabled
            || !snapshot.HasFrameForCurrentContext
            || !snapshot.HasSessionInfoForCurrentCollection
            || snapshot.LatestSample is not
            {
                IsOnTrack: true,
                IsReplayPlaying: not true,
                PlayerCarInPitStall: false,
                OnPitRoad: false,
                TeamOnPitRoad: not true,
                PitstopActive: false,
                PitsOpen: true,
                PitRepairLeftSeconds: not > 0d,
                PitOptRepairLeftSeconds: not > 0d
            } sample
            || !PitServiceRequestFlags.IsFuelOnly(sample.PitServiceFlags)
            || LiveRaceControlFlags.HasYellowFamily(sample.SessionFlags)
            || !LiveLocalStrategyContext.ForRequirement(snapshot, now, OverlayContextRequirement.LocalPlayerInCar).IsAvailable)
        {
            return null;
        }

        var models = snapshot.CompleteModels();
        if (models.Session.SessionState != 4
            || models.RaceProjection.PaceTransitionActive
            || models.PitService.Request.SelectedFuelLiters is not { } selectedFuel
            || selectedFuel <= 0d)
        {
            return null;
        }

        var context = snapshot.Context;
        var identity = FuelV2CaptureSessionIdentity.From(snapshot, models.Session);
        var assignment = PitServiceRouteAssignment.From(context);
        var build = context.Session.BuildVersion?.Trim();
        var rule = context.Session.DCRuleSet?.Trim();
        if (!identity.IsReadyToRecord
            || identity.SessionFamily is not ("race" or "practice" or "test")
            || string.IsNullOrEmpty(build) || string.IsNullOrEmpty(rule)
            || !assignment.IsComplete)
        {
            return null;
        }

        var fuel = models.FuelPit.Fuel;
        if (!fuel.HasValidFuel || fuel.FuelLevelLiters is not { } currentFuel)
        {
            return null;
        }

        var fuelRules = context.FuelCapacityRules;
        var capacity = FuelV2EffectiveCapacityResolver.From(context.Car.DriverCarFuelMaxLiters,
            fuelRules.DriverCarMaxFuelPercent, fuelRules.CarClassMaxFuelPercent, currentFuel);
        if (!capacity.CanDriveFuelAdvice || capacity.EffectiveCapacityLiters is not { } effectiveCapacity)
        {
            return null;
        }

        var cleanLaps = snapshot.FuelPerLapWindow.CleanSamples
            .Where(lap => lap.HadOffTrackTime != true
                && double.IsFinite(lap.ElapsedSeconds) && lap.ElapsedSeconds > 0d
                && double.IsFinite(lap.FuelPerLapLiters) && lap.FuelPerLapLiters > 0d)
            .TakeLast(3)
            .ToArray();
        if (cleanLaps.Length < 3)
        {
            return null;
        }

        var referencePace = cleanLaps.Select(lap => lap.ElapsedSeconds).Order().ElementAt(1);
        var lapAge = sample.SessionTime - cleanLaps[^1].CompletedAtSessionTimeSeconds;
        if (!double.IsFinite(lapAge) || lapAge < 0d || lapAge > 3d * referencePace)
        {
            return null;
        }

        var scope = new ExactScope(identity.CarKey, identity.TrackLayout, identity.SessionFamily, build, rule,
            context.Track.TrackVersion?.Trim(), assignment.PitBoxIdentity!, assignment.PitSpeedRuleIdentity!,
            assignment.TrackNumPitStalls!.Value);
        var (observations, current) = LookupTimings(scope, identity, snapshot, now, sample.CapturedAtUtc);

        return TrackMapPitRejoinCalculator.Project(sample.LapDistPct, currentFuel, effectiveCapacity,
            selectedFuel, cleanLaps.Average(lap => lap.FuelPerLapLiters), referencePace, observations,
            current ? "current-session fuel-only stops and recent local pace" : "matched fuel-only stops and recent local pace");
    }

    private (PitRejoinStopTiming[] Timings, bool CurrentSession) LookupTimings(ExactScope scope,
        FuelV2CaptureSessionIdentity identity, LiveTelemetrySnapshot snapshot, DateTimeOffset now, DateTimeOffset frameTime)
    {
        lock (_sync)
        {
            if (_currentSessionEvidenceSource is not null && (_cachedLive is null
                || _cachedLive.Scope != scope || _cachedLive.Identity != identity
                || _cachedLive.SourceId != snapshot.SourceId || _cachedLive.StartedAtUtc != snapshot.StartedAtUtc
                || now < _cachedLive.CheckedAtUtc || now - _cachedLive.CheckedAtUtc >= EvidencePollInterval))
            {
                var live = _currentSessionEvidenceSource.GetCurrentSessionEvidenceSnapshot().Evidence;
                _cachedLive = new CachedLive(scope, identity, snapshot.SourceId, snapshot.StartedAtUtc, now,
                    LoadCurrentSession(scope, identity, snapshot, live));
            }

            var liveTimings = _cachedLive?.Timings.Where(timing => timing.ObservedAtUtc <= frameTime).ToArray();
            if (liveTimings is { Length: > 0 })
            {
                return (liveTimings, true);
            }

            return (GetCachedHistory(scope).Where(timing => timing.ObservedAtUtc <= frameTime).ToArray(), false);
        }
    }

    private PitRejoinStopTiming[] GetCachedHistory(ExactScope scope)
    {
        var revision = _store.Revision;
        if (_historyLoad is { IsCompletedSuccessfully: true } completed)
        {
            _cachedHistory = completed.Result;
            _historyLoad = null;
        }

        if (_cachedHistory is { } cached && cached.Scope == scope && cached.Revision == revision)
        {
            return cached.Timings;
        }

        // Native refresh and browser model requests share this query. Leave
        // the marker absent while a single background read refreshes history.
        _historyLoad ??= Task.Run(() =>
        {
            try
            {
                return new CachedHistory(scope, revision, LoadHistory(scope));
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Could not load pit rejoin timing history");
                return new CachedHistory(scope, revision, []);
            }
        });
        return [];
    }

    private PitRejoinStopTiming[] LoadHistory(ExactScope scope)
    {
        var families = new[] { scope.Family, "race", "practice", "test" }.Distinct(StringComparer.Ordinal);
        return families.SelectMany(family => _store.ReadExactSummaries(new FuelV2HistoryComboIdentity
            {
                CarKey = scope.CarKey,
                TrackKey = scope.Layout.Key,
                TrackLayoutKey = scope.Layout.Key,
                TrackLayoutIdentitySource = scope.Layout.Source,
                SessionKey = family
            }).Summaries)
            .Where(summary => MatchesScope(scope, summary.Scope.Session.BuildVersion,
                summary.Scope.Session.DCRuleSet, summary.Scope.Track.TrackVersion))
            .SelectMany(summary => Join(scope, summary.PitRouteObservations ?? [], summary.StationaryServiceObservations ?? []))
            .DistinctBy(sample => sample.ObservedAtUtc)
            .OrderByDescending(sample => sample.ObservedAtUtc)
            .Take(MaximumStopSamples)
            .ToArray();
    }

    private static PitRejoinStopTiming[] LoadCurrentSession(ExactScope scope, FuelV2CaptureSessionIdentity identity,
        LiveTelemetrySnapshot snapshot, FuelV2CurrentSessionEvidence? live)
    {
        if (live is null || live.SessionIdentity != identity
            || snapshot.StartedAtUtc is not { } started || live.UpdatedAtUtc < started
            || !MatchesScope(scope, live.Scope.Session.BuildVersion, live.Scope.Session.DCRuleSet,
                live.Scope.Track.TrackVersion))
        {
            return [];
        }

        return Join(scope, live.PitRouteObservations, live.StationaryServiceObservations)
            .OrderByDescending(sample => sample.ObservedAtUtc)
            .Take(MaximumStopSamples)
            .ToArray();
    }

    private static IEnumerable<PitRejoinStopTiming> Join(ExactScope scope,
        IReadOnlyList<PitServiceRouteObservation> routes, IReadOnlyList<PitServiceStationaryServiceObservation> serviceWindows)
    {
        foreach (var route in routes)
        {
            if (route.Assignment is not { } assignment || route.QualificationFlags is null || !route.HasCompleteRoute
                || route.BoxEntry is not { } entry || route.BoxExit is not { } exit
                || assignment.PitBoxIdentity != scope.PitBox || assignment.PitSpeedRuleIdentity != scope.PitSpeed
                || assignment.TrackNumPitStalls != scope.PitStallCount
                || !string.Equals(assignment.DCRuleSet?.Trim(), scope.Rules, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Pair the pump and route within the same observed stop. The
            // overlap of distinct stationary windows at the box is ambiguous.
            var stops = serviceWindows.Where(service => service.EndedAtUtc > entry.CapturedAtUtc
                    && service.StartedAtUtc < exit.CapturedAtUtc)
                .Take(2)
                .ToArray();
            if (stops.Length == 1 && PitRejoinStopTiming.From(route, stops[0]) is { } timing)
            {
                yield return timing;
            }
        }
    }

    private static bool MatchesScope(ExactScope scope, string? build, string? rules, string? trackVersion) =>
        string.Equals(build?.Trim(), scope.Build, StringComparison.OrdinalIgnoreCase)
        && string.Equals(rules?.Trim(), scope.Rules, StringComparison.OrdinalIgnoreCase)
        && string.Equals(trackVersion?.Trim(), scope.TrackVersion, StringComparison.OrdinalIgnoreCase);

    private sealed record ExactScope(string CarKey, FuelV2HistoryLayoutIdentity Layout, string Family,
        string Build, string Rules, string? TrackVersion, string PitBox, string PitSpeed, int PitStallCount);

    private sealed record CachedHistory(ExactScope Scope, long Revision, PitRejoinStopTiming[] Timings);

    private sealed record CachedLive(ExactScope Scope, FuelV2CaptureSessionIdentity Identity, string? SourceId,
        DateTimeOffset? StartedAtUtc, DateTimeOffset CheckedAtUtc, PitRejoinStopTiming[] Timings);
}
