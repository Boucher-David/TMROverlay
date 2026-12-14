using TmrOverlay.App.History;
using TmrOverlay.Core.Fuel.V2;
using TmrOverlay.Core.History;
using Xunit;

namespace TmrOverlay.App.Tests.Fuel;

public sealed partial class SyntheticMidStintPitTimelineTests
{
    private static double HistoryBurn(CarTrackProfile profile) => profile.GreenBurnLiters * 1.35;

    public sealed class PitHistoryFixture : IAsyncLifetime
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "tmr-pit-timelines", Guid.NewGuid().ToString("N"));

        internal FuelV2HistoryNormalBurnQueryService V2Query { get; private set; } = null!;

        internal SessionHistoryQueryService V1Query(bool enabled) => new(Options(enabled));

        public async Task InitializeAsync()
        {
            var v1Store = new SessionHistoryStore(Options(enabled: true));
            var v2Options = new FuelV2HistoryOptions { ResolvedHistoryRoot = Path.Combine(_root, "fuel-v2") };
            var v2Store = new FuelV2HistoryStore(v2Options);
            foreach (var profile in Profiles)
            {
                var context = SessionInfoSummaryParser.Parse(SessionYaml(profile, capacityFactor: 1));
                var burn = HistoryBurn(profile);
                await v1Store.SaveAsync(new HistoricalSessionSummary
                {
                    SourceCaptureId = $"synthetic-history-{profile.Car}",
                    StartedAtUtc = Start.AddDays(-2),
                    FinishedAtUtc = Start.AddDays(-2).AddHours(1),
                    Combo = HistoricalComboIdentity.From(context),
                    Car = context.Car,
                    Track = context.Track,
                    Session = context.Session,
                    Conditions = new HistoricalConditions(),
                    Metrics = new HistoricalSessionMetrics
                    {
                        SampleFrameCount = 10_000,
                        CaptureDurationSeconds = 3600,
                        ValidDistanceLaps = 12,
                        CompletedValidLaps = 12,
                        FuelPerLapLiters = burn,
                        AverageLapSeconds = profile.LapSeconds,
                    },
                    Quality = new HistoricalDataQuality { Confidence = "high", ContributesToBaseline = true, Reasons = [] }
                }, CancellationToken.None);

                await WriteClassifiedAggregate(v2Store, context, burn);
            }

            V2Query = new FuelV2HistoryNormalBurnQueryService(v2Options, v2Store);
        }

        public Task DisposeAsync()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }

            return Task.CompletedTask;
        }

        private SessionHistoryOptions Options(bool enabled) => new()
        {
            Enabled = enabled,
            ResolvedUserHistoryRoot = Path.Combine(_root, "user"),
            ResolvedBaselineHistoryRoot = Path.Combine(_root, "empty-baseline")
        };

        // The sweep exercises the real exact-history read path. Import and
        // rebuilding aggregate contents from captured laps are separate tests.
        private static Task WriteClassifiedAggregate(FuelV2HistoryStore store, HistoricalSessionContext context, double burn)
        {
            var layout = FuelV2HistoryIdentity.TrackLayout(
                context.Track.TrackId, context.Track.TrackName, context.Track.TrackDisplayName, context.Track.TrackConfigName);
            Assert.True(layout.IsExact);
            var car = FuelV2HistoryIdentity.Car(context.Car.CarId, context.Car.CarPath);
            Assert.True(car.IsExact);
            var combo = new FuelV2HistoryComboIdentity
            {
                CarKey = car.Key,
                TrackKey = layout.Key,
                TrackLayoutKey = layout.Key,
                TrackLayoutIdentitySource = layout.Source,
                SessionKey = "race"
            };
            var aggregate = new FuelV2HistoryAggregate
            {
                UpdatedAtUtc = Start.AddDays(-2),
                Scope = new FuelV2HistorySessionScope
                {
                    Combo = combo,
                    Car = new FuelV2HistoryCarIdentity { CarId = context.Car.CarId, CarPath = context.Car.CarPath },
                    Track = new FuelV2HistoryTrackIdentity
                    {
                        TrackId = context.Track.TrackId,
                        TrackName = context.Track.TrackName,
                        TrackConfigName = context.Track.TrackConfigName
                    },
                    Session = new FuelV2HistorySessionIdentity { SessionType = "Race" }
                },
                SummaryCount = 1,
                ClassifiedSessionCount = 1,
                LearningEligibleSessionCount = 1,
                AcceptedLapFuelPerLapLiters = new FuelV2HistoryMetric
                {
                    SampleCount = 12,
                    Mean = burn,
                    Minimum = burn,
                    Maximum = burn
                }
            };
            var directory = store.GetSessionDirectory(combo);
            Directory.CreateDirectory(directory);
            return SessionHistoryStore.WriteAtomicallyAsync(
                Path.Combine(directory, "aggregate.json"), aggregate, CancellationToken.None);
        }
    }
}
