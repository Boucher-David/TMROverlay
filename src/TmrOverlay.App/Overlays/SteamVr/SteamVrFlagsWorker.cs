using System.Diagnostics;
using TmrOverlay.App.Overlays.Flags;

namespace TmrOverlay.App.Overlays.SteamVr;

internal enum SteamVrWorkerExit
{
    Closed = 0,
    RuntimeNotRunning = 10,
    ClientUnavailable,
    HeadsetUnavailable,
    IncompatibleRuntime,
    OverlayFailure,
    PipeFailure,
}

internal static class SteamVrFlagsWorker
{
    public const string Argument = "--steamvr-flags-worker";
    public const byte Acknowledgment = 1;

    public static async Task<SteamVrWorkerExit> RunAsync()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected)
        {
            return SteamVrWorkerExit.Closed;
        }

        try
        {
            using var surface = SteamVrOpenVrOverlay.Open();
            using var image = new SteamVrFlagImage();
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            await RunSessionAsync(input, output, surface.IsIRacingInHeadset,
                flag => surface.Show(image.Draw(flag)), surface.Hide).ConfigureAwait(false);
            return SteamVrWorkerExit.Closed;
        }
        catch (SteamVrWorkerException exception)
        {
            return exception.Exit;
        }
        catch (IOException)
        {
            return SteamVrWorkerExit.PipeFailure;
        }
        catch (Exception)
        {
            // Report a fixed code to the parent rather than sending process paths or native errors.
            return SteamVrWorkerExit.OverlayFailure;
        }
    }

    internal static async Task RunSessionAsync(
        Stream input,
        Stream output,
        Func<bool> isDrivingScene,
        Action<FlagDisplayKind> show,
        Action hide)
    {
        var message = new byte[1];
        byte[] acknowledgment = [Acknowledgment];
        byte requested = 0;
        FlagDisplayKind? visible = null;
        long? lastReceived = null;
        await output.WriteAsync(acknowledgment).ConfigureAwait(false);
        await output.FlushAsync().ConfigureAwait(false);
        var read = input.ReadAsync(message).AsTask();
        try
        {
            while (true)
            {
                var completed = await Task.WhenAny(read, Task.Delay(SteamVrFlagsState.PollInterval)).ConfigureAwait(false);
                var receivedHeartbeat = completed == read;
                if (receivedHeartbeat)
                {
                    if (await read.ConfigureAwait(false) == 0)
                    {
                        return;
                    }

                    requested = message[0];
                    lastReceived = Stopwatch.GetTimestamp();
                }

                var age = lastReceived is { } timestamp ? Stopwatch.GetElapsedTime(timestamp) : TimeSpan.MaxValue;
                var drivingScene = requested != 0 && age < SteamVrFlagsState.HeartbeatTimeout && isDrivingScene();
                var next = SteamVrFlagsState.ToVisibleFlag(requested, age, drivingScene);
                if (next != visible)
                {
                    if (next is { } flag)
                    {
                        show(flag);
                    }
                    else
                    {
                        hide();
                    }

                    visible = next;
                }

                if (receivedHeartbeat)
                {
                    await output.WriteAsync(acknowledgment).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                    read = input.ReadAsync(message).AsTask();
                }
            }
        }
        finally
        {
            if (visible is not null)
            {
                hide();
            }
        }
    }
}

internal sealed class SteamVrWorkerException(SteamVrWorkerExit exit) : Exception
{
    public SteamVrWorkerExit Exit { get; } = exit;
}
