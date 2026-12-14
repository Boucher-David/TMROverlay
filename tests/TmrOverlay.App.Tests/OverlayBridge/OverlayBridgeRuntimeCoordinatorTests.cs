using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using TmrOverlay.App.OverlayBridge;
using TmrOverlay.App.Telemetry;
using TmrOverlay.App.Tests.OverlayBridge.Fixtures;
using TmrOverlay.Core.Fuel;
using TmrOverlay.Core.History;
using TmrOverlay.Core.OverlayBridge;
using TmrOverlay.Core.OverlayBridge.Relay;
using TmrOverlay.Core.Overlays;
using TmrOverlay.Core.Telemetry.Live;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeRuntimeCoordinatorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-07-19T12:00:00Z");

    [Fact]
    public async Task StartWithoutAnAuthenticatedAttachment_DoesNotReadTelemetryOrExposeRemoteFuel()
    {
        using var coordinator = new OverlayBridgeRuntimeCoordinator(
            new LiveTelemetryStore(),
            NullLogger<OverlayBridgeRuntimeCoordinator>.Instance);

        await coordinator.StartAsync(CancellationToken.None);
        await coordinator.ObservePublisherOnceAsync();

        Assert.False(coordinator.ObserveFuelInput(Now).IsAvailable);

        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Resolve_LocalEligibleFuelNeverConsultsRemoteBridgeInput()
    {
        var local = SessionPreviewTelemetryFixtures.Build(OverlaySessionKind.Race, Now, generation: 1);
        var remote = new ThrowingFuelInputSource();

        var resolved = OverlayBridgeFuelStrategyModelResolver.Resolve(
            local,
            Now,
            SessionHistoryLookupResult.Empty,
            remote);

        Assert.True(resolved.IsAvailable);
        Assert.NotNull(resolved.Strategy);
        Assert.Equal(0, remote.ReadCalls);
    }

    [Fact]
    public async Task AuthenticatedIngress_StoresOnlyCurrentFuelAndRevocationOrExpiryMakesItUnavailableForFuel()
    {
        using var fixture = ReceiverCircuitFixture.Create();
        using var coordinator = new OverlayBridgeRuntimeCoordinator(
            new LiveTelemetryStore(),
            NullLogger<OverlayBridgeRuntimeCoordinator>.Instance);
        using var receiver = coordinator.AttachAuthenticatedReceiverIngress(fixture.CreateIngress());
        using var pair = OverlayBridgeVirtualCircuitStream.CreatePair();

        var receiverHandshake = receiver.EstablishAsync(pair.Second);
        var publisherHandshake = OverlayBridgeChannelHelloHandshake.ExchangeAsync(
            pair.First,
            fixture.CreatePublisherHelloBinding(),
            new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8));
        await Task.WhenAll(receiverHandshake, publisherHandshake);
        Assert.True((await receiverHandshake).IsAccepted);
        Assert.True((await publisherHandshake).IsAccepted);

        await OverlayBridgePublicationFrameProtocol.WriteAsync(pair.First, fixture.Publication);
        var admitted = await receiver.ReadNextAsync(pair.Second);
        Assert.Equal(OverlayBridgeReceiverIngressFrameOutcome.AdmissionCompleted, admitted.Outcome);
        Assert.True(coordinator.ObserveFuelInput(Now).IsAvailable);
        Assert.True(coordinator.RequiresFuelRefresh);

        // Core still checks the receipt timestamp against the current caller time. The app host
        // only retained a source-neutral projection, so it cannot extend this five-second window.
        var expired = OverlayBridgeFuelStrategyModelResolver.Resolve(
            LiveTelemetrySnapshot.Empty,
            Now.AddSeconds(6),
            SessionHistoryLookupResult.Empty,
            coordinator);
        Assert.False(expired.IsAvailable);
        Assert.False(coordinator.ObserveFuelInput(Now.AddSeconds(6)).IsAvailable);
        Assert.False(coordinator.RequiresFuelRefresh);

        receiver.InvalidateFromAuthenticatedLifecycle(OverlayBridgeReceiverTerminalReason.Revoked);
        Assert.False(coordinator.ObserveFuelInput(Now.AddSeconds(6)).IsAvailable);
    }

    [Fact]
    public async Task Stop_CancelsAnOutstandingReceiverReadInsteadOfOnlyDroppingTheIngressReference()
    {
        using var fixture = ReceiverCircuitFixture.Create();
        using var coordinator = new OverlayBridgeRuntimeCoordinator(
            new LiveTelemetryStore(),
            NullLogger<OverlayBridgeRuntimeCoordinator>.Instance);
        using var receiver = coordinator.AttachAuthenticatedReceiverIngress(fixture.CreateIngress());
        using var pair = OverlayBridgeVirtualCircuitStream.CreatePair();

        var receiverHandshake = receiver.EstablishAsync(pair.Second);
        var publisherHandshake = OverlayBridgeChannelHelloHandshake.ExchangeAsync(
            pair.First,
            fixture.CreatePublisherHelloBinding(),
            new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8));
        await Task.WhenAll(receiverHandshake, publisherHandshake);
        Assert.True((await receiverHandshake).IsAccepted);

        var pendingRead = receiver.ReadNextAsync(pair.Second);
        await Task.Yield();

        await coordinator.StopAsync(CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await pendingRead.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    private sealed class ThrowingFuelInputSource : IOverlayBridgeFuelInputSource
    {
        public int ReadCalls { get; private set; }

        public bool RequiresFuelRefresh => false;

        public FuelTeamCarInputProjectionResult ObserveFuelInput(DateTimeOffset observedAtUtc)
        {
            ReadCalls++;
            throw new InvalidOperationException("A local in-car Fuel calculation must not inspect remote Bridge data.");
        }
    }

    private sealed class ReceiverCircuitFixture : IDisposable
    {
        private readonly ECDsa _ownerKey;
        private readonly ECDsa _publisherKey;
        private readonly ECDsa _viewerKey;

        private ReceiverCircuitFixture(
            ECDsa ownerKey,
            ECDsa publisherKey,
            ECDsa viewerKey,
            OverlayBridgeDeviceIdentity ownerIdentity,
            OverlayBridgeDeviceIdentity publisherIdentity,
            OverlayBridgeDeviceIdentity viewerIdentity,
            OverlayBridgeSignedRoomPolicy signedPolicy,
            OverlayBridgeRelayAuthenticatedCircuitBinding circuitBinding,
            OverlayBridgeSectorPublication publication)
        {
            _ownerKey = ownerKey;
            _publisherKey = publisherKey;
            _viewerKey = viewerKey;
            OwnerIdentity = ownerIdentity;
            PublisherIdentity = publisherIdentity;
            ViewerIdentity = viewerIdentity;
            SignedPolicy = signedPolicy;
            CircuitBinding = circuitBinding;
            Publication = publication;
        }

        public OverlayBridgeDeviceIdentity OwnerIdentity { get; }
        public OverlayBridgeDeviceIdentity PublisherIdentity { get; }
        public OverlayBridgeDeviceIdentity ViewerIdentity { get; }
        public OverlayBridgeSignedRoomPolicy SignedPolicy { get; }
        public OverlayBridgeRelayAuthenticatedCircuitBinding CircuitBinding { get; }
        public OverlayBridgeSectorPublication Publication { get; }

        public static ReceiverCircuitFixture Create()
        {
            var publication = OverlayBridgePairedStreamFixtures.CreateRemoteCurrentWithOffCarReceiver()
                .Steps
                .Single(step => step.Kind == OverlayBridgePairedStreamStepKind.JoinSnapshot)
                .Publication!;
            var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publisherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var viewerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var ownerIdentity = OverlayBridgeDeviceIdentity.Create("runtime-owner", ownerKey.ExportSubjectPublicKeyInfo());
            var publisherIdentity = OverlayBridgeDeviceIdentity.Create(
                publication.Header.PublisherDeviceId,
                publisherKey.ExportSubjectPublicKeyInfo());
            var viewerIdentity = OverlayBridgeDeviceIdentity.Create("runtime-viewer", viewerKey.ExportSubjectPublicKeyInfo());
            var policy = new OverlayBridgeRoomPolicy(
                publication.Header.RoomId,
                "runtime-room-instance",
                policyEpoch: 7,
                OverlayBridgeDevicePolicyBinding.FromIdentity(ownerIdentity),
                Now.AddMinutes(-1),
                Now.AddHours(1),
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
            var circuitBinding = new OverlayBridgeRelayAuthenticatedCircuitBinding(
                Guid.Parse("f7cf3fa5-5496-4f40-8c48-51dafc31b9d7"),
                new OverlayBridgeRelayCircuitScope(
                    publication.Header.RoomId,
                    "runtime-room-instance",
                    publication.Header.StreamId),
                publication.Header.Session,
                publisherIdentity.DeviceId,
                viewerIdentity.DeviceId,
                signedPolicy.PolicyHash,
                policy.PolicyEpoch,
                Convert.ToHexString(SHA256.HashData("runtime-bridge-circuit"u8)),
                publication.Header.PublisherLeaseId,
                publication.Header.PublisherLeaseEpoch,
                publication.Header.PublicationEpoch,
                OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities,
                expiresAtMonotonicMilliseconds: 60_000);
            return new ReceiverCircuitFixture(
                ownerKey,
                publisherKey,
                viewerKey,
                ownerIdentity,
                publisherIdentity,
                viewerIdentity,
                signedPolicy,
                circuitBinding,
                publication);
        }

        public OverlayBridgeAuthenticatedReceiverIngress CreateIngress()
        {
            var created = OverlayBridgeAuthenticatedReceiverIngress.TryCreate(
                CircuitBinding,
                SignedPolicy,
                OwnerIdentity,
                PublisherIdentity,
                ViewerIdentity,
                Now,
                new DeterministicReceiverClock(Now),
                new OverlayBridgeActiveTeamCarFreshnessPolicy(
                    CurrentMaximumAge: TimeSpan.FromSeconds(5),
                    HeldMaximumAge: TimeSpan.FromSeconds(15)),
                new OverlayBridgeChannelNonceReplayCache(maximumEntries: 8),
                out var ingress,
                out var error);
            Assert.True(created, error.ToString());
            return Assert.IsType<OverlayBridgeAuthenticatedReceiverIngress>(ingress);
        }

        public OverlayBridgeChannelHelloExpectedBinding CreatePublisherHelloBinding() => new(
            OverlayBridgeProtocolVersion.Current,
            CircuitBinding.Scope.RoomId,
            CircuitBinding.Scope.StreamId,
            CircuitBinding.Session,
            SignedPolicy.PolicyHashSha256,
            CircuitBinding.OwnerPolicyEpoch,
            CircuitBinding.PublisherLeaseId,
            CircuitBinding.PublisherLeaseEpoch,
            OverlayBridgeChannelEndpointRole.Publisher,
            CircuitBinding.CircuitId,
            Convert.FromHexString(CircuitBinding.CircuitNonce),
            CircuitBinding.GrantedCapabilities);

        public void Dispose()
        {
            _ownerKey.Dispose();
            _publisherKey.Dispose();
            _viewerKey.Dispose();
        }
    }

    private sealed class DeterministicReceiverClock(DateTimeOffset originUtc) : IOverlayBridgeReceiverClock
    {
        private long _milliseconds;

        public string ClockId => "runtime-coordinator-test-clock";

        public OverlayBridgeReceiverClockReading Read()
        {
            return new OverlayBridgeReceiverClockReading(_milliseconds++, originUtc.AddMilliseconds(_milliseconds - 1));
        }
    }
}
