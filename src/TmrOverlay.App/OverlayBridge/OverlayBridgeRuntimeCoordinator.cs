using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TmrOverlay.App.Telemetry;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.OverlayBridge;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;

namespace TmrOverlay.App.OverlayBridge;

/// <summary>
/// Read-only application seam for the receiver's complete Active Team Car Fuel capability.
/// It exposes a source-neutral projection, never remote telemetry or an overlaid live snapshot.
/// </summary>
internal interface IOverlayBridgeFuelInputSource
{
    FuelTeamCarInputProjectionResult ObserveFuelInput(DateTimeOffset observedAtUtc);

    /// <summary>
    /// Signals that a native renderer must re-evaluate Fuel even when its local live sequence
    /// has not changed.  This is intentionally only a freshness/cache hint: it exposes neither
    /// remote facts nor a way to combine them with local telemetry.
    /// </summary>
    bool RequiresFuelRefresh { get; }
}

internal sealed class OverlayBridgeUnavailableFuelInputSource : IOverlayBridgeFuelInputSource
{
    public static OverlayBridgeUnavailableFuelInputSource Instance { get; } = new();

    private OverlayBridgeUnavailableFuelInputSource()
    {
    }

    public FuelTeamCarInputProjectionResult ObserveFuelInput(DateTimeOffset observedAtUtc)
    {
        if (observedAtUtc == default)
        {
            throw new ArgumentOutOfRangeException(nameof(observedAtUtc), "An observation timestamp is required.");
        }

        return FuelTeamCarInputProjectionResult.Unavailable(
            FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
    }

    public bool RequiresFuelRefresh => false;
}

/// <summary>
/// Future protected-circuit code owns framing and encryption. This application host receives
/// only a publication which Core has already made eligible to leave the publisher.
/// </summary>
internal interface IOverlayBridgePublicationSink
{
    ValueTask PublishAsync(
        OverlayBridgeSectorPublication publication,
        CancellationToken cancellationToken);
}

/// <summary>
/// The iRacing/provider-specific in-car detector is intentionally outside Core's publication
/// projector. A future authenticated control-plane host must supply this evidence; the runtime
/// does not infer it from a renderer, raw sample, history, or an arbitrary car selection.
/// </summary>
internal interface IOverlayBridgePublisherEligibilitySource
{
    OverlayBridgePublisherSourceEligibility ObserveEligibility(
        LiveTelemetrySnapshot snapshot,
        DateTimeOffset observedAtUtc);
}

/// <summary>
/// App-runtime coordinator for an explicitly attached, authenticated Bridge session. It opens no
/// socket or listener. Until a future remote host attaches authenticated publisher/receiver
/// material, it performs no publication and exposes no remote Fuel input.
/// </summary>
internal sealed class OverlayBridgeRuntimeCoordinator : IHostedService, IDisposable, IOverlayBridgeFuelInputSource
{
    private static readonly TimeSpan PublisherObservationInterval = TimeSpan.FromMilliseconds(250);

    private readonly object _sync = new();
    // Publish only from the app-owned store. The user-facing ILiveTelemetrySource is wrapped by
    // SessionPreviewLiveTelemetrySource, so accepting that interface here would leave a race
    // where a settings preview becomes active between a preview guard and Snapshot().
    private readonly LiveTelemetryStore _liveTelemetryStore;
    private readonly ILogger<OverlayBridgeRuntimeCoordinator> _logger;
    private readonly OverlayBridgeLivePublisherCoordinator _publisherCoordinator = new();
    private readonly SemaphoreSlim _publisherObservationGate = new(1, 1);
    private FuelTeamCarInputProjectionResult _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
        FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
    private PublisherAttachment? _publisherAttachment;
    private OverlayBridgeRuntimeReceiverIngressHandle? _receiverIngress;
    private System.Threading.Timer? _publisherTimer;
    private bool _started;
    private bool _stopped;
    private bool _disposed;
    private int _publisherObservationInProgress;

    public OverlayBridgeRuntimeCoordinator(
        LiveTelemetryStore liveTelemetryStore,
        ILogger<OverlayBridgeRuntimeCoordinator> logger)
    {
        _liveTelemetryStore = liveTelemetryStore ?? throw new ArgumentNullException(nameof(liveTelemetryStore));
        _logger = logger;
    }

    /// <summary>
    /// Attaches one already authenticated publisher lease to a future protected-circuit writer.
    /// The caller is responsible for durable policy/revocation checks, circuit admission, and TLS
    /// before this point. This method deliberately accepts no endpoint, URI, certificate, or
    /// socket argument.
    /// </summary>
    public void AttachAuthenticatedPublisher(
        OverlayBridgeLivePublisherControlContext controlContext,
        IOverlayBridgePublisherEligibilitySource eligibilitySource,
        IOverlayBridgePublicationSink publicationSink)
    {
        ArgumentNullException.ThrowIfNull(controlContext);
        ArgumentNullException.ThrowIfNull(eligibilitySource);
        ArgumentNullException.ThrowIfNull(publicationSink);

        lock (_sync)
        {
            ThrowIfStoppedOrDisposed();
            _publisherAttachment?.Cancel();
            _publisherAttachment = new PublisherAttachment(controlContext, eligibilitySource, publicationSink);
            StartPublisherTimerIfNeeded();
        }
    }

    /// <summary>
    /// Clears the local publication attachment. This is a local safety action; a future remote
    /// control plane still has to close/revoke the corresponding circuit independently.
    /// </summary>
    public void DetachPublisher()
    {
        lock (_sync)
        {
            _publisherAttachment?.Cancel();
            _publisherAttachment = null;
            StopPublisherTimer();
        }
    }

    /// <summary>
    /// Binds the existing authenticated receiver ingress to this application runtime. The handle
    /// delegates only to that ingress; it never turns a stream into TLS or opens a connection.
    /// A new handle clears the prior Fuel candidate so another circuit cannot inherit it.
    /// </summary>
    public OverlayBridgeRuntimeReceiverIngressHandle AttachAuthenticatedReceiverIngress(
        OverlayBridgeAuthenticatedReceiverIngress ingress)
    {
        ArgumentNullException.ThrowIfNull(ingress);

        lock (_sync)
        {
            ThrowIfStoppedOrDisposed();
            _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
                FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
            var handle = new OverlayBridgeRuntimeReceiverIngressHandle(this, ingress);
            _receiverIngress = handle;
            return handle;
        }
    }

    /// <summary>
    /// Reads the latest receiver-composed Fuel projection. The input will be revalidated by
    /// <see cref="FuelStrategyCalculator.FromSelectedSource"/> against the caller's current
    /// time, so retaining this value never extends its calculation freshness window.
    /// </summary>
    public FuelTeamCarInputProjectionResult ObserveFuelInput(DateTimeOffset observedAtUtc)
    {
        if (observedAtUtc == default)
        {
            throw new ArgumentOutOfRangeException(nameof(observedAtUtc), "An observation timestamp is required.");
        }

        // A receiver may become the in-car client without receiving another remote frame. Apply
        // the same Core source boundary on every Fuel observation so cached retained Bridge
        // facts cannot remain authoritative during that transition.
        OverlayBridgeRuntimeReceiverIngressHandle? receiver;
        lock (_sync)
        {
            receiver = _receiverIngress;
        }

        if (receiver is not null)
        {
            try
            {
                var local = LiveLocalStrategyContext.ForFuelCalculator(_liveTelemetryStore.Snapshot(), observedAtUtc);
                receiver.ApplyLocalDirectPrecedence(local.IsAvailable);
            }
            catch (ObjectDisposedException)
            {
                // A concurrent circuit replacement owns the state now. Its next observation will
                // apply the correct local boundary before Fuel can consume a remote projection.
            }
        }

        lock (_sync)
        {
            if (_fuelInput.Input is not { } input
                || input.Receipt is not { } receipt
                || receipt.LastAcceptedReceiptAtUtc == default
                || receipt.CurrentMaximumAge < TimeSpan.Zero
                || observedAtUtc < receipt.LastAcceptedReceiptAtUtc
                || observedAtUtc - receipt.LastAcceptedReceiptAtUtc > receipt.CurrentMaximumAge)
            {
                if (_fuelInput.IsAvailable)
                {
                    _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
                        FuelTeamCarInputUnavailableReason.NotUsableForCalculation);
                }

                return _fuelInput;
            }

            return _fuelInput;
        }
    }

    public bool RequiresFuelRefresh
    {
        get
        {
            lock (_sync)
            {
                // The actual currentness check is performed by ObserveFuelInput and Core's
                // source selector. This flag merely prevents legacy native UI sequence caching
                // from skipping that check while a retained remote candidate exists.
                return _fuelInput.IsAvailable;
            }
        }
    }

    /// <summary>
    /// Test and future-host hook that runs the same normalized snapshot path as the hosted timer.
    /// It does nothing until <see cref="AttachAuthenticatedPublisher"/> has supplied all three
    /// authenticated/control dependencies.
    /// </summary>
    public async Task ObservePublisherOnceAsync(CancellationToken cancellationToken = default)
    {
        await _publisherObservationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PublisherAttachment? attachment;
            lock (_sync)
            {
                attachment = _publisherAttachment;
            }

            if (attachment is null)
            {
                return;
            }

            var observedAtUtc = DateTimeOffset.UtcNow;
            LiveTelemetrySnapshot snapshot;
            try
            {
                // The publisher sees the app-owned normalized source only. It does not reach into
                // irsdkSharp, capture files, session history, renderer models, or settings.
                snapshot = _liveTelemetryStore.Snapshot();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Overlay Bridge publisher could not read the normalized live snapshot.");
                return;
            }

            OverlayBridgeLivePublisherResult publicationResult;
            try
            {
                publicationResult = _publisherCoordinator.Observe(
                    attachment.ControlContext,
                    snapshot,
                    attachment.EligibilitySource.ObserveEligibility(snapshot, observedAtUtc),
                    observedAtUtc);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Overlay Bridge publisher observation was rejected before a protected circuit write.");
                return;
            }

            if (!publicationResult.IsPublished || publicationResult.Publication is not { } publication)
            {
                return;
            }

            lock (_sync)
            {
                if (!ReferenceEquals(_publisherAttachment, attachment)
                    || attachment.IsCancellationRequested)
                {
                    return;
                }
            }

            try
            {
                using var publishCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    attachment.CancellationToken);
                await attachment.PublicationSink.PublishAsync(publication, publishCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (attachment.IsCancellationRequested)
            {
                // A local detach/replacement has made this publication stale before it crossed
                // the protected-circuit boundary.
            }
            catch (Exception exception)
            {
                // A protected-circuit failure cannot make receiver facts more authoritative, nor can
                // it cause the coordinator to synthesize timer publications.
                _logger.LogWarning(exception, "Overlay Bridge publisher could not write a protected publication.");
            }
        }
        finally
        {
            _publisherObservationGate.Release();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            ThrowIfStoppedOrDisposed();
            _started = true;
            StartPublisherTimerIfNeeded();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        OverlayBridgeRuntimeReceiverIngressHandle? receiver;
        lock (_sync)
        {
            if (_stopped)
            {
                return Task.CompletedTask;
            }

            _started = false;
            _stopped = true;
            _publisherAttachment?.Cancel();
            _publisherAttachment = null;
            receiver = _receiverIngress;
            _receiverIngress = null;
            _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
                FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
            StopPublisherTimer();
        }

        // Do not merely drop the app reference. A blocked receiver read owns a protected
        // transport and must be cancelled before host shutdown can leave the circuit behind.
        receiver?.Dispose();

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        OverlayBridgeRuntimeReceiverIngressHandle? receiver;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopped = true;
            _started = false;
            _publisherAttachment?.Cancel();
            _publisherAttachment = null;
            receiver = _receiverIngress;
            _receiverIngress = null;
            _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
                FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
            StopPublisherTimer();
        }

        receiver?.Dispose();

    }

    internal void RecordReceiverIngressResult(
        OverlayBridgeRuntimeReceiverIngressHandle handle,
        OverlayBridgeReceiverIngressFrameResult result)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(result);

        lock (_sync)
        {
            if (!ReferenceEquals(_receiverIngress, handle))
            {
                return;
            }

            // The ingress pipeline has already composed freshness, terminal states, and direct
            // local precedence. Store only its source-neutral Fuel projection—not retained facts
            // and never a reconstructed LiveTelemetrySnapshot.
            _fuelInput = result.Pipeline.FuelInput;
        }
    }

    internal void DetachReceiverIngress(OverlayBridgeRuntimeReceiverIngressHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        lock (_sync)
        {
            if (!ReferenceEquals(_receiverIngress, handle))
            {
                return;
            }

            _receiverIngress = null;
            _fuelInput = FuelTeamCarInputProjectionResult.Unavailable(
                FuelTeamCarInputUnavailableReason.NoAcceptedCapability);
        }
    }

    private void StartPublisherTimerIfNeeded()
    {
        if (!_started || _publisherAttachment is null || _publisherTimer is not null)
        {
            return;
        }

        _publisherTimer = new System.Threading.Timer(
            static state => ((OverlayBridgeRuntimeCoordinator)state!).QueuePublisherObservation(),
            this,
            dueTime: TimeSpan.Zero,
            period: PublisherObservationInterval);
    }

    private void ThrowIfStoppedOrDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(OverlayBridgeRuntimeCoordinator));
        }

        if (_stopped)
        {
            throw new InvalidOperationException("The Overlay Bridge runtime has stopped and cannot accept a new circuit.");
        }
    }

    private void StopPublisherTimer()
    {
        _publisherTimer?.Dispose();
        _publisherTimer = null;
    }

    private void QueuePublisherObservation()
    {
        if (Interlocked.Exchange(ref _publisherObservationInProgress, 1) != 0)
        {
            return;
        }

        _ = ObservePublisherFromTimerAsync();
    }

    private async Task ObservePublisherFromTimerAsync()
    {
        try
        {
            await ObservePublisherOnceAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Overlay Bridge publisher timer observation failed.");
        }
        finally
        {
            Volatile.Write(ref _publisherObservationInProgress, 0);
        }
    }

    private sealed class PublisherAttachment
    {
        private readonly CancellationTokenSource _cancellation = new();

        public PublisherAttachment(
            OverlayBridgeLivePublisherControlContext controlContext,
            IOverlayBridgePublisherEligibilitySource eligibilitySource,
            IOverlayBridgePublicationSink publicationSink)
        {
            ControlContext = controlContext;
            EligibilitySource = eligibilitySource;
            PublicationSink = publicationSink;
        }

        public OverlayBridgeLivePublisherControlContext ControlContext { get; }

        public IOverlayBridgePublisherEligibilitySource EligibilitySource { get; }

        public IOverlayBridgePublicationSink PublicationSink { get; }

        public CancellationToken CancellationToken => _cancellation.Token;

        public bool IsCancellationRequested => _cancellation.IsCancellationRequested;

        public void Cancel() => _cancellation.Cancel();
    }
}

/// <summary>
/// A transport-neutral facade around Core's authenticated receiver ingress. A future WSS/mTLS
/// host may supply its already protected stream here; this type owns no socket, URI, certificate,
/// listener, or connection retry logic.
/// </summary>
internal sealed class OverlayBridgeRuntimeReceiverIngressHandle : IDisposable
{
    private readonly OverlayBridgeRuntimeCoordinator _owner;
    private readonly OverlayBridgeAuthenticatedReceiverIngress _ingress;
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private int _disposed;

    internal OverlayBridgeRuntimeReceiverIngressHandle(
        OverlayBridgeRuntimeCoordinator owner,
        OverlayBridgeAuthenticatedReceiverIngress ingress)
    {
        _owner = owner;
        _ingress = ingress;
    }

    public async Task<OverlayBridgeReceiverIngressHandshakeResult> EstablishAsync(
        Stream protectedCircuit,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCancellation.Token);
        return await _ingress.EstablishAsync(protectedCircuit, linkedCancellation.Token).ConfigureAwait(false);
    }

    public async Task<OverlayBridgeReceiverIngressFrameResult> ReadNextAsync(
        Stream protectedCircuit,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetimeCancellation.Token);
        await _readGate.WaitAsync(linkedCancellation.Token).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var result = await _ingress.ReadNextAsync(protectedCircuit, linkedCancellation.Token).ConfigureAwait(false);
            _owner.RecordReceiverIngressResult(this, result);
            return result;
        }
        finally
        {
            _readGate.Release();
        }
    }

    public OverlayBridgeReceiverIngressFrameResult ApplyLocalDirectPrecedence(bool hasFreshDirectInCarTelemetry)
    {
        ThrowIfDisposed();
        var result = _ingress.ApplyLocalDirectPrecedence(hasFreshDirectInCarTelemetry);
        _owner.RecordReceiverIngressResult(this, result);
        return result;
    }

    public OverlayBridgeReceiverIngressFrameResult InvalidateFromAuthenticatedLifecycle(
        OverlayBridgeReceiverTerminalReason reason)
    {
        ThrowIfDisposed();
        var result = _ingress.InvalidateFromAuthenticatedLifecycle(reason);
        _owner.RecordReceiverIngressResult(this, result);
        return result;
    }

    /// <summary>
    /// Applies a ticket-bound lifecycle signal from the authenticated control plane. A caller
    /// cannot target another ingress because Core verifies the admission id, circuit, room
    /// instance, policy hash, and epoch before it closes this receiver.
    /// </summary>
    public OverlayBridgeReceiverIngressFrameResult ApplyVerifiedAdmissionLifecycle(
        OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal signal)
    {
        ThrowIfDisposed();
        var result = _ingress.ApplyVerifiedAdmissionLifecycle(signal);
        _owner.RecordReceiverIngressResult(this, result);
        return result;
    }

    /// <summary>
    /// Re-evaluates ticket expiry and retained-fact freshness without reading a frame. Remote
    /// hosts call this on their receiver lifecycle clock, including while the publisher is idle.
    /// </summary>
    public OverlayBridgeReceiverIngressFrameResult Observe()
    {
        ThrowIfDisposed();
        var result = _ingress.Observe();
        _owner.RecordReceiverIngressResult(this, result);
        return result;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _lifetimeCancellation.Cancel();
            _owner.DetachReceiverIngress(this);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }
}
