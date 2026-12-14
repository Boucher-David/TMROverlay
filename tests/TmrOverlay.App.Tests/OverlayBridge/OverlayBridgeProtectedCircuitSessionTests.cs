using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using TmrOverlay.App.OverlayBridge;
using TmrOverlay.Core.OverlayBridge;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeProtectedCircuitSessionTests
{
    [Fact]
    public async Task OpenAsync_UsesDedicatedWebSocketCircuit_WithMutualTlsExactAlpnAndProtectedBytes()
    {
        using var fixture = TransportFixture.Create();
        var sockets = LoopbackWebSocketPair.Create();
        var publisherEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Publisher);
        var viewerEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Viewer);

        var opened = await Task.WhenAll(
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.First, publisherEvidence.Evidence),
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.Second, viewerEvidence.Evidence));

        var publisher = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[0].Session);
        var viewer = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[1].Session);
        await using var publisherLease = publisher;
        await using var viewerLease = viewer;

        Assert.True(opened[0].IsAccepted, opened[0].Error.ToString());
        Assert.True(opened[1].IsAccepted, opened[1].Error.ToString());
        Assert.True(publisher.IsOpen);
        Assert.True(viewer.IsOpen);
        Assert.True(publisher.IsEncrypted);
        Assert.True(viewer.IsEncrypted);
        Assert.True(publisher.IsMutuallyAuthenticated);
        Assert.True(viewer.IsMutuallyAuthenticated);
        Assert.Equal(
            "tmr-overlay-bridge/1",
            System.Text.Encoding.ASCII.GetString(publisher.NegotiatedApplicationProtocol.Protocol.Span));
        Assert.Equal(
            "tmr-overlay-bridge/1",
            System.Text.Encoding.ASCII.GetString(viewer.NegotiatedApplicationProtocol.Protocol.Span));

        // The loopback WebSocket sees only encrypted TLS records. The session exposes the inner
        // stream, and an application byte crosses it only after mTLS + exact Hello completed.
        await publisher.WriteAsync(new byte[] { 0x4a, 0x7f, 0x21 });
        await publisher.FlushAsync();
        var received = new byte[3];
        var read = 0;
        while (read < received.Length)
        {
            read += await viewer.ReadAsync(received.AsMemory(read));
        }

        Assert.Equal(new byte[] { 0x4a, 0x7f, 0x21 }, received);
        Assert.All(sockets.First.SentMessageTypes, messageType => Assert.Equal(WebSocketMessageType.Binary, messageType));
        Assert.All(sockets.Second.SentMessageTypes, messageType => Assert.Equal(WebSocketMessageType.Binary, messageType));
    }

    [Fact]
    public void Evidence_RejectsAStaleDurablePolicyOrACredentialThatDoesNotMatchTheTicket()
    {
        using var fixture = TransportFixture.Create();
        var admission = fixture.CreateAdmission(OverlayBridgeCircuitAdmissionEndpointRole.Viewer);

        var stale = OverlayBridgeProtectedCircuitEvidence.TryCreate(
            admission,
            fixture.SignedPolicy,
            fixture.OwnerIdentity,
            fixture.ViewerCredential,
            OverlayBridgeChannelEndpointRole.Viewer,
            new RejectingPolicyAuthority(),
            fixture.TimeProvider);
        Assert.False(stale.IsAccepted);
        Assert.Equal(OverlayBridgeProtectedCircuitEvidenceError.PolicyIsNotDurablyCurrent, stale.Error);

        var wrongCredential = OverlayBridgeProtectedCircuitEvidence.TryCreate(
            admission,
            fixture.SignedPolicy,
            fixture.OwnerIdentity,
            fixture.PublisherCredential,
            OverlayBridgeChannelEndpointRole.Viewer,
            fixture.CurrentPolicyAuthority,
            fixture.TimeProvider);
        Assert.False(wrongCredential.IsAccepted);
        Assert.Equal(OverlayBridgeProtectedCircuitEvidenceError.LocalCredentialDoesNotMatchAdmission, wrongCredential.Error);
    }

    [Fact]
    public void Evidence_RejectsAnAdmissionClaimedForTheOppositeEndpointRole()
    {
        using var fixture = TransportFixture.Create();
        var viewerAdmission = fixture.CreateAdmission(OverlayBridgeCircuitAdmissionEndpointRole.Viewer);

        var mismatched = OverlayBridgeProtectedCircuitEvidence.TryCreate(
            viewerAdmission,
            fixture.SignedPolicy,
            fixture.OwnerIdentity,
            fixture.PublisherCredential,
            OverlayBridgeChannelEndpointRole.Publisher,
            fixture.CurrentPolicyAuthority,
            fixture.TimeProvider);

        Assert.False(mismatched.IsAccepted);
        Assert.Equal(OverlayBridgeProtectedCircuitEvidenceError.AdmissionEndpointRoleMismatch, mismatched.Error);
    }

    [Fact]
    public async Task OpenAsync_AbortsTheDedicatedCircuit_WhenOuterPeerDoesNotProvideInnerTls()
    {
        using var fixture = TransportFixture.Create();
        var sockets = LoopbackWebSocketPair.Create();
        var evidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Publisher);

        var opening = OverlayBridgeProtectedCircuitSession.OpenAsync(
            sockets.First,
            evidence.Evidence,
            TimeSpan.FromSeconds(2));
        await sockets.Second.SendAsync(
            new ArraySegment<byte>([0x01]),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None);

        var result = await opening.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(result.IsAccepted);
        Assert.Contains(result.Error, new[]
        {
            OverlayBridgeProtectedCircuitOpenError.TransportRejected,
            OverlayBridgeProtectedCircuitOpenError.TlsOrAlpnRejected
        });
        Assert.Equal(WebSocketState.Aborted, sockets.First.State);
    }

    [Fact]
    public async Task OpenAsync_ClosesAnEstablishedCircuitWhenAuthenticatedLifecycleRevokesItsAdmission()
    {
        using var fixture = TransportFixture.Create();
        var sockets = LoopbackWebSocketPair.Create();
        var publisherEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Publisher);
        var viewerEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Viewer);

        var opened = await Task.WhenAll(
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.First, publisherEvidence.Evidence),
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.Second, viewerEvidence.Evidence));
        var viewer = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[1].Session);
        await using var viewerLease = viewer;
        await using var publisherLease = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[0].Session);

        var signal = fixture.CreateLifecycleSignal(
            OverlayBridgeCircuitAdmissionTerminalReason.Revoked,
            resultingPolicyEpoch: 2);
        Assert.True(viewer.ApplyVerifiedAdmissionLifecycle(signal));
        Assert.False(viewer.IsOpen);
        await Assert.ThrowsAsync<IOException>(async () => await viewer.WriteAsync(new byte[] { 0x4a }));
        Assert.Equal(WebSocketState.Aborted, sockets.Second.State);
    }

    [Fact]
    public async Task OpenAsync_ExpiresAnEstablishedCircuitWithoutFurtherApplicationTraffic()
    {
        using var fixture = TransportFixture.Create(TimeSpan.FromSeconds(2));
        var sockets = LoopbackWebSocketPair.Create();
        var publisherEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Publisher);
        var viewerEvidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Viewer);

        var opened = await Task.WhenAll(
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.First, publisherEvidence.Evidence),
            OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.Second, viewerEvidence.Evidence));
        var viewer = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[1].Session);
        await using var viewerLease = viewer;
        await using var publisherLease = Assert.IsType<OverlayBridgeProtectedCircuitSession>(opened[0].Session);

        await WaitUntilAsync(() => !viewer.IsOpen, TimeSpan.FromSeconds(5));

        Assert.False(viewer.IsOpen);
        await Assert.ThrowsAsync<IOException>(async () => await viewer.WriteAsync(new byte[] { 0x4a }));
        Assert.Equal(WebSocketState.Aborted, sockets.Second.State);
    }

    [Fact]
    public async Task OpenAsync_RejectsAnOutOfRangeHandshakeDeadline_BeforeAllocatingACircuit()
    {
        using var fixture = TransportFixture.Create();
        var sockets = LoopbackWebSocketPair.Create();
        var evidence = fixture.CreateEvidence(OverlayBridgeChannelEndpointRole.Publisher);

        var result = await OverlayBridgeProtectedCircuitSession.OpenAsync(
            sockets.First,
            evidence.Evidence,
            TimeSpan.Zero);

        Assert.False(result.IsAccepted);
        Assert.Equal(OverlayBridgeProtectedCircuitOpenError.InvalidHandshakeDeadline, result.Error);
        Assert.Equal(WebSocketState.Open, sockets.First.State);
    }

    [Fact]
    public async Task OpenAsync_ClosesOuterCircuit_WhenDurablePolicyChangesAfterEvidenceWasCreated()
    {
        using var fixture = TransportFixture.Create();
        var authority = new SwitchablePolicyAuthority(fixture.CurrentPolicyAuthority);
        var evidence = OverlayBridgeProtectedCircuitEvidence.TryCreate(
            fixture.CreateAdmission(OverlayBridgeCircuitAdmissionEndpointRole.Publisher),
            fixture.SignedPolicy,
            fixture.OwnerIdentity,
            fixture.PublisherCredential,
            OverlayBridgeChannelEndpointRole.Publisher,
            authority,
            fixture.TimeProvider);
        Assert.True(evidence.IsAccepted, evidence.Error.ToString());

        authority.RejectNewChecks();
        var sockets = LoopbackWebSocketPair.Create();
        var opened = await OverlayBridgeProtectedCircuitSession.OpenAsync(sockets.First, evidence.Evidence);

        Assert.False(opened.IsAccepted);
        Assert.Equal(OverlayBridgeProtectedCircuitOpenError.PolicyIsNotDurablyCurrent, opened.Error);
        Assert.Equal(WebSocketState.Aborted, sockets.First.State);
    }

    private sealed class TransportFixture : IDisposable
    {
        private readonly ECDsa ownerKey;
        private readonly ECDsa authorityKey;
        private readonly OverlayBridgeCircuitAdmissionSigner admissionSigner;
        private readonly OverlayBridgeSignedCircuitAdmissionVerifier admissionVerifier;
        private readonly OverlayBridgeSignedCircuitAdmissionTicket ticket;

        private TransportFixture(
            ECDsa ownerKey,
            ECDsa authorityKey,
            OverlayBridgeDeviceIdentity ownerIdentity,
            OverlayBridgeDeviceCredential publisherCredential,
            OverlayBridgeDeviceCredential viewerCredential,
            OverlayBridgeSignedRoomPolicy signedPolicy,
            ExactPolicyAuthority currentPolicyAuthority,
            FixedTimeProvider timeProvider,
            OverlayBridgeCircuitAdmissionSigner admissionSigner,
            OverlayBridgeSignedCircuitAdmissionVerifier admissionVerifier,
            OverlayBridgeSignedCircuitAdmissionTicket ticket)
        {
            this.ownerKey = ownerKey;
            this.authorityKey = authorityKey;
            OwnerIdentity = ownerIdentity;
            PublisherCredential = publisherCredential;
            ViewerCredential = viewerCredential;
            SignedPolicy = signedPolicy;
            CurrentPolicyAuthority = currentPolicyAuthority;
            TimeProvider = timeProvider;
            this.admissionSigner = admissionSigner;
            this.admissionVerifier = admissionVerifier;
            this.ticket = ticket;
        }

        public OverlayBridgeDeviceIdentity OwnerIdentity { get; }

        public OverlayBridgeDeviceCredential PublisherCredential { get; }

        public OverlayBridgeDeviceCredential ViewerCredential { get; }

        public OverlayBridgeSignedRoomPolicy SignedPolicy { get; }

        public ExactPolicyAuthority CurrentPolicyAuthority { get; }

        public FixedTimeProvider TimeProvider { get; }

        public static TransportFixture Create(TimeSpan? ticketLifetime = null)
        {
            var now = DateTimeOffset.UtcNow;
            var timeProvider = new FixedTimeProvider(now);
            var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var authorityKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var ownerIdentity = OverlayBridgeDeviceIdentity.Create("transport-owner-a", ownerKey.ExportSubjectPublicKeyInfo());
            var publisher = CreateCredential("transport-publisher-a", now);
            var viewer = CreateCredential("transport-viewer-a", now);
            var policy = new OverlayBridgeRoomPolicy(
                "transport-room-a",
                "transport-instance-a",
                policyEpoch: 1,
                OverlayBridgeDevicePolicyBinding.FromIdentity(ownerIdentity),
                now.AddMinutes(-1),
                now.AddMinutes(5),
                [
                    new OverlayBridgeApprovedDevice(
                        OverlayBridgeDevicePolicyBinding.FromIdentity(publisher.Identity),
                        OverlayBridgeMemberRole.TeamMember,
                        OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities),
                    new OverlayBridgeApprovedDevice(
                        OverlayBridgeDevicePolicyBinding.FromIdentity(viewer.Identity),
                        OverlayBridgeMemberRole.ViewOnly,
                        OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities)
                ]);
            var signedPolicy = new OverlayBridgeRoomPolicySigner(ownerIdentity, ownerKey).Sign(policy);
            var current = new ExactPolicyAuthority(signedPolicy, ownerIdentity);
            var authority = OverlayBridgeCircuitAdmissionAuthorityKey.Create(
                "transport-admission-a",
                authorityKey.ExportSubjectPublicKeyInfo());
            var signer = new OverlayBridgeCircuitAdmissionSigner(authority, authorityKey);
            var verifier = new OverlayBridgeSignedCircuitAdmissionVerifier(
                authority,
                current,
                new OverlayBridgeCircuitAdmissionEndpointClaimRegistry());
            var ticket = signer.Sign(new OverlayBridgeCircuitAdmissionTicket(
                authority.KeyId,
                Guid.Parse("a4d1a3d8-1ae9-4dde-aebd-f923170fb85d"),
                OverlayBridgeProtocolVersion.Current,
                new TmrOverlay.Core.OverlayBridge.Relay.OverlayBridgeRelayCircuitScope(
                    "transport-room-a",
                    "transport-instance-a",
                    "transport-stream-a"),
                new OverlayBridgeSessionBinding(
                    "transport-session-a",
                    1,
                    "transport-track-a",
                    "transport-team-car-a"),
                signedPolicy.PolicyHashSha256.Span,
                policy.PolicyEpoch,
                publisher.Identity,
                OverlayBridgeMemberRole.TeamMember,
                viewer.Identity,
                OverlayBridgeMemberRole.ViewOnly,
                OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities,
                "transport-lease-a",
                1,
                1,
                Guid.Parse("c8f7bb4e-483f-4e2c-b110-c703f5598d9d"),
                SHA256.HashData("transport-circuit-nonce"u8),
                now.AddSeconds(-1),
                now.Add(ticketLifetime ?? TimeSpan.FromMinutes(1))));

            return new TransportFixture(
                ownerKey,
                authorityKey,
                ownerIdentity,
                publisher,
                viewer,
                signedPolicy,
                current,
                timeProvider,
                signer,
                verifier,
                ticket);
        }

        public OverlayBridgeCircuitAdmissionValidationResult CreateAdmission(
            OverlayBridgeCircuitAdmissionEndpointRole endpointRole)
        {
            var result = admissionVerifier.Validate(
                ticket,
                new OverlayBridgeCircuitAdmissionVerificationRequest(
                    SignedPolicy,
                    OwnerIdentity,
                    PublisherCredential.Identity,
                    ViewerCredential.Identity,
                    TimeProvider.GetUtcNow(),
                    ObservedMonotonicMilliseconds: 100,
                    MonotonicClockId: "transport-clock-a",
                    ClaimingEndpointRole: endpointRole));
            Assert.True(result.IsAccepted, result.Error.ToString());
            return result;
        }

        public OverlayBridgeProtectedCircuitEvidenceCreationResult CreateEvidence(
            OverlayBridgeChannelEndpointRole role)
        {
            var endpointRole = role == OverlayBridgeChannelEndpointRole.Publisher
                ? OverlayBridgeCircuitAdmissionEndpointRole.Publisher
                : OverlayBridgeCircuitAdmissionEndpointRole.Viewer;
            var credential = role == OverlayBridgeChannelEndpointRole.Publisher
                ? PublisherCredential
                : ViewerCredential;
            var result = OverlayBridgeProtectedCircuitEvidence.TryCreate(
                CreateAdmission(endpointRole),
                SignedPolicy,
                OwnerIdentity,
                credential,
                role,
                CurrentPolicyAuthority,
                TimeProvider);
            Assert.True(result.IsAccepted, result.Error.ToString());
            return result;
        }

        public OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal CreateLifecycleSignal(
            OverlayBridgeCircuitAdmissionTerminalReason reason,
            long resultingPolicyEpoch = 0) =>
            OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(ticket.Ticket, reason, resultingPolicyEpoch);

        public void Dispose()
        {
            PublisherCredential.Dispose();
            ViewerCredential.Dispose();
            ownerKey.Dispose();
            authorityKey.Dispose();
        }

        private static OverlayBridgeDeviceCredential CreateCredential(string deviceId, DateTimeOffset now)
        {
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var identity = OverlayBridgeDeviceIdentity.Create(deviceId, key.ExportSubjectPublicKeyInfo());
            var request = new CertificateRequest(
                $"CN={deviceId}",
                key,
                HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection
                {
                    new Oid("1.3.6.1.5.5.7.3.1"),
                    new Oid("1.3.6.1.5.5.7.3.2")
                },
                critical: true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            var certificate = OverlayBridgeSyntheticTlsCertificate.Create(request, now.AddMinutes(-1), now.AddMinutes(5));
            return new OverlayBridgeDeviceCredential(
                identity,
                certificate,
                new OverlayBridgeRoomPolicySigner(identity, key),
                key);
        }
    }

    private sealed class ExactPolicyAuthority(
        OverlayBridgeSignedRoomPolicy current,
        OverlayBridgeDeviceIdentity owner) : IOverlayBridgeCurrentRoomPolicyAuthority
    {
        public bool IsExactCurrentPolicy(
            OverlayBridgeSignedRoomPolicy? candidate,
            OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
            DateTimeOffset verifiedAtUtc) =>
            candidate is not null
            && expectedOwnerIdentity is not null
            && verifiedAtUtc != default
            && owner.MatchesPresentedSubjectPublicKeyInfo(
                expectedOwnerIdentity.DeviceId,
                expectedOwnerIdentity.SubjectPublicKeyInfo.Span)
            && CryptographicOperations.FixedTimeEquals(current.PolicyHashSha256.Span, candidate.PolicyHashSha256.Span)
            && CryptographicOperations.FixedTimeEquals(current.Signature.Span, candidate.Signature.Span);
    }

    private sealed class RejectingPolicyAuthority : IOverlayBridgeCurrentRoomPolicyAuthority
    {
        public bool IsExactCurrentPolicy(
            OverlayBridgeSignedRoomPolicy? candidate,
            OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
            DateTimeOffset verifiedAtUtc) => false;
    }

    private sealed class SwitchablePolicyAuthority(IOverlayBridgeCurrentRoomPolicyAuthority inner)
        : IOverlayBridgeCurrentRoomPolicyAuthority
    {
        private int reject;

        public void RejectNewChecks() => Interlocked.Exchange(ref reject, 1);

        public bool IsExactCurrentPolicy(
            OverlayBridgeSignedRoomPolicy? candidate,
            OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
            DateTimeOffset verifiedAtUtc) =>
            Volatile.Read(ref reject) == 0
            && inner.IsExactCurrentPolicy(candidate, expectedOwnerIdentity, verifiedAtUtc);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("The protected circuit did not reach the expected lifecycle state.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
    }

    private sealed class LoopbackWebSocketPair(LoopbackWebSocket first, LoopbackWebSocket second)
    {
        public LoopbackWebSocket First { get; } = first;
        public LoopbackWebSocket Second { get; } = second;

        public static LoopbackWebSocketPair Create()
        {
            var first = new LoopbackWebSocket();
            var second = new LoopbackWebSocket();
            first.Connect(second);
            second.Connect(first);
            return new LoopbackWebSocketPair(first, second);
        }
    }

    private sealed class LoopbackWebSocket : WebSocket
    {
        private readonly Channel<WebSocketFragment> inbound = Channel.CreateUnbounded<WebSocketFragment>();
        private readonly List<WebSocketMessageType> sentMessageTypes = [];
        private LoopbackWebSocket? peer;
        private WebSocketState state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => state;

        public override string? SubProtocol => null;

        public IReadOnlyList<WebSocketMessageType> SentMessageTypes => sentMessageTypes;

        public void Connect(LoopbackWebSocket destination) => peer = destination;

        public override void Abort()
        {
            state = WebSocketState.Aborted;
            inbound.Writer.TryComplete();
        }

        public override Task CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken)
        {
            _ = closeStatus;
            _ = statusDescription;
            cancellationToken.ThrowIfCancellationRequested();
            state = WebSocketState.Closed;
            inbound.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken) => CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose()
        {
            state = WebSocketState.Closed;
            inbound.Writer.TryComplete();
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(
            ArraySegment<byte> buffer,
            CancellationToken cancellationToken)
        {
            try
            {
                var fragment = await inbound.Reader.ReadAsync(cancellationToken);
                Assert.InRange(fragment.Bytes.Length, 0, buffer.Count);
                fragment.Bytes.CopyTo(buffer.Array!, buffer.Offset);
                return new WebSocketReceiveResult(fragment.Bytes.Length, fragment.MessageType, fragment.EndOfMessage);
            }
            catch (ChannelClosedException)
            {
                return new WebSocketReceiveResult(0, WebSocketMessageType.Close, endOfMessage: true);
            }
        }

        public override Task SendAsync(
            ArraySegment<byte> buffer,
            WebSocketMessageType messageType,
            bool endOfMessage,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (state != WebSocketState.Open || peer is null)
            {
                throw new WebSocketException(WebSocketError.InvalidState);
            }

            sentMessageTypes.Add(messageType);
            const int maximumFragmentBytes = 16 * 1024;
            if (buffer.Count == 0)
            {
                peer.EnqueueInbound([], messageType, endOfMessage);
                return Task.CompletedTask;
            }

            var remaining = buffer.Count;
            var offset = buffer.Offset;
            while (remaining > 0)
            {
                var count = Math.Min(remaining, maximumFragmentBytes);
                var last = count == remaining;
                peer.EnqueueInbound(
                    buffer.Array!.AsSpan(offset, count).ToArray(),
                    messageType,
                    last && endOfMessage);
                offset += count;
                remaining -= count;
            }

            return Task.CompletedTask;
        }

        private void EnqueueInbound(byte[] bytes, WebSocketMessageType messageType, bool endOfMessage) =>
            inbound.Writer.TryWrite(new WebSocketFragment(bytes, messageType, endOfMessage));

        private sealed record WebSocketFragment(byte[] Bytes, WebSocketMessageType MessageType, bool EndOfMessage);
    }
}
