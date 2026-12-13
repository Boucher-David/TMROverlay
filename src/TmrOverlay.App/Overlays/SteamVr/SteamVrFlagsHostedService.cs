using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Performance;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.Overlays.SteamVr;

internal sealed class SteamVrFlagsHostedService(
    LiveTelemetryStore telemetry,
    AppPerformanceState performance,
    SteamVrFlagsSession session,
    ILogger<SteamVrFlagsHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, session.Disabled);
        var activeToken = active.Token;
        using var timer = new PeriodicTimer(SteamVrFlagsState.PollInterval);
        var heartbeat = new byte[1];
        var acknowledgment = new byte[1];
        var lastFailure = 0L;
        Process? worker = null;
        ProcessCpuSampler? cpuSampler = null;
        try
        {
            while (await timer.WaitForNextTickAsync(activeToken).ConfigureAwait(false))
            {
                if (worker?.HasExited == true)
                {
                    var exit = worker.ExitCode;
                    worker.Dispose();
                    worker = null;
                    if (exit != (int)SteamVrWorkerExit.Closed)
                    {
                        LogWorkerFailure(exit, "steamvr-worker", "The SteamVR worker ended unexpectedly.");
                        lastFailure = Stopwatch.GetTimestamp();
                    }
                }

                var now = DateTimeOffset.UtcNow;
                var snapshot = telemetry.Snapshot();
                if (!SteamVrFlagsState.IsDriving(snapshot, now))
                {
                    if (worker is not null)
                    {
                        await CloseWorkerAsync(worker).ConfigureAwait(false);
                        worker = null;
                    }

                    continue;
                }

                if (worker is null)
                {
                    if (lastFailure != 0 && Stopwatch.GetElapsedTime(lastFailure) < RetryDelay)
                    {
                        continue;
                    }

                    try
                    {
                        worker = StartWorker();
                        cpuSampler = new ProcessCpuSampler();
                    }
                    catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                    {
                        LogFailure("steamvr-start", "The SteamVR worker could not start; use the Windows TmrOverlay executable.");
                        lastFailure = Stopwatch.GetTimestamp();
                        continue;
                    }

                    try
                    {
                        // Wait for the runtime before sending a flag, then acquire fresh telemetry.
                        using var startup = CancellationTokenSource.CreateLinkedTokenSource(activeToken);
                        startup.CancelAfter(StartupGrace);
                        await ReadAcknowledgmentAsync(worker, acknowledgment, startup.Token).ConfigureAwait(false);
                        snapshot = telemetry.Snapshot();
                        now = DateTimeOffset.UtcNow;
                    }
                    catch (Exception exception) when (!activeToken.IsCancellationRequested
                        && exception is IOException or InvalidOperationException or OperationCanceledException)
                    {
                        var exit = await CloseWorkerAsync(worker).ConfigureAwait(false);
                        worker = null;
                        LogWorkerFailure(exit, "steamvr-start", "SteamVR did not initialize the flag panel.");
                        lastFailure = Stopwatch.GetTimestamp();
                        continue;
                    }
                }

                heartbeat[0] = SteamVrFlagsState.Project(snapshot, now);
                try
                {
                    await SendHeartbeatAsync(worker, heartbeat, acknowledgment, activeToken).ConfigureAwait(false);
                    if (cpuSampler?.TrySample(worker) is { } sample)
                    {
                        performance.RecordOverlayProcessCpu("flags", "steamvr", sample);
                    }
                }
                catch (Exception exception) when (!activeToken.IsCancellationRequested
                    && exception is IOException or InvalidOperationException or OperationCanceledException)
                {
                    var exit = await CloseWorkerAsync(worker).ConfigureAwait(false);
                    worker = null;
                    LogWorkerFailure(exit, "steamvr-worker", "The SteamVR worker stopped receiving telemetry.");
                    lastFailure = Stopwatch.GetTimestamp();
                }
            }
        }
        catch (OperationCanceledException) when (activeToken.IsCancellationRequested)
        {
            // The tray disabled the pilot or the app requested shutdown.
        }
        finally
        {
            if (worker is not null)
            {
                await CloseWorkerAsync(worker).ConfigureAwait(false);
            }
        }
    }

    private async Task SendHeartbeatAsync(Process worker, byte[] heartbeat, byte[] acknowledgment, CancellationToken stoppingToken)
    {
        var started = Stopwatch.GetTimestamp();
        var succeeded = false;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            deadline.CancelAfter(SteamVrFlagsState.HeartbeatTimeout);
            var pipe = worker.StandardInput.BaseStream;
            await pipe.WriteAsync(heartbeat, deadline.Token).AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
            await pipe.FlushAsync(deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            await ReadAcknowledgmentAsync(worker, acknowledgment, deadline.Token).ConfigureAwait(false);
            succeeded = true;
        }
        finally
        {
            performance.RecordOperation("overlay.flags.steamvr.heartbeat", started, succeeded);
        }
    }

    private static async Task ReadAcknowledgmentAsync(Process worker, byte[] buffer, CancellationToken cancellationToken)
    {
        var read = await worker.StandardOutput.BaseStream.ReadAsync(buffer, cancellationToken)
            .AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (read != 1 || buffer[0] != SteamVrFlagsWorker.Acknowledgment)
        {
            throw new IOException("No acknowledgment from the SteamVR worker.");
        }
    }

    private static Process StartWorker()
    {
        var startInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "TMROverlay.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        startInfo.Environment.Remove("VR_OVERRIDE");
        startInfo.Environment.Remove("VR_PATHREG_OVERRIDE");
        startInfo.ArgumentList.Add(SteamVrFlagsWorker.Argument);
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Process launch returned no worker.");
    }

    private static async Task<int?> CloseWorkerAsync(Process worker)
    {
        using (worker)
        {
            try
            {
                // Close the binary stream directly: disposing a StreamWriter can prepend a BOM.
                worker.StandardInput.BaseStream.Dispose();
                using var deadline = new CancellationTokenSource(ShutdownGrace);
                await worker.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                return worker.ExitCode;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
            {
                try
                {
                    if (!worker.HasExited)
                    {
                        worker.Kill();
                    }
                }
                catch (Exception killFailure) when (killFailure is Win32Exception or InvalidOperationException)
                {
                    // The runtime destroys overlays when their process disappears.
                }

                return null;
            }
        }
    }

    private void LogFailure(string stage, string reason) =>
        logger.LogError("Overlay {OverlayId} {Stage}: {Reason}", "flags", stage, reason);

    private void LogWorkerFailure(int? exit, string fallbackStage, string fallbackReason)
    {
        var (stage, reason) = (SteamVrWorkerExit?)exit switch
        {
            SteamVrWorkerExit.RuntimeNotRunning => ("steamvr-runtime-not-running", "Start SteamVR and connect the headset before driving."),
            SteamVrWorkerExit.ClientUnavailable => ("steamvr-client-unavailable", "SteamVR's registered x64 OpenVR client was unavailable."),
            SteamVrWorkerExit.HeadsetUnavailable => ("steamvr-headset-unavailable", "SteamVR could not find a headset."),
            SteamVrWorkerExit.IncompatibleRuntime => ("steamvr-incompatible-runtime", "The installed SteamVR runtime did not initialize the required OpenVR interfaces."),
            SteamVrWorkerExit.OverlayFailure => ("steamvr-overlay", "SteamVR could not display the flag panel."),
            SteamVrWorkerExit.PipeFailure => ("steamvr-pipe", "The SteamVR worker's telemetry pipe closed unexpectedly."),
            _ => (fallbackStage, fallbackReason),
        };
        LogFailure(stage, reason);
    }
}
