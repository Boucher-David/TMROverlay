using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using TmrOverlay.Core.OverlayBridge;
using TmrOverlay.Core.OverlayBridge.Relay;

namespace TmrOverlay.App.OverlayBridge;

/// <summary>
/// The authenticated, public control-plane evidence required to open exactly one protected
/// WebSocket relay circuit.  This type deliberately has no constructor accepting a peer device
/// identity: the peer is derived solely from the already verified admission ticket.  A caller
/// may not substitute a display name, a WebSocket peer address, or an arbitrary certificate as
/// a transport identity.
/// </summary>
internal sealed class OverlayBridgeProtectedCircuitEvidence
{
    private OverlayBridgeProtectedCircuitEvidence(
        OverlayBridgeCircuitAdmissionTicket ticket,
        OverlayBridgeSignedRoomPolicy signedPolicy,
        OverlayBridgeDeviceIdentity ownerIdentity,
        OverlayBridgeDeviceCredential localCredential,
        OverlayBridgeDeviceIdentity expectedPeerIdentity,
        OverlayBridgeChannelEndpointRole localEndpointRole,
        IOverlayBridgeCurrentRoomPolicyAuthority currentRoomPolicyAuthority,
        TimeProvider timeProvider)
    {
        Ticket = ticket;
        SignedPolicy = signedPolicy;
        OwnerIdentity = ownerIdentity;
        LocalCredential = localCredential;
        ExpectedPeerIdentity = expectedPeerIdentity;
        LocalEndpointRole = localEndpointRole;
        CurrentRoomPolicyAuthority = currentRoomPolicyAuthority;
        TimeProvider = timeProvider;
    }

    public OverlayBridgeCircuitAdmissionTicket Ticket { get; }

    public OverlayBridgeSignedRoomPolicy SignedPolicy { get; }

    public OverlayBridgeDeviceIdentity OwnerIdentity { get; }

    public OverlayBridgeDeviceCredential LocalCredential { get; }

    /// <summary>
    /// This is derived from <see cref="Ticket"/> and never from the outer WebSocket caller.
    /// </summary>
    public OverlayBridgeDeviceIdentity ExpectedPeerIdentity { get; }

    public OverlayBridgeChannelEndpointRole LocalEndpointRole { get; }

    public IOverlayBridgeCurrentRoomPolicyAuthority CurrentRoomPolicyAuthority { get; }

    public TimeProvider TimeProvider { get; }

    /// <summary>
    /// Creates transport evidence from an admission result that has already been verified by the
    /// authenticated control plane.  This repeats the immutable ticket/policy checks needed at
    /// the transport boundary and fails closed when the policy is no longer the durable current
    /// policy.  It intentionally accepts no remote identity parameter.
    /// </summary>
    public static OverlayBridgeProtectedCircuitEvidenceCreationResult TryCreate(
        OverlayBridgeCircuitAdmissionValidationResult? admission,
        OverlayBridgeSignedRoomPolicy? signedPolicy,
        OverlayBridgeDeviceIdentity? ownerIdentity,
        OverlayBridgeDeviceCredential? localCredential,
        OverlayBridgeChannelEndpointRole localEndpointRole,
        IOverlayBridgeCurrentRoomPolicyAuthority? currentRoomPolicyAuthority,
        TimeProvider? timeProvider = null)
    {
        if (admission is null
            || !admission.IsAccepted
            || admission.Ticket is null
            || admission.CircuitBinding is null
            || signedPolicy is null
            || ownerIdentity is null
            || localCredential is null
            || currentRoomPolicyAuthority is null
            || !OverlayBridgeChannelHelloContracts.TryGetOppositeRole(localEndpointRole, out _))
        {
            return OverlayBridgeProtectedCircuitEvidenceCreationResult.Rejected(
                OverlayBridgeProtectedCircuitEvidenceError.MissingAuthenticatedEvidence);
        }

        var nowProvider = timeProvider ?? TimeProvider.System;
        var now = nowProvider.GetUtcNow().ToUniversalTime();
        var ticket = admission.Ticket;
        var binding = admission.CircuitBinding;
        if (now < ticket.IssuedAtUtc
            || now >= ticket.ExpiresAtUtc
            || !currentRoomPolicyAuthority.IsExactCurrentPolicy(signedPolicy, ownerIdentity, now))
        {
            return OverlayBridgeProtectedCircuitEvidenceCreationResult.Rejected(
                OverlayBridgeProtectedCircuitEvidenceError.PolicyIsNotDurablyCurrent);
        }

        if (!MatchesPolicyAndRelayBinding(ticket, signedPolicy, binding))
        {
            return OverlayBridgeProtectedCircuitEvidenceCreationResult.Rejected(
                OverlayBridgeProtectedCircuitEvidenceError.AdmissionBindingMismatch);
        }

        if (!TryMapAdmissionEndpointRole(localEndpointRole, out var requiredClaimedRole)
            || admission.ClaimedEndpointRole != requiredClaimedRole)
        {
            // An accepted ticket binds both public devices, but each individual connection also
            // consumes exactly one endpoint claim.  Do not let a result that admitted the Viewer
            // half be repurposed to open the Publisher half (or vice versa), even when the local
            // credential itself matches the ticket.
            return OverlayBridgeProtectedCircuitEvidenceCreationResult.Rejected(
                OverlayBridgeProtectedCircuitEvidenceError.AdmissionEndpointRoleMismatch);
        }

        var localMatchesTicket = localEndpointRole == OverlayBridgeChannelEndpointRole.Publisher
            ? ticket.MatchesPublisher(localCredential.Identity)
            : ticket.MatchesViewer(localCredential.Identity);
        if (!localMatchesTicket)
        {
            return OverlayBridgeProtectedCircuitEvidenceCreationResult.Rejected(
                OverlayBridgeProtectedCircuitEvidenceError.LocalCredentialDoesNotMatchAdmission);
        }

        var expectedPeer = localEndpointRole == OverlayBridgeChannelEndpointRole.Publisher
            ? OverlayBridgeDeviceIdentity.Create(ticket.ViewerDeviceId, ticket.ViewerSubjectPublicKeyInfo.Span)
            : OverlayBridgeDeviceIdentity.Create(ticket.PublisherDeviceId, ticket.PublisherSubjectPublicKeyInfo.Span);

        return OverlayBridgeProtectedCircuitEvidenceCreationResult.Accepted(
            new OverlayBridgeProtectedCircuitEvidence(
                ticket,
                signedPolicy,
                ownerIdentity,
                localCredential,
                expectedPeer,
                localEndpointRole,
                currentRoomPolicyAuthority,
                nowProvider));
    }

    internal OverlayBridgeChannelHelloExpectedBinding CreateHelloExpectedBinding() => new(
        Ticket.NegotiatedProtocolVersion,
        Ticket.Scope.RoomId,
        Ticket.Scope.StreamId,
        Ticket.Session,
        Ticket.OwnerPolicyHash,
        Ticket.OwnerPolicyEpoch,
        Ticket.PublisherLeaseId,
        Ticket.PublisherLeaseEpoch,
        LocalEndpointRole,
        Ticket.CircuitId,
        Ticket.CircuitNonce,
        Ticket.GrantedCapabilities);

    internal bool IsExactCurrentPolicy()
    {
        var now = TimeProvider.GetUtcNow().ToUniversalTime();
        return now >= Ticket.IssuedAtUtc
            && now < Ticket.ExpiresAtUtc
            && CurrentRoomPolicyAuthority.IsExactCurrentPolicy(SignedPolicy, OwnerIdentity, now);
    }

    private static bool MatchesPolicyAndRelayBinding(
        OverlayBridgeCircuitAdmissionTicket ticket,
        OverlayBridgeSignedRoomPolicy signedPolicy,
        OverlayBridgeRelayAuthenticatedCircuitBinding binding)
    {
        return string.Equals(ticket.Scope.RoomId, signedPolicy.Policy.RoomId, StringComparison.Ordinal)
            && string.Equals(ticket.Scope.RoomInstanceId, signedPolicy.Policy.RoomInstanceId, StringComparison.Ordinal)
            && ticket.OwnerPolicyEpoch == signedPolicy.Policy.PolicyEpoch
            && CryptographicOperations.FixedTimeEquals(ticket.OwnerPolicyHash.Span, signedPolicy.PolicyHashSha256.Span)
            && binding.AdmissionId == ticket.AdmissionId
            && binding.CircuitId == ticket.CircuitId
            && binding.NegotiatedProtocolVersion.Equals(ticket.NegotiatedProtocolVersion)
            && string.Equals(binding.PublisherDeviceKeyId, ticket.PublisherDeviceId, StringComparison.Ordinal)
            && string.Equals(binding.ViewerDeviceKeyId, ticket.ViewerDeviceId, StringComparison.Ordinal)
            && string.Equals(binding.Scope.RoomId, ticket.Scope.RoomId, StringComparison.Ordinal)
            && string.Equals(binding.Scope.RoomInstanceId, ticket.Scope.RoomInstanceId, StringComparison.Ordinal)
            && string.Equals(binding.Scope.StreamId, ticket.Scope.StreamId, StringComparison.Ordinal)
            && binding.Session.Equals(ticket.Session)
            && string.Equals(binding.OwnerPolicyHash, Convert.ToHexString(ticket.OwnerPolicyHash.Span), StringComparison.Ordinal)
            && binding.OwnerPolicyEpoch == ticket.OwnerPolicyEpoch
            && string.Equals(binding.PublisherLeaseId, ticket.PublisherLeaseId, StringComparison.Ordinal)
            && binding.PublisherLeaseEpoch == ticket.PublisherLeaseEpoch
            && binding.PublicationEpoch == ticket.PublicationEpoch
            && binding.GrantedCapabilities == ticket.GrantedCapabilities
            && string.Equals(binding.CircuitNonce, Convert.ToHexString(ticket.CircuitNonce.Span), StringComparison.Ordinal);
    }

    private static bool TryMapAdmissionEndpointRole(
        OverlayBridgeChannelEndpointRole localEndpointRole,
        out OverlayBridgeCircuitAdmissionEndpointRole admissionEndpointRole)
    {
        admissionEndpointRole = localEndpointRole switch
        {
            OverlayBridgeChannelEndpointRole.Publisher => OverlayBridgeCircuitAdmissionEndpointRole.Publisher,
            OverlayBridgeChannelEndpointRole.Viewer => OverlayBridgeCircuitAdmissionEndpointRole.Viewer,
            _ => default
        };

        return localEndpointRole is OverlayBridgeChannelEndpointRole.Publisher
            or OverlayBridgeChannelEndpointRole.Viewer;
    }
}

internal sealed record OverlayBridgeProtectedCircuitEvidenceCreationResult(
    OverlayBridgeProtectedCircuitEvidenceError Error,
    OverlayBridgeProtectedCircuitEvidence? Evidence)
{
    public bool IsAccepted => Error == OverlayBridgeProtectedCircuitEvidenceError.None && Evidence is not null;

    public static OverlayBridgeProtectedCircuitEvidenceCreationResult Accepted(
        OverlayBridgeProtectedCircuitEvidence evidence) => new(OverlayBridgeProtectedCircuitEvidenceError.None, evidence);

    public static OverlayBridgeProtectedCircuitEvidenceCreationResult Rejected(
        OverlayBridgeProtectedCircuitEvidenceError error) => new(error, null);
}

internal enum OverlayBridgeProtectedCircuitEvidenceError
{
    None = 0,
    MissingAuthenticatedEvidence = 1,
    PolicyIsNotDurablyCurrent = 2,
    AdmissionBindingMismatch = 3,
    LocalCredentialDoesNotMatchAdmission = 4,
    AdmissionEndpointRoleMismatch = 5
}

/// <summary>
/// Opens exactly one end-to-end encrypted bridge circuit over one already-authenticated outer
/// WSS WebSocket.  The relay sees only WebSocket binary messages; all Bridge control and fact
/// bytes remain inside this session's mutually authenticated <see cref="SslStream"/>.
///
/// A Publisher is the inner TLS server and every Viewer is a separate inner TLS client.  Fan-out
/// therefore creates one <see cref="OverlayBridgeProtectedCircuitSession"/> per viewer; protected
/// bytes are never reused across viewer circuits.
/// </summary>
internal sealed class OverlayBridgeProtectedCircuitSession : IDisposable, IAsyncDisposable
{
    public static readonly TimeSpan DefaultHandshakeDeadline = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MinimumHandshakeDeadline = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaximumHandshakeDeadline = TimeSpan.FromSeconds(30);

    private readonly OverlayBridgeWebSocketCircuitStream outerCircuit;
    private readonly SslStream protectedStream;
    private readonly CancellationTokenSource lifecycleCancellation = new();
    private ITimer? expiryTimer;
    private int disposed;

    private OverlayBridgeProtectedCircuitSession(
        OverlayBridgeProtectedCircuitEvidence evidence,
        OverlayBridgeWebSocketCircuitStream outerCircuit,
        SslStream protectedStream)
    {
        Evidence = evidence;
        this.outerCircuit = outerCircuit;
        this.protectedStream = protectedStream;

        // The admission remains a live authorization after Hello.  A successful handshake is
        // not a lifetime grant: expiry must cancel blocked I/O and destroy the dedicated circuit
        // even when the application happens not to send another fact frame.
        var timer = evidence.TimeProvider.CreateTimer(
            static state => ((OverlayBridgeProtectedCircuitSession)state!).CloseForLifecycle(
                OverlayBridgeCircuitAdmissionTerminalReason.AdmissionExpired),
            this,
            ResolveExpiryDueTime(evidence),
            Timeout.InfiniteTimeSpan);
        expiryTimer = timer;
        if (Volatile.Read(ref disposed) != 0)
        {
            timer.Dispose();
        }
    }

    public OverlayBridgeProtectedCircuitEvidence Evidence { get; }

    /// <summary>
    /// The negotiated authenticated/encrypted state of the guarded inner circuit.
    /// </summary>
    public bool IsEncrypted => protectedStream.IsEncrypted;

    public bool IsMutuallyAuthenticated => protectedStream.IsMutuallyAuthenticated;

    public SslApplicationProtocol NegotiatedApplicationProtocol => protectedStream.NegotiatedApplicationProtocol;

    public bool IsOpen
    {
        get
        {
            if (!EnsureCurrentAdmission())
            {
                return false;
            }

            return protectedStream.IsAuthenticated
                && protectedStream.IsEncrypted
                && protectedStream.IsMutuallyAuthenticated
                && outerCircuit.CanRead
                && outerCircuit.CanWrite;
        }
    }

    /// <summary>
    /// Reads protected bytes through the admission lifecycle gate. The raw <see cref="SslStream"/>
    /// is intentionally never exposed, so ticket expiry, durable-policy replacement, and verified
    /// lifecycle signals cancel both pending reads and all future application I/O.
    /// </summary>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfAdmissionUnavailable();
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifecycleCancellation.Token);
        try
        {
            var read = await protectedStream.ReadAsync(buffer, operationCancellation.Token).ConfigureAwait(false);
            ThrowIfAdmissionUnavailable();
            return read;
        }
        catch (OperationCanceledException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (ObjectDisposedException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (IOException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
    }

    /// <summary>Writes protected bytes through the same admission lifecycle gate as reads.</summary>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ThrowIfAdmissionUnavailable();
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifecycleCancellation.Token);
        try
        {
            await protectedStream.WriteAsync(buffer, operationCancellation.Token).ConfigureAwait(false);
            ThrowIfAdmissionUnavailable();
        }
        catch (OperationCanceledException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (ObjectDisposedException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (IOException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfAdmissionUnavailable();
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifecycleCancellation.Token);
        try
        {
            await protectedStream.FlushAsync(operationCancellation.Token).ConfigureAwait(false);
            ThrowIfAdmissionUnavailable();
        }
        catch (OperationCanceledException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (ObjectDisposedException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
        catch (IOException) when (lifecycleCancellation.IsCancellationRequested)
        {
            throw CreateClosedCircuitException();
        }
    }

    /// <summary>
    /// Consumes one authenticated remote lifecycle event. Protected traffic cannot create this
    /// signal, and a signal for any other admission/circuit/policy binding is ignored.
    /// </summary>
    public bool ApplyVerifiedAdmissionLifecycle(OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal? signal)
    {
        if (signal is null || !signal.Matches(Evidence.Ticket))
        {
            return false;
        }

        return CloseForLifecycle(signal.Reason);
    }

    /// <summary>
    /// Performs the entire admission-sensitive setup under one deadline: inner mTLS, exact ALPN,
    /// and the protected Hello exchange.  Any failure aborts the dedicated outer circuit, so no
    /// unauthenticated, unbound, or partially handshaken byte path remains available.
    /// </summary>
    public static async Task<OverlayBridgeProtectedCircuitOpenResult> OpenAsync(
        WebSocket? authenticatedOuterWebSocket,
        OverlayBridgeProtectedCircuitEvidence? evidence,
        TimeSpan? handshakeDeadline = null,
        CancellationToken cancellationToken = default)
    {
        if (authenticatedOuterWebSocket is null || evidence is null)
        {
            return OverlayBridgeProtectedCircuitOpenResult.Rejected(
                OverlayBridgeProtectedCircuitOpenError.MissingAuthenticatedEvidence);
        }

        if (!TryResolveHandshakeDeadline(handshakeDeadline, out var deadline))
        {
            return OverlayBridgeProtectedCircuitOpenResult.Rejected(
                OverlayBridgeProtectedCircuitOpenError.InvalidHandshakeDeadline);
        }

        if (!evidence.IsExactCurrentPolicy())
        {
            AbortOuterWebSocket(authenticatedOuterWebSocket);
            return OverlayBridgeProtectedCircuitOpenResult.Rejected(
                OverlayBridgeProtectedCircuitOpenError.PolicyIsNotDurablyCurrent);
        }

        OverlayBridgeWebSocketCircuitStream? outerCircuit = null;
        SslStream? protectedStream = null;
        try
        {
            outerCircuit = new OverlayBridgeWebSocketCircuitStream(authenticatedOuterWebSocket);
            var validator = new OverlayBridgeTlsPeerValidator(
                evidence.SignedPolicy,
                evidence.OwnerIdentity,
                evidence.ExpectedPeerIdentity,
                evidence.LocalEndpointRole,
                () => evidence.TimeProvider.GetUtcNow());
            protectedStream = new SslStream(
                outerCircuit,
                leaveInnerStreamOpen: true,
                (_, certificate, chain, errors) =>
                    evidence.IsExactCurrentPolicy() && validator.Validate(certificate, chain, errors));

            using var deadlineCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadlineCancellation.CancelAfter(deadline);
            var handshakeToken = deadlineCancellation.Token;

            if (evidence.LocalEndpointRole == OverlayBridgeChannelEndpointRole.Publisher)
            {
                var options = OverlayBridgeTlsOptions.CreatePublisherServerOptions(
                    evidence.LocalCredential.Certificate,
                    validator);
                // SslStream authentication options can override the construction callback on
                // some runtimes, so bind the durable-current-policy check at both layers.
                options.RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
                    evidence.IsExactCurrentPolicy() && validator.Validate(certificate, chain, errors);
                await protectedStream.AuthenticateAsServerAsync(
                        options,
                        handshakeToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var options = OverlayBridgeTlsOptions.CreateViewerClientOptions(
                    evidence.LocalCredential.Certificate,
                    validator);
                // See the equivalent server-side note above: policy freshness is mandatory in
                // the callback actually selected by SslStream, not merely at evidence creation.
                options.RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
                    evidence.IsExactCurrentPolicy() && validator.Validate(certificate, chain, errors);
                await protectedStream.AuthenticateAsClientAsync(
                        options,
                        handshakeToken)
                    .ConfigureAwait(false);
            }

            if (!evidence.IsExactCurrentPolicy())
            {
                return CloseRejected(
                    protectedStream,
                    outerCircuit,
                    OverlayBridgeProtectedCircuitOpenError.PolicyIsNotDurablyCurrent);
            }

            if (!HasRequiredMutualTlsAndAlpn(protectedStream))
            {
                return CloseRejected(
                    protectedStream,
                    outerCircuit,
                    OverlayBridgeProtectedCircuitOpenError.TlsOrAlpnRejected);
            }

            var hello = await OverlayBridgeChannelHelloHandshake.ExchangeAsync(
                    protectedStream,
                    evidence.CreateHelloExpectedBinding(),
                    new OverlayBridgeChannelNonceReplayCache(maximumEntries: 1),
                    handshakeToken)
                .ConfigureAwait(false);
            if (!hello.IsAccepted)
            {
                return CloseRejected(
                    protectedStream,
                    outerCircuit,
                    hello.Error == OverlayBridgeChannelHelloHandshakeError.TransportFailure
                        && deadlineCancellation.IsCancellationRequested
                        && !cancellationToken.IsCancellationRequested
                        ? OverlayBridgeProtectedCircuitOpenError.HandshakeTimedOut
                        : OverlayBridgeProtectedCircuitOpenError.HelloRejected);
            }

            var session = new OverlayBridgeProtectedCircuitSession(evidence, outerCircuit, protectedStream);
            outerCircuit = null;
            protectedStream = null;
            return OverlayBridgeProtectedCircuitOpenResult.Accepted(session);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.HandshakeTimedOut);
        }
        catch (OperationCanceledException)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.Cancelled);
        }
        catch (AuthenticationException)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.TlsOrAlpnRejected);
        }
        catch (IOException)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.TransportRejected);
        }
        catch (WebSocketException)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.TransportRejected);
        }
        catch (InvalidOperationException)
        {
            return CloseRejected(
                protectedStream,
                outerCircuit,
                OverlayBridgeProtectedCircuitOpenError.TlsOrAlpnRejected);
        }
        finally
        {
            // Success transfers both resources to the session. Every rejected path above closes
            // immediately, including an unexpected exception while the handshake is in flight.
            protectedStream?.Dispose();
            outerCircuit?.Dispose();
        }
    }

    public void Dispose()
    {
        CloseForLifecycle(reason: null);
    }

    public ValueTask DisposeAsync()
    {
        // Closing synchronously is deliberate: it cancels a pending protected operation before
        // this async disposal call returns, and neither resource has a meaningful graceful close
        // after an admission boundary. Keep the async surface for await-using callers.
        CloseForLifecycle(reason: null);
        return ValueTask.CompletedTask;
    }

    private static bool TryResolveHandshakeDeadline(TimeSpan? requested, out TimeSpan deadline)
    {
        deadline = requested ?? DefaultHandshakeDeadline;
        return deadline >= MinimumHandshakeDeadline && deadline <= MaximumHandshakeDeadline;
    }

    private static bool HasRequiredMutualTlsAndAlpn(SslStream stream)
    {
        return stream.IsAuthenticated
            && stream.IsEncrypted
            && stream.IsMutuallyAuthenticated
            && stream.NegotiatedApplicationProtocol.Protocol.Span.SequenceEqual(
                "tmr-overlay-bridge/1"u8);
    }

    private static TimeSpan ResolveExpiryDueTime(OverlayBridgeProtectedCircuitEvidence evidence)
    {
        var remaining = evidence.Ticket.ExpiresAtUtc - evidence.TimeProvider.GetUtcNow().ToUniversalTime();
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private bool EnsureCurrentAdmission()
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return false;
        }

        if (!Evidence.IsExactCurrentPolicy())
        {
            // The durable authority does not distinguish a policy replacement from a member
            // revocation at this payload-blind transport boundary. Either way, this ticket may
            // no longer carry facts and the circuit is terminal.
            CloseForLifecycle(OverlayBridgeCircuitAdmissionTerminalReason.PolicySuperseded);
            return false;
        }

        return true;
    }

    private void ThrowIfAdmissionUnavailable()
    {
        if (!EnsureCurrentAdmission())
        {
            throw CreateClosedCircuitException();
        }
    }

    private static IOException CreateClosedCircuitException() =>
        new("The protected Overlay Bridge circuit is no longer admitted.");

    private bool CloseForLifecycle(OverlayBridgeCircuitAdmissionTerminalReason? reason)
    {
        _ = reason;
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return false;
        }

        lifecycleCancellation.Cancel();
        try
        {
            expiryTimer?.Dispose();
        }
        finally
        {
            try
            {
                protectedStream.Dispose();
            }
            finally
            {
                outerCircuit.Dispose();
                // Do not dispose the CTS here. A read/write can race this terminal transition
                // after it has passed its initial admission check but before it links the token;
                // cancellation is safe for that race whereas disposal would turn it into an
                // ObjectDisposedException at an arbitrary boundary. The session and its CTS are
                // collected together after all callers release this terminal object.
            }
        }

        return true;
    }

    private static OverlayBridgeProtectedCircuitOpenResult CloseRejected(
        SslStream? protectedStream,
        OverlayBridgeWebSocketCircuitStream? outerCircuit,
        OverlayBridgeProtectedCircuitOpenError error)
    {
        try
        {
            protectedStream?.Dispose();
        }
        finally
        {
            outerCircuit?.Dispose();
        }

        return OverlayBridgeProtectedCircuitOpenResult.Rejected(error);
    }

    private static void AbortOuterWebSocket(WebSocket socket)
    {
        try
        {
            socket.Abort();
        }
        catch (WebSocketException)
        {
            // The outer host may have raced a close. There is no local circuit to retain.
        }
        catch (ObjectDisposedException)
        {
            // The outer host disposed first; the rejection remains terminal for this session.
        }
    }
}

internal sealed record OverlayBridgeProtectedCircuitOpenResult(
    OverlayBridgeProtectedCircuitOpenError Error,
    OverlayBridgeProtectedCircuitSession? Session)
{
    public bool IsAccepted => Error == OverlayBridgeProtectedCircuitOpenError.None && Session is not null;

    public static OverlayBridgeProtectedCircuitOpenResult Accepted(
        OverlayBridgeProtectedCircuitSession session) => new(OverlayBridgeProtectedCircuitOpenError.None, session);

    public static OverlayBridgeProtectedCircuitOpenResult Rejected(
        OverlayBridgeProtectedCircuitOpenError error) => new(error, null);
}

internal enum OverlayBridgeProtectedCircuitOpenError
{
    None = 0,
    MissingAuthenticatedEvidence = 1,
    InvalidHandshakeDeadline = 2,
    PolicyIsNotDurablyCurrent = 3,
    HandshakeTimedOut = 4,
    TlsOrAlpnRejected = 5,
    HelloRejected = 6,
    TransportRejected = 7,
    Cancelled = 8
}
