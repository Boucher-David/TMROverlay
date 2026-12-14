using TmrOverlay.App.Overlays.PitWall;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class PitWallViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void UsesNormalizedTimingAndEvidenceForLocalFuelAndPitRequests()
    {
        var model = PitWallViewModel.From(CurrentSnapshot(), Now, "Metric");

        Assert.Equal("Timing current", model.Status);
        Assert.Equal("Road Atlanta", model.Session?.Track);
        Assert.Equal(10, model.TeamCarIdx);
        var row = Assert.Single(model.Timing);
        Assert.Equal(2, row.ClassPosition);
        Assert.Equal(2.8, row.ClassGapSeconds);
        var local = Assert.IsType<PitWallLocalCar>(model.LocalCar);
        Assert.Equal(10, local.CarIdx);
        Assert.Equal(42, local.FuelLiters);
        Assert.Null(local.MeasuredBurnLitersPerLap);
        Assert.Equal(25, local.RequestedFuelLiters);
        Assert.Equal(2, local.RequestedTires);
    }

    [Theory]
    [InlineData(0x10000000, "none")]
    [InlineData(0x10000000 | 0x00000008, "Yellow")]
    [InlineData(null, null)]
    public void RaceStripDisplaysPublicFlagsAndOmitsStartHidden(int? sessionFlags, string? expected)
    {
        var snapshot = CurrentSnapshot();
        snapshot = snapshot with
        {
            Models = snapshot.Models with
            {
                Session = snapshot.Models.Session with { SessionState = 4, SessionFlags = sessionFlags }
            }
        };

        var model = PitWallViewModel.From(snapshot, Now, "Metric");

        Assert.Equal("racing (4)", model.Session?.Phase);
        Assert.Equal(expected, model.Session?.Flags);
    }

    [Fact]
    public void MovingTheCameraDoesNotChangeTheTeamCarOrTransferLocalStrategy()
    {
        var snapshot = CurrentSnapshot(cameraCar: 21);
        var model = PitWallViewModel.From(snapshot, Now, "Metric");

        Assert.Equal(10, model.TeamCarIdx);
        Assert.Equal(21, model.CameraCarIdx);
        Assert.Single(model.Timing);
        Assert.Null(model.LocalCar);
    }

    [Fact]
    public void StaleDisconnectedAndTransitionFramesNeverExposePriorTelemetry()
    {
        var current = CurrentSnapshot();
        var variants = new[]
        {
            (current with { LastUpdatedAtUtc = Now.AddSeconds(-8) }, "Timing delayed"),
            (current with { IsConnected = false }, "Waiting for iRacing"),
            (current with { HasFrameForCurrentContext = false }, "Waiting for session telemetry"),
            (current with { HasSessionInfoForCurrentCollection = false }, "Waiting for session telemetry")
        };

        foreach (var (snapshot, status) in variants)
        {
            var model = PitWallViewModel.From(snapshot, Now, "Metric");
            Assert.Equal(status, model.Status);
            Assert.Empty(model.Timing);
            Assert.Null(model.Session);
            Assert.Null(model.TeamCarIdx);
            Assert.Null(model.LocalCar);
        }
    }

    private static LiveTelemetrySnapshot CurrentSnapshot(int cameraCar = 10)
    {
        return LiveTelemetrySnapshot.Empty with
        {
            IsConnected = true,
            IsCollecting = true,
            StartedAtUtc = Now.AddMinutes(-35),
            LastUpdatedAtUtc = Now,
            HasFrameForCurrentContext = true,
            HasSessionInfoForCurrentCollection = true,
            Models = LiveRaceModels.Empty with
            {
                Reference = LiveReferenceModel.Empty with { PlayerCarIdx = 10, FocusCarIdx = cameraCar, IsOnTrack = true },
                DriverDirectory = LiveDriverDirectoryModel.Empty with { PlayerCarIdx = 10 },
                Session = LiveSessionModel.Empty with { HasData = true, SessionType = "Race", TrackDisplayName = "Road Atlanta" },
                Timing = LiveTimingModel.Empty with { OverallRows = [TimingRow()] },
                FuelPit = LiveFuelPitModel.Empty with
                {
                    FuelLevelEvidence = LiveSignalEvidence.Reliable("FuelLevel"),
                    Fuel = LiveFuelSnapshot.Unavailable with
                    {
                        HasValidFuel = true,
                        FuelLevelLiters = 42,
                        FuelPerLapLiters = 3.2,
                        MeasuredFuelPerLapAverageLiters = 3.2
                    }
                },
                PitService = LivePitServiceModel.Empty with
                {
                    HasData = true,
                    Request = LivePitServiceRequest.Empty with { Fuel = true, FuelLiters = 25, LeftFrontTire = true, RightFrontTire = true }
                }
            }
        };
    }

    private static LiveTimingRow TimingRow() => new(
        CarIdx: 10, Quality: LiveModelQuality.Reliable, Source: "test",
        IsPlayer: true, IsFocus: true, IsOverallLeader: false, IsClassLeader: false,
        HasTiming: true, HasSpatialProgress: false, CanUseForRadarPlacement: false,
        TimingEvidence: LiveSignalEvidence.Reliable("CarIdxPosition"),
        SpatialEvidence: LiveSignalEvidence.Unavailable("test", "not_applicable"),
        RadarPlacementEvidence: LiveSignalEvidence.Unavailable("test", "not_applicable"),
        GapEvidence: LiveSignalEvidence.Reliable("CarIdxF2Time"),
        DriverName: "Noor Evans", TeamName: null, CarNumber: "46", CarClassName: "GT3", CarClassColorHex: null,
        OverallPosition: 3, ClassPosition: 2, CarClass: 2, LapCompleted: 24, LapDistPct: null,
        ProgressLaps: null, F2TimeSeconds: null, EstimatedTimeSeconds: null, LastLapTimeSeconds: 79.851,
        BestLapTimeSeconds: null, GapSecondsToClassLeader: 2.8, GapLapsToClassLeader: null,
        IntervalSecondsToPreviousClassRow: null, IntervalLapsToPreviousClassRow: null,
        DeltaSecondsToFocus: null, TrackSurface: 3, OnPitRoad: false);
}
