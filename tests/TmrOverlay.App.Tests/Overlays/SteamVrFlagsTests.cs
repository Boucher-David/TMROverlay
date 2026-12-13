using TmrOverlay.App.Overlays.Flags;
using TmrOverlay.App.Overlays.SteamVr;
using TmrOverlay.Core.History;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.Overlays;

public sealed class SteamVrFlagsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private const int GreenFlag = 0x04;
    private const int YellowFlag = 0x08;
    private const int RedFlag = 0x10;

    [Theory]
    [InlineData("Race", RedFlag | YellowFlag, nameof(FlagDisplayKind.Red))]
    [InlineData("Race", YellowFlag, nameof(FlagDisplayKind.Yellow))]
    [InlineData("Qualify", YellowFlag, null)]
    [InlineData("Race", GreenFlag, null)]
    public void ProjectionUsesExistingFlagPriorityAndSessionRules(string sessionType, int flags, string? expected)
    {
        var request = SteamVrFlagsState.Project(DrivingSnapshot(sessionType, flags), Now);
        var shown = SteamVrFlagsState.ToVisibleFlag(request, TimeSpan.Zero, drivingScene: true);

        Assert.Equal(expected, shown?.ToString());
    }

    [Fact]
    public void ProjectionRequiresRecentLocalDrivingAndACurrentFrame()
    {
        var ready = DrivingSnapshot("Race", YellowFlag);
        var sample = Assert.IsType<HistoricalTelemetrySample>(ready.LatestSample);
        Assert.True(SteamVrFlagsState.IsDriving(ready, Now));

        LiveTelemetrySnapshot[] unavailable =
        [
            ready with { IsConnected = false },
            ready with { IsCollecting = false },
            ready with { HasFrameForCurrentContext = false },
            ready with { LastUpdatedAtUtc = Now.AddSeconds(-1) },
            ready with { LastUpdatedAtUtc = Now.AddSeconds(1) },
            ready with { LatestSample = sample with { IsReplayPlaying = true } },
            ready with { LatestSample = sample with { IsInGarage = true } },
            ready with { LatestSample = sample with { IsOnTrack = false } },
            ready with { LatestSample = sample with { FocusCarIdx = 11 } },
            ready with { LatestSample = sample with { PlayerCarIdx = null } },
        ];

        Assert.All(unavailable, snapshot => Assert.Equal((byte)0, SteamVrFlagsState.Project(snapshot, Now)));
    }

    [Fact]
    public void RendererRejectsStaleMalformedAndOutOfSceneRequests()
    {
        var yellow = (byte)((int)FlagDisplayKind.Yellow + 1);
        var ttl = SteamVrFlagsState.HeartbeatTimeout;

        Assert.Equal(FlagDisplayKind.Yellow, SteamVrFlagsState.ToVisibleFlag(yellow, ttl - TimeSpan.FromTicks(1), drivingScene: true));
        Assert.Null(SteamVrFlagsState.ToVisibleFlag(yellow, ttl, drivingScene: true));
        Assert.Null(SteamVrFlagsState.ToVisibleFlag(yellow, TimeSpan.Zero, drivingScene: false));
        Assert.Null(SteamVrFlagsState.ToVisibleFlag(byte.MaxValue, TimeSpan.Zero, drivingScene: true));
    }

    [Fact]
    public async Task WorkerAcknowledgesEveryUpdateAndHidesOnSceneLossAndPipeEof()
    {
        var yellow = (byte)((int)FlagDisplayKind.Yellow + 1);
        using var input = new MemoryStream([yellow, yellow, yellow, 0, yellow]);
        using var output = new MemoryStream();
        var scenes = new Queue<bool>([true, true, false, true]);
        var draws = new List<string>();

        await SteamVrFlagsWorker.RunSessionAsync(input, output,
            scenes.Dequeue, flag => draws.Add(flag.ToString()), () => draws.Add("hide"));

        Assert.Equal(new[] { "Yellow", "hide", "Yellow", "hide" }, draws);
        Assert.Equal(Enumerable.Repeat(SteamVrFlagsWorker.Acknowledgment, 6), output.ToArray());
        Assert.Empty(scenes);
    }

    [Fact]
    public void DisablingTheOptedInSessionCancelsTheWorkerLifetime()
    {
        using var session = new SteamVrFlagsSession(enabled: true);
        using var worker = CancellationTokenSource.CreateLinkedTokenSource(session.Disabled, CancellationToken.None);

        Assert.True(session.IsEnabled);
        Assert.False(worker.IsCancellationRequested);

        session.Disable();
        session.Disable();

        Assert.False(session.IsEnabled);
        Assert.True(worker.IsCancellationRequested);
        using var optedOut = new SteamVrFlagsSession(enabled: false);
        Assert.False(optedOut.IsEnabled);
        Assert.True(optedOut.Disabled.IsCancellationRequested);
    }

    [Fact]
    public void WorkerImageWritesRgbaAndReusesItsBufferAcrossFlags()
    {
        using var image = new SteamVrFlagImage();

        var yellow = image.Draw(FlagDisplayKind.Yellow);
        Assert.Equal(SteamVrFlagImage.Width * SteamVrFlagImage.Height * 4, yellow.Length);
        Assert.Equal(new byte[] { 255, 215, 0, 255 }, yellow[..4]);
        // GDI+ can round a translucent color channel by one during alpha conversion.
        Assert.InRange(yellow[^4], (byte)16, (byte)18);
        Assert.InRange(yellow[^3], (byte)18, (byte)20);
        Assert.InRange(yellow[^2], (byte)24, (byte)26);
        Assert.Equal((byte)235, yellow[^1]);

        var blue = image.Draw(FlagDisplayKind.Blue);
        Assert.Same(yellow, blue);
        Assert.Equal(new byte[] { 0, 191, 255, 255 }, blue[..4]);
    }

    private static LiveTelemetrySnapshot DrivingSnapshot(string sessionType, int sessionFlags) =>
        LiveTelemetrySnapshot.Empty with
        {
            IsConnected = true,
            IsCollecting = true,
            HasFrameForCurrentContext = true,
            LastUpdatedAtUtc = Now,
            LatestSample = new HistoricalTelemetrySample(
                CapturedAtUtc: Now,
                SessionTime: 10,
                SessionTick: 1,
                SessionInfoUpdate: 1,
                IsOnTrack: true,
                IsInGarage: false,
                OnPitRoad: false,
                PitstopActive: false,
                PlayerCarInPitStall: false,
                FuelLevelLiters: 25,
                FuelLevelPercent: 0.25,
                FuelUsePerHourKg: 0,
                SpeedMetersPerSecond: 40,
                Lap: 1,
                LapCompleted: 0,
                LapDistPct: 0.2,
                LapLastLapTimeSeconds: null,
                LapBestLapTimeSeconds: null,
                AirTempC: 21,
                TrackTempCrewC: 25,
                TrackWetness: 1,
                WeatherDeclaredWet: false,
                PlayerTireCompound: 0,
                PlayerCarIdx: 10,
                FocusCarIdx: 10),
            Models = LiveRaceModels.Empty with
            {
                Session = LiveSessionModel.Empty with
                {
                    HasData = true,
                    SessionState = 4,
                    SessionType = sessionType,
                    SessionFlags = sessionFlags,
                },
            },
        };
}
