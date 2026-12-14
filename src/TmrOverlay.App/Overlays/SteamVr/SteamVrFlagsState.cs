using TmrOverlay.App.Overlays.Flags;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.SteamVr;

internal static class SteamVrFlagsState
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan TelemetryTimeout = TimeSpan.FromSeconds(1);

    public static bool IsDriving(LiveTelemetrySnapshot snapshot, DateTimeOffset now) =>
        snapshot.IsConnected
        && snapshot.IsCollecting
        && snapshot.HasFrameForCurrentContext
        && snapshot.LastUpdatedAtUtc is { } updatedAt
        && now >= updatedAt
        && now - updatedAt < TelemetryTimeout
        && snapshot.LatestSample is { IsReplayPlaying: not true } sample
        && LiveLocalRadarContext.CanUse(sample);

    public static byte Project(LiveTelemetrySnapshot snapshot, DateTimeOffset now)
    {
        if (!IsDriving(snapshot, now))
        {
            return 0;
        }

        var display = FlagsOverlayViewModel.ForDisplay(snapshot, now);
        var flag = display.Flags.FirstOrDefault(flag => flag.Kind != FlagDisplayKind.Green);
        return flag is null ? (byte)0 : (byte)((int)flag.Kind + 1);
    }

    public static FlagDisplayKind? ToVisibleFlag(byte requested, TimeSpan heartbeatAge, bool drivingScene)
    {
        var flag = (FlagDisplayKind)(requested - 1);
        return drivingScene && heartbeatAge < HeartbeatTimeout
            && requested != 0 && flag != FlagDisplayKind.Green && Enum.IsDefined(flag)
            ? flag
            : null;
    }
}
