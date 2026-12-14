namespace TmrOverlay.Core.OverlayBridge.Relay;

/// <summary>
/// The two endpoint roles that a ticket-derived opaque relay circuit can bind. These roles are
/// supplied by the authenticated admission/Hello boundary; no protected-frame contents are used
/// to infer a sender or receiver.
/// </summary>
internal enum OverlayBridgeRelayDuplexEndpointRole
{
    Publisher = 0,
    Viewer = 1
}

/// <summary>
/// An exact endpoint witness for one ticket-derived circuit. A future relay host must retain the
/// witness it created after mTLS and Hello verification; callers cannot select a direction with
/// an arbitrary device identifier or circuit id.
/// </summary>
internal sealed record OverlayBridgeRelayDuplexEndpointBinding
{
    public OverlayBridgeRelayDuplexEndpointBinding(
        Guid circuitId,
        OverlayBridgeRelayDuplexEndpointRole endpointRole,
        string deviceKeyId)
    {
        if (circuitId == Guid.Empty)
        {
            throw new ArgumentException("A circuit identifier is required.", nameof(circuitId));
        }

        if (endpointRole is not (OverlayBridgeRelayDuplexEndpointRole.Publisher
            or OverlayBridgeRelayDuplexEndpointRole.Viewer))
        {
            throw new ArgumentOutOfRangeException(nameof(endpointRole));
        }

        if (string.IsNullOrWhiteSpace(deviceKeyId)
            || deviceKeyId.Length > OverlayBridgeFactContracts.MaxOpaqueIdentifierLength)
        {
            throw new ArgumentException(
                "Endpoint device identifiers must be non-empty opaque identifiers.",
                nameof(deviceKeyId));
        }

        CircuitId = circuitId;
        EndpointRole = endpointRole;
        DeviceKeyId = deviceKeyId;
    }

    public Guid CircuitId { get; }

    public OverlayBridgeRelayDuplexEndpointRole EndpointRole { get; }

    public string DeviceKeyId { get; }
}

/// <summary>One of the two independently bounded, payload-blind directions in a circuit.</summary>
internal enum OverlayBridgeRelayDuplexDirection
{
    PublisherToViewer = 0,
    ViewerToPublisher = 1
}

/// <summary>
/// Independent queue limits for each direction. Exhausting one direction closes this circuit and
/// discards both directions so a stalled or malicious endpoint cannot retain protected bytes.
/// </summary>
internal sealed record OverlayBridgeRelayDuplexQueueLimits
{
    public OverlayBridgeRelayDuplexQueueLimits(
        OverlayBridgeRelayQueueLimits publisherToViewer,
        OverlayBridgeRelayQueueLimits viewerToPublisher)
    {
        PublisherToViewer = publisherToViewer ?? throw new ArgumentNullException(nameof(publisherToViewer));
        ViewerToPublisher = viewerToPublisher ?? throw new ArgumentNullException(nameof(viewerToPublisher));
    }

    public OverlayBridgeRelayQueueLimits PublisherToViewer { get; }

    public OverlayBridgeRelayQueueLimits ViewerToPublisher { get; }
}

/// <summary>
/// Ticket/binding identity retained by a duplex relay without retaining a signed ticket or any
/// protected facts. The non-empty admission id prevents legacy local-only bindings from being
/// accidentally presented to a remote relay host.
/// </summary>
internal sealed record OverlayBridgeRelayDuplexCircuitIdentity(
    Guid AdmissionId,
    Guid CircuitId,
    string RoomId,
    string RoomInstanceId,
    long OwnerPolicyEpoch);

internal enum OverlayBridgeRelayDuplexCircuitCloseReason
{
    None = 0,
    Explicit = 1,
    Expired = 2,
    PublisherToViewerBackpressure = 3,
    ViewerToPublisherBackpressure = 4,
    AdmissionInvalidated = 5
}

internal enum OverlayBridgeRelayDuplexForwardOutcome
{
    Enqueued = 0,
    CircuitClosed = 1,
    CircuitExpired = 2,
    EndpointBindingMismatch = 3,
    ProtectedFrameTooLarge = 4,
    ProtectedFrameEmpty = 5,
    DirectionDisconnectedForBackpressure = 6,
    MonotonicTimeRegression = 7
}

internal enum OverlayBridgeRelayDuplexReceiveOutcome
{
    FrameAvailable = 0,
    NoFrameAvailable = 1,
    CircuitClosed = 2,
    CircuitExpired = 3,
    EndpointBindingMismatch = 4,
    MonotonicTimeRegression = 5
}

internal sealed record OverlayBridgeRelayDuplexQueueState(int QueuedFrameCount, int QueuedBytes);

internal sealed record OverlayBridgeRelayDuplexCircuitState(
    OverlayBridgeRelayAuthenticatedCircuitBinding Binding,
    OverlayBridgeRelayDuplexCircuitCloseReason CloseReason,
    long LastObservedMonotonicMilliseconds,
    long? LastAcceptedPublisherToViewerReceiptMonotonicMilliseconds,
    long? LastAcceptedViewerToPublisherReceiptMonotonicMilliseconds,
    OverlayBridgeRelayDuplexQueueState PublisherToViewer,
    OverlayBridgeRelayDuplexQueueState ViewerToPublisher)
{
    public bool IsClosed => CloseReason != OverlayBridgeRelayDuplexCircuitCloseReason.None;
}

internal sealed record OverlayBridgeRelayDuplexForwardResult(
    OverlayBridgeRelayDuplexDirection? Direction,
    OverlayBridgeRelayDuplexForwardOutcome Outcome,
    OverlayBridgeRelayDuplexCircuitState State);

internal sealed record OverlayBridgeRelayDuplexReceiveResult(
    OverlayBridgeRelayDuplexDirection? Direction,
    OverlayBridgeRelayDuplexReceiveOutcome Outcome,
    OverlayBridgeRelayOpaqueFrame? Frame,
    OverlayBridgeRelayDuplexCircuitState State);

internal sealed record OverlayBridgeRelayDuplexCircuitAdmissionLifecycleResult(
    bool IsApplied,
    OverlayBridgeRelayDuplexCircuitState State);

/// <summary>
/// Deterministic, in-memory foundation for one ticket-derived, two-way opaque relay circuit.
/// It has no listener, TLS endpoint, wall-clock access, telemetry decoder, payload log, or
/// Oracle dependency. A future remote host supplies only the exact endpoint witness, monotonic
/// elapsed time, verified lifecycle signals, and protected frame bytes.
/// </summary>
internal sealed class OverlayBridgeRelayDuplexCircuit
{
    private readonly object _gate = new();
    private readonly DirectionQueue _publisherToViewer;
    private readonly DirectionQueue _viewerToPublisher;
    private long _lastObservedMonotonicMilliseconds;
    private long? _lastAcceptedPublisherToViewerReceiptMonotonicMilliseconds;
    private long? _lastAcceptedViewerToPublisherReceiptMonotonicMilliseconds;
    private OverlayBridgeRelayDuplexCircuitCloseReason _closeReason;

    public OverlayBridgeRelayDuplexCircuit(
        OverlayBridgeRelayAuthenticatedCircuitBinding binding,
        OverlayBridgeRelayDuplexQueueLimits limits)
    {
        Binding = binding ?? throw new ArgumentNullException(nameof(binding));
        ArgumentNullException.ThrowIfNull(limits);

        if (binding.AdmissionId == Guid.Empty)
        {
            throw new ArgumentException(
                "A duplex relay circuit requires a ticket-derived binding with an admission identifier.",
                nameof(binding));
        }

        Identity = new OverlayBridgeRelayDuplexCircuitIdentity(
            binding.AdmissionId,
            binding.CircuitId,
            binding.Scope.RoomId,
            binding.Scope.RoomInstanceId,
            binding.OwnerPolicyEpoch);
        PublisherEndpoint = new OverlayBridgeRelayDuplexEndpointBinding(
            binding.CircuitId,
            OverlayBridgeRelayDuplexEndpointRole.Publisher,
            binding.PublisherDeviceKeyId);
        ViewerEndpoint = new OverlayBridgeRelayDuplexEndpointBinding(
            binding.CircuitId,
            OverlayBridgeRelayDuplexEndpointRole.Viewer,
            binding.ViewerDeviceKeyId);
        _publisherToViewer = new DirectionQueue(limits.PublisherToViewer);
        _viewerToPublisher = new DirectionQueue(limits.ViewerToPublisher);
    }

    public OverlayBridgeRelayAuthenticatedCircuitBinding Binding { get; }

    public OverlayBridgeRelayDuplexCircuitIdentity Identity { get; }

    public OverlayBridgeRelayDuplexEndpointBinding PublisherEndpoint { get; }

    public OverlayBridgeRelayDuplexEndpointBinding ViewerEndpoint { get; }

    public OverlayBridgeRelayDuplexCircuitState State
    {
        get
        {
            lock (_gate)
            {
                return BuildState();
            }
        }
    }

    /// <summary>
    /// Copies one opaque protected frame into the exactly opposite endpoint's bounded queue.
    /// This method checks only authenticated endpoint metadata and byte length; it never reads,
    /// decodes, classifies, logs, or otherwise interprets protected payload bytes.
    /// </summary>
    public OverlayBridgeRelayDuplexForwardResult ForwardFromEndpoint(
        OverlayBridgeRelayDuplexEndpointBinding endpoint,
        ReadOnlyMemory<byte> protectedBytes,
        long receivedAtMonotonicMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        lock (_gate)
        {
            if (!TryGetSendDirection(endpoint, out var direction, out var queue))
            {
                return Forward(
                    direction: null,
                    OverlayBridgeRelayDuplexForwardOutcome.EndpointBindingMismatch);
            }

            if (!TryAdvance(receivedAtMonotonicMilliseconds, out var timeOutcome))
            {
                return Forward(direction, timeOutcome!.Value);
            }

            if (_closeReason == OverlayBridgeRelayDuplexCircuitCloseReason.Expired)
            {
                return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.CircuitExpired);
            }

            if (_closeReason != OverlayBridgeRelayDuplexCircuitCloseReason.None)
            {
                return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.CircuitClosed);
            }

            if (protectedBytes.Length > queue.Limits.MaximumProtectedFrameBytes)
            {
                return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.ProtectedFrameTooLarge);
            }

            if (protectedBytes.IsEmpty)
            {
                return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.ProtectedFrameEmpty);
            }

            if (queue.Frames.Count >= queue.Limits.MaximumQueuedFrames
                || protectedBytes.Length > queue.Limits.MaximumQueuedBytes - queue.QueuedBytes)
            {
                Close(direction == OverlayBridgeRelayDuplexDirection.PublisherToViewer
                    ? OverlayBridgeRelayDuplexCircuitCloseReason.PublisherToViewerBackpressure
                    : OverlayBridgeRelayDuplexCircuitCloseReason.ViewerToPublisherBackpressure);
                return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.DirectionDisconnectedForBackpressure);
            }

            queue.Frames.Enqueue(new OverlayBridgeRelayOpaqueFrame(
                protectedBytes,
                receivedAtMonotonicMilliseconds));
            queue.QueuedBytes += protectedBytes.Length;
            if (direction == OverlayBridgeRelayDuplexDirection.PublisherToViewer)
            {
                _lastAcceptedPublisherToViewerReceiptMonotonicMilliseconds = receivedAtMonotonicMilliseconds;
            }
            else
            {
                _lastAcceptedViewerToPublisherReceiptMonotonicMilliseconds = receivedAtMonotonicMilliseconds;
            }

            return Forward(direction, OverlayBridgeRelayDuplexForwardOutcome.Enqueued);
        }
    }

    /// <summary>
    /// Takes one opaque frame whose destination is the exact authenticated endpoint. The caller
    /// receives a copy from relay-owned storage and cannot consume the opposite direction.
    /// </summary>
    public OverlayBridgeRelayDuplexReceiveResult TryTakeForEndpoint(
        OverlayBridgeRelayDuplexEndpointBinding endpoint,
        long observedAtMonotonicMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        lock (_gate)
        {
            if (!TryGetReceiveDirection(endpoint, out var direction, out var queue))
            {
                return Receive(
                    direction: null,
                    OverlayBridgeRelayDuplexReceiveOutcome.EndpointBindingMismatch);
            }

            if (!TryAdvance(observedAtMonotonicMilliseconds, out var timeOutcome))
            {
                return Receive(
                    direction,
                    timeOutcome == OverlayBridgeRelayDuplexForwardOutcome.MonotonicTimeRegression
                        ? OverlayBridgeRelayDuplexReceiveOutcome.MonotonicTimeRegression
                        : OverlayBridgeRelayDuplexReceiveOutcome.CircuitClosed);
            }

            if (_closeReason == OverlayBridgeRelayDuplexCircuitCloseReason.Expired)
            {
                return Receive(direction, OverlayBridgeRelayDuplexReceiveOutcome.CircuitExpired);
            }

            if (_closeReason != OverlayBridgeRelayDuplexCircuitCloseReason.None)
            {
                return Receive(direction, OverlayBridgeRelayDuplexReceiveOutcome.CircuitClosed);
            }

            if (queue.Frames.Count == 0)
            {
                return Receive(direction, OverlayBridgeRelayDuplexReceiveOutcome.NoFrameAvailable);
            }

            var frame = queue.Frames.Dequeue();
            queue.QueuedBytes -= frame.ByteCount;
            return new OverlayBridgeRelayDuplexReceiveResult(
                direction,
                OverlayBridgeRelayDuplexReceiveOutcome.FrameAvailable,
                frame,
                BuildState());
        }
    }

    /// <summary>Closes both directions and clears every retained protected frame.</summary>
    public OverlayBridgeRelayDuplexCircuitState CloseExplicitly()
    {
        lock (_gate)
        {
            Close(OverlayBridgeRelayDuplexCircuitCloseReason.Explicit);
            return BuildState();
        }
    }

    /// <summary>
    /// Applies a remote lifecycle decision only after a host verifies it. The signal must match
    /// the ticket-derived binding exactly; no endpoint-supplied protected frame can close a
    /// circuit through this path.
    /// </summary>
    public OverlayBridgeRelayDuplexCircuitAdmissionLifecycleResult ApplyVerifiedAdmissionLifecycle(
        OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal? signal)
    {
        lock (_gate)
        {
            if (signal is null || !signal.Matches(Binding))
            {
                return new OverlayBridgeRelayDuplexCircuitAdmissionLifecycleResult(false, BuildState());
            }

            Close(OverlayBridgeRelayDuplexCircuitCloseReason.AdmissionInvalidated);
            return new OverlayBridgeRelayDuplexCircuitAdmissionLifecycleResult(true, BuildState());
        }
    }

    private bool TryGetSendDirection(
        OverlayBridgeRelayDuplexEndpointBinding endpoint,
        out OverlayBridgeRelayDuplexDirection direction,
        out DirectionQueue queue)
    {
        if (PublisherEndpoint.Equals(endpoint))
        {
            direction = OverlayBridgeRelayDuplexDirection.PublisherToViewer;
            queue = _publisherToViewer;
            return true;
        }

        if (ViewerEndpoint.Equals(endpoint))
        {
            direction = OverlayBridgeRelayDuplexDirection.ViewerToPublisher;
            queue = _viewerToPublisher;
            return true;
        }

        direction = default;
        queue = null!;
        return false;
    }

    private bool TryGetReceiveDirection(
        OverlayBridgeRelayDuplexEndpointBinding endpoint,
        out OverlayBridgeRelayDuplexDirection direction,
        out DirectionQueue queue)
    {
        if (ViewerEndpoint.Equals(endpoint))
        {
            direction = OverlayBridgeRelayDuplexDirection.PublisherToViewer;
            queue = _publisherToViewer;
            return true;
        }

        if (PublisherEndpoint.Equals(endpoint))
        {
            direction = OverlayBridgeRelayDuplexDirection.ViewerToPublisher;
            queue = _viewerToPublisher;
            return true;
        }

        direction = default;
        queue = null!;
        return false;
    }

    private bool TryAdvance(
        long observedAtMonotonicMilliseconds,
        out OverlayBridgeRelayDuplexForwardOutcome? outcome)
    {
        if (observedAtMonotonicMilliseconds < 0
            || observedAtMonotonicMilliseconds < _lastObservedMonotonicMilliseconds)
        {
            outcome = OverlayBridgeRelayDuplexForwardOutcome.MonotonicTimeRegression;
            return false;
        }

        _lastObservedMonotonicMilliseconds = observedAtMonotonicMilliseconds;
        outcome = null;

        if (_closeReason == OverlayBridgeRelayDuplexCircuitCloseReason.None
            && observedAtMonotonicMilliseconds >= Binding.ExpiresAtMonotonicMilliseconds)
        {
            Close(OverlayBridgeRelayDuplexCircuitCloseReason.Expired);
        }

        return true;
    }

    private void Close(OverlayBridgeRelayDuplexCircuitCloseReason reason)
    {
        if (_closeReason != OverlayBridgeRelayDuplexCircuitCloseReason.None)
        {
            return;
        }

        _closeReason = reason;
        _publisherToViewer.Clear();
        _viewerToPublisher.Clear();
    }

    private OverlayBridgeRelayDuplexForwardResult Forward(
        OverlayBridgeRelayDuplexDirection? direction,
        OverlayBridgeRelayDuplexForwardOutcome outcome) => new(direction, outcome, BuildState());

    private OverlayBridgeRelayDuplexReceiveResult Receive(
        OverlayBridgeRelayDuplexDirection? direction,
        OverlayBridgeRelayDuplexReceiveOutcome outcome) => new(direction, outcome, null, BuildState());

    private OverlayBridgeRelayDuplexCircuitState BuildState() => new(
        Binding,
        _closeReason,
        _lastObservedMonotonicMilliseconds,
        _lastAcceptedPublisherToViewerReceiptMonotonicMilliseconds,
        _lastAcceptedViewerToPublisherReceiptMonotonicMilliseconds,
        _publisherToViewer.ToState(),
        _viewerToPublisher.ToState());

    private sealed class DirectionQueue
    {
        public DirectionQueue(OverlayBridgeRelayQueueLimits limits)
        {
            Limits = limits;
        }

        public OverlayBridgeRelayQueueLimits Limits { get; }

        public Queue<OverlayBridgeRelayOpaqueFrame> Frames { get; } = [];

        public int QueuedBytes { get; set; }

        public void Clear()
        {
            Frames.Clear();
            QueuedBytes = 0;
        }

        public OverlayBridgeRelayDuplexQueueState ToState() => new(Frames.Count, QueuedBytes);
    }
}
