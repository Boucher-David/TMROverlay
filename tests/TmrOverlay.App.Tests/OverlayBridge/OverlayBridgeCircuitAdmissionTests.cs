using System.Security.Cryptography;
using TmrOverlay.App.Tests.OverlayBridge.Fixtures;
using TmrOverlay.Core.OverlayBridge;
using TmrOverlay.Core.OverlayBridge.Relay;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeCircuitAdmissionTests
{
    [Fact]
    public void Verifier_AcceptsCanonicalSignedTicketAndDerivesTheExactRelayBinding()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            negotiatedProtocolVersion: new OverlayBridgeProtocolVersion(1, 0),
            expiresAtUtc: fixture.Now.AddSeconds(30));

        var encoded = OverlayBridgeCircuitAdmissionCborCodec.Encode(ticket.Ticket);
        Assert.True(OverlayBridgeCircuitAdmissionCborCodec.TryDecode(
            encoded,
            out var decoded,
            out var decodeError));
        Assert.Equal(OverlayBridgeCircuitAdmissionDecodeError.None, decodeError);
        Assert.NotNull(decoded);
        Assert.Equal(encoded, OverlayBridgeCircuitAdmissionCborCodec.Encode(decoded!));

        var signedEnvelope = OverlayBridgeSignedCircuitAdmissionTicketCborCodec.Encode(ticket);
        Assert.True(OverlayBridgeSignedCircuitAdmissionTicketCborCodec.TryDecode(
            signedEnvelope,
            out var decodedSignedTicket,
            out var signedDecodeError));
        Assert.Equal(OverlayBridgeCircuitAdmissionDecodeError.None, signedDecodeError);
        Assert.NotNull(decodedSignedTicket);
        Assert.Equal(signedEnvelope, OverlayBridgeSignedCircuitAdmissionTicketCborCodec.Encode(decodedSignedTicket!));

        var result = fixture.Verifier.Validate(decodedSignedTicket, fixture.CreateRequest(observedMonotonicMilliseconds: 42));

        Assert.True(result.IsAccepted, result.Error.ToString());
        Assert.Equal(OverlayBridgeCircuitAdmissionEndpointRole.Viewer, result.ClaimedEndpointRole);
        var binding = Assert.IsType<OverlayBridgeRelayAuthenticatedCircuitBinding>(result.CircuitBinding);
        Assert.Equal(ticket.Ticket.CircuitId, binding.CircuitId);
        Assert.Equal(ticket.Ticket.Scope.RoomInstanceId, binding.Scope.RoomInstanceId);
        Assert.Equal(ticket.Ticket.PublisherDeviceId, binding.PublisherDeviceKeyId);
        Assert.Equal(ticket.Ticket.ViewerDeviceId, binding.ViewerDeviceKeyId);
        Assert.Equal(ticket.Ticket.OwnerPolicyEpoch, binding.OwnerPolicyEpoch);
        Assert.Equal(ticket.Ticket.PublisherLeaseEpoch, binding.PublisherLeaseEpoch);
        Assert.Equal(ticket.Ticket.PublicationEpoch, binding.PublicationEpoch);
        Assert.Equal(ticket.Ticket.GrantedCapabilities, binding.GrantedCapabilities);
        Assert.Equal(ticket.Ticket.NegotiatedProtocolVersion, binding.NegotiatedProtocolVersion);
        Assert.True(binding.ExpiresAtMonotonicMilliseconds > 42);

        var wrongSelectedVersionHello = new OverlayBridgeChannelHello(
            new OverlayBridgeProtocolVersion(1, ticket.Ticket.NegotiatedProtocolVersion.Minor + 1),
            ticket.Ticket.Scope.RoomId,
            ticket.Ticket.Scope.StreamId,
            ticket.Ticket.Session,
            ticket.Ticket.OwnerPolicyHash,
            ticket.Ticket.OwnerPolicyEpoch,
            ticket.Ticket.PublisherLeaseId,
            ticket.Ticket.PublisherLeaseEpoch,
            OverlayBridgeChannelEndpointRole.Publisher,
            OverlayBridgeChannelEndpointRole.Viewer,
            ticket.Ticket.CircuitId,
            ticket.Ticket.CircuitNonce,
            ticket.Ticket.GrantedCapabilities);
        Assert.False(binding.MatchesChannelHello(wrongSelectedVersionHello));
    }

    [Fact]
    public void Verifier_RejectsAnOuterMtlsIdentityWhoseSpkiDoesNotEqualTheSignedTicket()
    {
        using var fixture = AdmissionFixture.Create();
        using var wrongViewerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrongViewer = OverlayBridgeDeviceIdentity.Create(
            fixture.ViewerIdentity.DeviceId,
            wrongViewerKey.ExportSubjectPublicKeyInfo());
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));

        var result = fixture.Verifier.Validate(
            ticket,
            fixture.CreateRequest(observedMonotonicMilliseconds: 0) with
            {
                LocalViewerIdentity = wrongViewer
            });

        Assert.False(result.IsAccepted);
        Assert.Equal(OverlayBridgeCircuitAdmissionValidationError.EndpointIdentityMismatch, result.Error);
        Assert.Null(result.CircuitBinding);
    }

    [Fact]
    public void Verifier_RejectsPolicyThatIsValidlySignedButNotTheDurableCurrentAuthority()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var verifier = new OverlayBridgeSignedCircuitAdmissionVerifier(
            fixture.Authority,
            new RejectingCurrentPolicyAuthority(),
            new OverlayBridgeCircuitAdmissionEndpointClaimRegistry());

        var result = verifier.Validate(ticket, fixture.CreateRequest(observedMonotonicMilliseconds: 0));

        Assert.False(result.IsAccepted);
        Assert.Equal(OverlayBridgeCircuitAdmissionValidationError.PolicyIsNotDurablyCurrent, result.Error);
    }

    [Fact]
    public void EndpointClaims_AreOneTimePerRoleAndAuthenticatedTerminalSignalsLeaveATombstone()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var registry = new OverlayBridgeCircuitAdmissionEndpointClaimRegistry();

        var viewer = registry.TryClaim(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionEndpointRole.Viewer,
            fixture.ViewerIdentity,
            "admission-clock-a",
            observedMonotonicMilliseconds: 10,
            expiresAtMonotonicMilliseconds: 100);
        var repeatedViewer = registry.TryClaim(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionEndpointRole.Viewer,
            fixture.ViewerIdentity,
            "admission-clock-a",
            observedMonotonicMilliseconds: 11,
            expiresAtMonotonicMilliseconds: 100);
        var publisher = registry.TryClaim(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionEndpointRole.Publisher,
            fixture.PublisherIdentity,
            "admission-clock-a",
            observedMonotonicMilliseconds: 12,
            expiresAtMonotonicMilliseconds: 100);

        Assert.True(viewer.IsAccepted);
        Assert.Equal(
            OverlayBridgeCircuitAdmissionEndpointClaimError.EndpointAlreadyClaimed,
            repeatedViewer.Error);
        Assert.True(publisher.IsAccepted);
        Assert.True(registry.TryTombstone(
            ticket.Ticket,
            OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
                ticket.Ticket,
                OverlayBridgeCircuitAdmissionTerminalReason.CircuitClosed),
            "admission-clock-a",
            observedMonotonicMilliseconds: 13,
            expiresAtMonotonicMilliseconds: 100));

        var late = registry.TryClaim(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionEndpointRole.Viewer,
            fixture.ViewerIdentity,
            "admission-clock-a",
            observedMonotonicMilliseconds: 14,
            expiresAtMonotonicMilliseconds: 100);
        Assert.Equal(OverlayBridgeCircuitAdmissionEndpointClaimError.TerminalTombstone, late.Error);
    }

    [Fact]
    public async Task EndpointClaims_AllowExactlyOneConcurrentViewerClaim()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var registry = new OverlayBridgeCircuitAdmissionEndpointClaimRegistry();

        var claims = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => registry.TryClaim(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionEndpointRole.Viewer,
            fixture.ViewerIdentity,
            "admission-clock-a",
            observedMonotonicMilliseconds: 10,
            expiresAtMonotonicMilliseconds: 100))));

        Assert.Single(claims.Where(claim => claim.IsAccepted));
        Assert.All(
            claims.Where(claim => !claim.IsAccepted),
            claim => Assert.Equal(OverlayBridgeCircuitAdmissionEndpointClaimError.EndpointAlreadyClaimed, claim.Error));
    }

    [Fact]
    public void TicketBackedIngress_RejectsAnUnboundReceiverClockWithoutConsumingTheViewerClaim()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var badClock = new DeterministicReceiverClock(fixture.Now, "different-clock", [0, 1]);

        var bad = OverlayBridgeAuthenticatedReceiverIngress.TryCreate(
            ticket,
            fixture.Verifier,
            fixture.CreateRequest(observedMonotonicMilliseconds: 0),
            badClock,
            new OverlayBridgeActiveTeamCarFreshnessPolicy(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)),
            new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8),
            out _,
            out var badError);
        Assert.False(bad);
        Assert.Equal(OverlayBridgeReceiverCircuitAuthorizationError.AdmissionClockBindingMismatch, badError);

        var ingress = fixture.CreateTicketBackedIngress(ticket, [0, 1, 2]);
        Assert.NotNull(ingress);
    }

    [Fact]
    public void TicketDerivedRelayCircuit_ClosesOnlyForItsExactVerifiedLifecycleSignal()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var binding = Assert.IsType<OverlayBridgeRelayAuthenticatedCircuitBinding>(
            fixture.Verifier.Validate(ticket, fixture.CreateRequest(observedMonotonicMilliseconds: 0)).CircuitBinding);
        var circuit = new OverlayBridgeRelayCircuit(
            binding,
            new OverlayBridgeRelayQueueLimits(
                maximumProtectedFrameBytes: 4 * 1024,
                maximumQueuedBytes: 8 * 1024));

        var wrongTicket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30),
            admissionId: Guid.Parse("4aacf1cf-c710-424c-bb77-a6341d3352a9"));
        var rejected = circuit.ApplyVerifiedAdmissionLifecycle(
            OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
                wrongTicket.Ticket,
                OverlayBridgeCircuitAdmissionTerminalReason.Revoked,
                fixture.SignedPolicy.Policy.PolicyEpoch + 1));
        Assert.False(rejected.IsApplied);
        Assert.False(rejected.State.IsClosed);

        var applied = circuit.ApplyVerifiedAdmissionLifecycle(
            OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
                ticket.Ticket,
                OverlayBridgeCircuitAdmissionTerminalReason.Revoked,
                fixture.SignedPolicy.Policy.PolicyEpoch + 1));
        Assert.True(applied.IsApplied);
        Assert.Equal(OverlayBridgeRelayCircuitCloseReason.AdmissionInvalidated, applied.State.CloseReason);
    }

    [Fact]
    public async Task TicketBackedIngress_StopsRemoteFactsAtAdmissionExpiryAndWillNotReadAnotherFrame()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddMilliseconds(2));
        var ingress = fixture.CreateTicketBackedIngress(ticket, [0, 1, 1, 2, 3]);
        using var pair = OverlayBridgeVirtualCircuitStream.CreatePair();
        await OpenAsync(ingress, pair, fixture, ticket.Ticket);

        await OverlayBridgePublicationFrameProtocol.WriteAsync(pair.First, fixture.Publication);
        var accepted = await ingress.ReadNextAsync(pair.Second);
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.AdmissionCompleted, accepted.Outcome);
        Assert.True(accepted.Pipeline.FuelInput.IsAvailable);

        var stillCurrent = ingress.Observe();
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.ObservationCompleted, stillCurrent.Outcome);
        Assert.True(stillCurrent.Pipeline.FuelInput.IsAvailable);

        var expired = ingress.Observe();
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.AdmissionExpired, expired.Outcome);
        Assert.Equal(OverlayBridgeReceiverIngressPhase.Closed, expired.Phase);
        Assert.Equal(
            OverlayBridgeReceiverTerminalReason.CircuitAdmissionExpired,
            expired.Pipeline.ReceiverState.ActiveTeamCar.TerminalReason);
        Assert.False(expired.Pipeline.FuelInput.IsAvailable);

        var nextPublication = OverlayBridgePairedStreamFixtures.WithHeader(
            fixture.Publication,
            fixture.Publication.Header with { Sequence = fixture.Publication.Header.Sequence + 1 });
        await OverlayBridgePublicationFrameProtocol.WriteAsync(pair.First, nextPublication);
        var late = await ingress.ReadNextAsync(pair.Second);
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.RejectedHandshakeRequired, late.Outcome);
        Assert.False(late.Pipeline.FuelInput.IsAvailable);
    }

    [Fact]
    public async Task TicketBackedIngress_AcceptsOnlyAnExactVerifiedLifecycleSignalThenClosesTheCircuit()
    {
        using var fixture = AdmissionFixture.Create();
        var ticket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30));
        var ingress = fixture.CreateTicketBackedIngress(ticket, [0, 1, 2]);
        using var pair = OverlayBridgeVirtualCircuitStream.CreatePair();
        await OpenAsync(ingress, pair, fixture, ticket.Ticket);
        await OverlayBridgePublicationFrameProtocol.WriteAsync(pair.First, fixture.Publication);
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.AdmissionCompleted, (await ingress.ReadNextAsync(pair.Second)).Outcome);

        var otherTicket = fixture.CreateSignedTicket(
            OverlayBridgeProtocolVersion.Current,
            fixture.Now.AddSeconds(30),
            admissionId: Guid.Parse("a1a165a5-8de4-4d07-82ca-0418bf2f6804"));
        var wrongSignal = OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
            otherTicket.Ticket,
            OverlayBridgeCircuitAdmissionTerminalReason.Revoked,
            resultingPolicyEpoch: fixture.SignedPolicy.Policy.PolicyEpoch + 1);
        var rejected = ingress.ApplyVerifiedAdmissionLifecycle(wrongSignal);
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.RejectedAdmissionLifecycle, rejected.Outcome);
        Assert.True(rejected.Pipeline.FuelInput.IsAvailable);

        var signal = OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
            ticket.Ticket,
            OverlayBridgeCircuitAdmissionTerminalReason.PolicySuperseded,
            resultingPolicyEpoch: fixture.SignedPolicy.Policy.PolicyEpoch + 1);
        var closed = ingress.ApplyVerifiedAdmissionLifecycle(signal);

        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.AdmissionLifecycleCompleted, closed.Outcome);
        Assert.Equal(OverlayBridgeReceiverIngressPhase.Closed, closed.Phase);
        Assert.Equal(
            OverlayBridgeReceiverTerminalReason.CircuitPolicySuperseded,
            closed.Pipeline.ReceiverState.ActiveTeamCar.TerminalReason);
        Assert.False(closed.Pipeline.FuelInput.IsAvailable);
    }

    private static async Task OpenAsync(
        OverlayBridgeAuthenticatedReceiverIngress ingress,
        OverlayBridgeVirtualCircuitPair pair,
        AdmissionFixture fixture,
        OverlayBridgeCircuitAdmissionTicket ticket)
    {
        var receiverHandshake = ingress.EstablishAsync(pair.Second);
        var publisherHandshake = OverlayBridgeChannelHelloHandshake.ExchangeAsync(
            pair.First,
            fixture.CreatePublisherHelloBinding(ticket),
            new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8));
        await Task.WhenAll(receiverHandshake, publisherHandshake);
        Assert.True((await receiverHandshake).IsAccepted);
        Assert.True((await publisherHandshake).IsAccepted);
    }

    private sealed class AdmissionFixture : IDisposable
    {
        private readonly ECDsa ownerKey;
        private readonly ECDsa publisherKey;
        private readonly ECDsa viewerKey;
        private readonly ECDsa authorityKey;

        private AdmissionFixture(
            ECDsa ownerKey,
            ECDsa publisherKey,
            ECDsa viewerKey,
            ECDsa authorityKey,
            OverlayBridgeDeviceIdentity ownerIdentity,
            OverlayBridgeDeviceIdentity publisherIdentity,
            OverlayBridgeDeviceIdentity viewerIdentity,
            OverlayBridgeSignedRoomPolicy signedPolicy,
            OverlayBridgeCircuitAdmissionAuthorityKey authority,
            OverlayBridgeCircuitAdmissionSigner signer,
            OverlayBridgeSignedCircuitAdmissionVerifier verifier,
            OverlayBridgeSectorPublication publication,
            DateTimeOffset now)
        {
            this.ownerKey = ownerKey;
            this.publisherKey = publisherKey;
            this.viewerKey = viewerKey;
            this.authorityKey = authorityKey;
            OwnerIdentity = ownerIdentity;
            PublisherIdentity = publisherIdentity;
            ViewerIdentity = viewerIdentity;
            SignedPolicy = signedPolicy;
            Authority = authority;
            Signer = signer;
            Verifier = verifier;
            Publication = publication;
            Now = now;
        }

        public OverlayBridgeDeviceIdentity OwnerIdentity { get; }
        public OverlayBridgeDeviceIdentity PublisherIdentity { get; }
        public OverlayBridgeDeviceIdentity ViewerIdentity { get; }
        public OverlayBridgeSignedRoomPolicy SignedPolicy { get; }
        public OverlayBridgeCircuitAdmissionAuthorityKey Authority { get; }
        public OverlayBridgeCircuitAdmissionSigner Signer { get; }
        public OverlayBridgeSignedCircuitAdmissionVerifier Verifier { get; }
        public OverlayBridgeSectorPublication Publication { get; }
        public DateTimeOffset Now { get; }

        public static AdmissionFixture Create()
        {
            var publication = OverlayBridgePairedStreamFixtures.CreateRemoteCurrentWithOffCarReceiver()
                .Steps
                .Single(step => step.Kind == OverlayBridgePairedStreamStepKind.JoinSnapshot)
                .Publication!;
            var now = DateTimeOffset.Parse("2026-07-19T12:00:00Z");
            var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publisherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var viewerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var authorityKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var ownerIdentity = OverlayBridgeDeviceIdentity.Create("admission-owner-a", ownerKey.ExportSubjectPublicKeyInfo());
            var publisherIdentity = OverlayBridgeDeviceIdentity.Create(publication.Header.PublisherDeviceId, publisherKey.ExportSubjectPublicKeyInfo());
            var viewerIdentity = OverlayBridgeDeviceIdentity.Create("admission-viewer-a", viewerKey.ExportSubjectPublicKeyInfo());
            var policy = new OverlayBridgeRoomPolicy(
                publication.Header.RoomId,
                "admission-room-instance-a",
                7,
                OverlayBridgeDevicePolicyBinding.FromIdentity(ownerIdentity),
                now.AddMinutes(-1),
                now.AddHours(1),
                [
                    new OverlayBridgeApprovedDevice(
                        OverlayBridgeDevicePolicyBinding.FromIdentity(publisherIdentity),
                        OverlayBridgeMemberRole.TeamMember,
                        OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities),
                    new OverlayBridgeApprovedDevice(
                        OverlayBridgeDevicePolicyBinding.FromIdentity(viewerIdentity),
                        OverlayBridgeMemberRole.ViewOnly,
                        OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities)
                ]);
            var signedPolicy = new OverlayBridgeRoomPolicySigner(ownerIdentity, ownerKey).Sign(policy);
            var authority = OverlayBridgeCircuitAdmissionAuthorityKey.Create(
                "admission-authority-a",
                authorityKey.ExportSubjectPublicKeyInfo());
            var signer = new OverlayBridgeCircuitAdmissionSigner(authority, authorityKey);
            var verifier = new OverlayBridgeSignedCircuitAdmissionVerifier(
                authority,
                new ExactCurrentPolicyAuthority(signedPolicy, ownerIdentity),
                new OverlayBridgeCircuitAdmissionEndpointClaimRegistry());
            return new AdmissionFixture(
                ownerKey,
                publisherKey,
                viewerKey,
                authorityKey,
                ownerIdentity,
                publisherIdentity,
                viewerIdentity,
                signedPolicy,
                authority,
                signer,
                verifier,
                publication,
                now);
        }

        public OverlayBridgeSignedCircuitAdmissionTicket CreateSignedTicket(
            OverlayBridgeProtocolVersion negotiatedProtocolVersion,
            DateTimeOffset expiresAtUtc,
            Guid? admissionId = null)
        {
            var ticket = new OverlayBridgeCircuitAdmissionTicket(
                Authority.KeyId,
                admissionId ?? Guid.Parse("8eb7fefc-9630-4cf8-a9fa-23e6c9255e49"),
                negotiatedProtocolVersion,
                new OverlayBridgeRelayCircuitScope(
                    Publication.Header.RoomId,
                    "admission-room-instance-a",
                    Publication.Header.StreamId),
                Publication.Header.Session,
                SignedPolicy.PolicyHashSha256.Span,
                SignedPolicy.Policy.PolicyEpoch,
                PublisherIdentity,
                OverlayBridgeMemberRole.TeamMember,
                ViewerIdentity,
                OverlayBridgeMemberRole.ViewOnly,
                OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities,
                Publication.Header.PublisherLeaseId,
                Publication.Header.PublisherLeaseEpoch,
                Publication.Header.PublicationEpoch,
                Guid.Parse("0caa1a9a-65be-45da-bac4-a65f2a654a6a"),
                SHA256.HashData("admission-circuit-nonce"u8),
                Now.AddSeconds(-1),
                expiresAtUtc);
            return Signer.Sign(ticket);
        }

        public OverlayBridgeCircuitAdmissionVerificationRequest CreateRequest(
            long observedMonotonicMilliseconds,
            OverlayBridgeCircuitAdmissionEndpointRole endpointRole = OverlayBridgeCircuitAdmissionEndpointRole.Viewer) => new(
            SignedPolicy,
            OwnerIdentity,
            PublisherIdentity,
            ViewerIdentity,
            Now,
            observedMonotonicMilliseconds,
            "admission-clock-a",
            endpointRole);

        public OverlayBridgeAuthenticatedReceiverIngress CreateTicketBackedIngress(
            OverlayBridgeSignedCircuitAdmissionTicket ticket,
            IEnumerable<long> clockReadings)
        {
            var created = OverlayBridgeAuthenticatedReceiverIngress.TryCreate(
                ticket,
                Verifier,
                CreateRequest(observedMonotonicMilliseconds: 0),
                new DeterministicReceiverClock(Now, "admission-clock-a", clockReadings),
                new OverlayBridgeActiveTeamCarFreshnessPolicy(
                    CurrentMaximumAge: TimeSpan.FromSeconds(5),
                    HeldMaximumAge: TimeSpan.FromSeconds(15)),
                new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8),
                out var ingress,
                out var error);
            Assert.True(created, error.ToString());
            return Assert.IsType<OverlayBridgeAuthenticatedReceiverIngress>(ingress);
        }

        public OverlayBridgeChannelHelloExpectedBinding CreatePublisherHelloBinding(
            OverlayBridgeCircuitAdmissionTicket ticket) => new(
            ticket.NegotiatedProtocolVersion,
            ticket.Scope.RoomId,
            ticket.Scope.StreamId,
            ticket.Session,
            ticket.OwnerPolicyHash,
            ticket.OwnerPolicyEpoch,
            ticket.PublisherLeaseId,
            ticket.PublisherLeaseEpoch,
            OverlayBridgeChannelEndpointRole.Publisher,
            ticket.CircuitId,
            ticket.CircuitNonce,
            ticket.GrantedCapabilities);

        public void Dispose()
        {
            ownerKey.Dispose();
            publisherKey.Dispose();
            viewerKey.Dispose();
            authorityKey.Dispose();
        }
    }

    private sealed class ExactCurrentPolicyAuthority(
        OverlayBridgeSignedRoomPolicy current,
        OverlayBridgeDeviceIdentity owner) : IOverlayBridgeCurrentRoomPolicyAuthority
    {
        public bool IsExactCurrentPolicy(
            OverlayBridgeSignedRoomPolicy? candidate,
            OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
            DateTimeOffset verifiedAtUtc) =>
            candidate is not null
            && expectedOwnerIdentity is not null
            && owner.MatchesPresentedSubjectPublicKeyInfo(
                expectedOwnerIdentity.DeviceId,
                expectedOwnerIdentity.SubjectPublicKeyInfo.Span)
            && verifiedAtUtc != default
            && CryptographicOperations.FixedTimeEquals(
                current.PolicyHashSha256.Span,
                candidate.PolicyHashSha256.Span)
            && CryptographicOperations.FixedTimeEquals(
                current.Signature.Span,
                candidate.Signature.Span);
    }

    private sealed class RejectingCurrentPolicyAuthority : IOverlayBridgeCurrentRoomPolicyAuthority
    {
        public bool IsExactCurrentPolicy(
            OverlayBridgeSignedRoomPolicy? candidate,
            OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
            DateTimeOffset verifiedAtUtc) => false;
    }

    private sealed class DeterministicReceiverClock : IOverlayBridgeReceiverClock
    {
        private readonly DateTimeOffset originUtc;
        private readonly Queue<long> readings;
        private long lastReading;

        public DeterministicReceiverClock(DateTimeOffset originUtc, string clockId, IEnumerable<long> readings)
        {
            this.originUtc = originUtc;
            ClockId = clockId;
            this.readings = new Queue<long>(readings);
        }

        public string ClockId { get; }

        public OverlayBridgeReceiverClockReading Read()
        {
            if (readings.TryDequeue(out var next))
            {
                lastReading = next;
            }

            return new OverlayBridgeReceiverClockReading(lastReading, originUtc.AddMilliseconds(lastReading));
        }
    }
}
