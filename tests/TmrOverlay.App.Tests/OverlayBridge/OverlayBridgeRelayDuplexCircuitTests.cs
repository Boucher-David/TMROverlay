using System.Security.Cryptography;
using System.Text;
using TmrOverlay.Core.OverlayBridge;
using TmrOverlay.Core.OverlayBridge.Relay;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

/// <summary>
/// Contract tests for the future remote host's two-way opaque relay seam. These tests use only
/// ticket-derived routing identity, a monotonic elapsed clock, verified lifecycle decisions, and
/// arbitrary protected bytes; no test supplies telemetry facts, a decoder, WSS, or Oracle host.
/// </summary>
public sealed class OverlayBridgeRelayDuplexCircuitTests
{
    [Fact]
    public void BidirectionalCircuit_PreservesOrderPerDirectionAndCopiesOpaqueBytes()
    {
        var circuit = CreateCircuit(expiresAtMonotonicMilliseconds: 100);
        var firstPublisherFrame = new byte[] { 0x01, 0x02 };
        var secondPublisherFrame = new byte[] { 0x03 };
        var firstViewerFrame = new byte[] { 0xA1 };
        var secondViewerFrame = new byte[] { 0xA2, 0xA3 };

        var publisherFirst = circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, firstPublisherFrame, 1);
        var publisherSecond = circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, secondPublisherFrame, 2);
        var viewerFirst = circuit.ForwardFromEndpoint(circuit.ViewerEndpoint, firstViewerFrame, 3);
        var viewerSecond = circuit.ForwardFromEndpoint(circuit.ViewerEndpoint, secondViewerFrame, 4);
        firstPublisherFrame[0] = 0xFF;
        firstViewerFrame[0] = 0xFF;

        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.Enqueued, publisherFirst.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.PublisherToViewer,
            publisherFirst.Direction);
        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.Enqueued, viewerFirst.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.ViewerToPublisher,
            viewerFirst.Direction);
        Assert.Equal(2, circuit.State.PublisherToViewer.QueuedFrameCount);
        Assert.Equal(2, circuit.State.ViewerToPublisher.QueuedFrameCount);

        var viewerReceivesFirst = circuit.TryTakeForEndpoint(circuit.ViewerEndpoint, 5);
        var viewerReceivesSecond = circuit.TryTakeForEndpoint(circuit.ViewerEndpoint, 6);
        var publisherReceivesFirst = circuit.TryTakeForEndpoint(circuit.PublisherEndpoint, 7);
        var publisherReceivesSecond = circuit.TryTakeForEndpoint(circuit.PublisherEndpoint, 8);

        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.FrameAvailable, viewerReceivesFirst.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.PublisherToViewer,
            viewerReceivesFirst.Direction);
        Assert.Equal(new byte[] { 0x01, 0x02 }, viewerReceivesFirst.Frame!.CopyProtectedBytes());
        Assert.Equal(new byte[] { 0x03 }, viewerReceivesSecond.Frame!.CopyProtectedBytes());
        Assert.Equal(1, viewerReceivesFirst.Frame.ReceivedAtMonotonicMilliseconds);
        Assert.Equal(2, viewerReceivesSecond.Frame.ReceivedAtMonotonicMilliseconds);

        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.FrameAvailable, publisherReceivesFirst.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.ViewerToPublisher,
            publisherReceivesFirst.Direction);
        Assert.Equal(new byte[] { 0xA1 }, publisherReceivesFirst.Frame!.CopyProtectedBytes());
        Assert.Equal(new byte[] { 0xA2, 0xA3 }, publisherReceivesSecond.Frame!.CopyProtectedBytes());
        Assert.Equal(3, publisherReceivesFirst.Frame.ReceivedAtMonotonicMilliseconds);
        Assert.Equal(4, publisherReceivesSecond.Frame.ReceivedAtMonotonicMilliseconds);

        Assert.Equal(0, circuit.State.PublisherToViewer.QueuedFrameCount);
        Assert.Equal(0, circuit.State.ViewerToPublisher.QueuedFrameCount);
        Assert.Equal(2, circuit.State.LastAcceptedPublisherToViewerReceiptMonotonicMilliseconds);
        Assert.Equal(4, circuit.State.LastAcceptedViewerToPublisherReceiptMonotonicMilliseconds);
    }

    [Fact]
    public void EndpointBindingMismatch_CannotAdvanceTheClockOrReadEitherDirection()
    {
        var circuit = CreateCircuit(expiresAtMonotonicMilliseconds: 100);
        var wrongPublisher = new OverlayBridgeRelayDuplexEndpointBinding(
            circuit.Binding.CircuitId,
            OverlayBridgeRelayDuplexEndpointRole.Publisher,
            "unbound-publisher");
        var wrongViewer = new OverlayBridgeRelayDuplexEndpointBinding(
            Guid.NewGuid(),
            OverlayBridgeRelayDuplexEndpointRole.Viewer,
            circuit.Binding.ViewerDeviceKeyId);

        var rejectedSend = circuit.ForwardFromEndpoint(wrongPublisher, new byte[] { 0x01 }, 99);
        var accepted = circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[] { 0x02 }, 1);
        var rejectedReceive = circuit.TryTakeForEndpoint(wrongViewer, 99);
        var received = circuit.TryTakeForEndpoint(circuit.ViewerEndpoint, 2);

        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.EndpointBindingMismatch, rejectedSend.Outcome);
        Assert.Null(rejectedSend.Direction);
        Assert.Equal(0, rejectedSend.State.LastObservedMonotonicMilliseconds);
        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.Enqueued, accepted.Outcome);
        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.EndpointBindingMismatch, rejectedReceive.Outcome);
        Assert.Null(rejectedReceive.Direction);
        Assert.Equal(1, rejectedReceive.State.LastObservedMonotonicMilliseconds);
        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.FrameAvailable, received.Outcome);
        Assert.Equal(new byte[] { 0x02 }, received.Frame!.CopyProtectedBytes());
    }

    [Fact]
    public void DirectionLimits_EnforceMaxFrameBytesAndFramesThenFailClosedForTheOffendingDirection()
    {
        var circuit = CreateCircuit(
            expiresAtMonotonicMilliseconds: 100,
            publisherToViewer: new OverlayBridgeRelayQueueLimits(
                maximumProtectedFrameBytes: 4,
                maximumQueuedBytes: 4,
                maximumQueuedFrames: 1),
            viewerToPublisher: new OverlayBridgeRelayQueueLimits(
                maximumProtectedFrameBytes: 2,
                maximumQueuedBytes: 4,
                maximumQueuedFrames: 2));

        var oversized = circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[5], 1);
        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.ProtectedFrameTooLarge, oversized.Outcome);
        Assert.False(oversized.State.IsClosed);
        Assert.Equal(0, oversized.State.PublisherToViewer.QueuedBytes);

        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            circuit.ForwardFromEndpoint(circuit.ViewerEndpoint, new byte[] { 0xA1 }, 2).Outcome);
        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[4], 3).Outcome);
        var overflow = circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[] { 0x02 }, 4);

        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.DirectionDisconnectedForBackpressure, overflow.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.PublisherToViewer,
            overflow.Direction);
        Assert.Equal(
            OverlayBridgeRelayDuplexCircuitCloseReason.PublisherToViewerBackpressure,
            overflow.State.CloseReason);
        AssertQueuesCleared(overflow.State);
        Assert.Equal(
            OverlayBridgeRelayDuplexReceiveOutcome.CircuitClosed,
            circuit.TryTakeForEndpoint(circuit.PublisherEndpoint, 5).Outcome);

        var reverseCircuit = CreateCircuit(
            expiresAtMonotonicMilliseconds: 100,
            publisherToViewer: new OverlayBridgeRelayQueueLimits(4, 8, 2),
            viewerToPublisher: new OverlayBridgeRelayQueueLimits(2, 2, 1));
        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            reverseCircuit.ForwardFromEndpoint(reverseCircuit.PublisherEndpoint, new byte[] { 0x11 }, 1).Outcome);
        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            reverseCircuit.ForwardFromEndpoint(reverseCircuit.ViewerEndpoint, new byte[] { 0x22, 0x23 }, 2).Outcome);
        var reverseOverflow = reverseCircuit.ForwardFromEndpoint(reverseCircuit.ViewerEndpoint, new byte[] { 0x24 }, 3);

        Assert.Equal(OverlayBridgeRelayDuplexForwardOutcome.DirectionDisconnectedForBackpressure, reverseOverflow.Outcome);
        Assert.Equal<OverlayBridgeRelayDuplexDirection?>(
            OverlayBridgeRelayDuplexDirection.ViewerToPublisher,
            reverseOverflow.Direction);
        Assert.Equal(
            OverlayBridgeRelayDuplexCircuitCloseReason.ViewerToPublisherBackpressure,
            reverseOverflow.State.CloseReason);
        AssertQueuesCleared(reverseOverflow.State);
    }

    [Fact]
    public void MonotonicTimeRegression_DoesNotConsumeOrDiscardProtectedFrames()
    {
        var circuit = CreateCircuit(expiresAtMonotonicMilliseconds: 100);

        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[] { 0x07 }, 10).Outcome);
        var regressed = circuit.TryTakeForEndpoint(circuit.ViewerEndpoint, 9);
        var recovered = circuit.TryTakeForEndpoint(circuit.ViewerEndpoint, 10);

        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.MonotonicTimeRegression, regressed.Outcome);
        Assert.Equal(10, regressed.State.LastObservedMonotonicMilliseconds);
        Assert.Equal(1, regressed.State.PublisherToViewer.QueuedBytes);
        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.FrameAvailable, recovered.Outcome);
        Assert.Equal(new byte[] { 0x07 }, recovered.Frame!.CopyProtectedBytes());
    }

    [Fact]
    public void ExpiryRevocationAndExplicitClose_DiscardBothDirections()
    {
        var expired = CreateCircuit(expiresAtMonotonicMilliseconds: 20);
        EnqueueBothDirections(expired);
        var expiry = expired.TryTakeForEndpoint(expired.ViewerEndpoint, 20);

        Assert.Equal(OverlayBridgeRelayDuplexReceiveOutcome.CircuitExpired, expiry.Outcome);
        Assert.Equal(OverlayBridgeRelayDuplexCircuitCloseReason.Expired, expiry.State.CloseReason);
        AssertQueuesCleared(expiry.State);

        var ticketDerived = CreateTicketDerivedCircuit(expiresAtMonotonicMilliseconds: 100);
        EnqueueBothDirections(ticketDerived.Circuit);
        var revocation = ticketDerived.Circuit.ApplyVerifiedAdmissionLifecycle(
            OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal.Create(
                ticketDerived.Ticket,
                OverlayBridgeCircuitAdmissionTerminalReason.Revoked,
                ticketDerived.Circuit.Binding.OwnerPolicyEpoch + 1));

        Assert.True(revocation.IsApplied);
        Assert.Equal(OverlayBridgeRelayDuplexCircuitCloseReason.AdmissionInvalidated, revocation.State.CloseReason);
        AssertQueuesCleared(revocation.State);
        Assert.Equal(
            OverlayBridgeRelayDuplexReceiveOutcome.CircuitClosed,
            ticketDerived.Circuit.TryTakeForEndpoint(ticketDerived.Circuit.PublisherEndpoint, 3).Outcome);

        var explicitlyClosed = CreateCircuit(expiresAtMonotonicMilliseconds: 100);
        EnqueueBothDirections(explicitlyClosed);
        var explicitState = explicitlyClosed.CloseExplicitly();

        Assert.Equal(OverlayBridgeRelayDuplexCircuitCloseReason.Explicit, explicitState.CloseReason);
        AssertQueuesCleared(explicitState);
        Assert.Equal(
            OverlayBridgeRelayDuplexReceiveOutcome.CircuitClosed,
            explicitlyClosed.TryTakeForEndpoint(explicitlyClosed.ViewerEndpoint, 3).Outcome);
    }

    private static OverlayBridgeRelayDuplexCircuit CreateCircuit(
        long expiresAtMonotonicMilliseconds,
        OverlayBridgeRelayQueueLimits? publisherToViewer = null,
        OverlayBridgeRelayQueueLimits? viewerToPublisher = null)
    {
        var binding = new OverlayBridgeRelayAuthenticatedCircuitBinding(
            circuitId: Guid.NewGuid(),
            scope: new OverlayBridgeRelayCircuitScope(
                roomId: "duplex-room-a",
                roomInstanceId: "duplex-room-instance-a",
                streamId: "duplex-team-car-a"),
            session: new OverlayBridgeSessionBinding(
                SessionId: "duplex-session-a",
                SessionEpoch: 3,
                TrackKey: "duplex-track-a",
                TeamCarKey: "duplex-team-car-a"),
            publisherDeviceKeyId: "duplex-publisher-a",
            viewerDeviceKeyId: "duplex-viewer-a",
            ownerPolicyHash: HashHex("duplex-owner-policy-a"),
            ownerPolicyEpoch: 4,
            circuitNonce: HashHex($"duplex-circuit-nonce-{Guid.NewGuid():N}"),
            publisherLeaseId: "duplex-publisher-lease-a",
            publisherLeaseEpoch: 2,
            publicationEpoch: 5,
            grantedCapabilities: OverlayBridgeCapability.ActiveTeamCar,
            expiresAtMonotonicMilliseconds: expiresAtMonotonicMilliseconds,
            admissionId: Guid.NewGuid());

        return new OverlayBridgeRelayDuplexCircuit(
            binding,
            new OverlayBridgeRelayDuplexQueueLimits(
                publisherToViewer ?? new OverlayBridgeRelayQueueLimits(8, 32, 4),
                viewerToPublisher ?? new OverlayBridgeRelayQueueLimits(8, 32, 4)));
    }

    private static TicketDerivedCircuit CreateTicketDerivedCircuit(long expiresAtMonotonicMilliseconds)
    {
        using var publisherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var viewerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publisherIdentity = OverlayBridgeDeviceIdentity.Create(
            "duplex-ticket-publisher-a",
            publisherKey.ExportSubjectPublicKeyInfo());
        var viewerIdentity = OverlayBridgeDeviceIdentity.Create(
            "duplex-ticket-viewer-a",
            viewerKey.ExportSubjectPublicKeyInfo());
        var now = DateTimeOffset.Parse("2026-07-19T12:00:00Z");
        var ticket = new OverlayBridgeCircuitAdmissionTicket(
            authorityKeyId: "duplex-authority-a",
            admissionId: Guid.NewGuid(),
            negotiatedProtocolVersion: OverlayBridgeProtocolVersion.Current,
            scope: new OverlayBridgeRelayCircuitScope(
                "duplex-ticket-room-a",
                "duplex-ticket-room-instance-a",
                "duplex-ticket-stream-a"),
            session: new OverlayBridgeSessionBinding(
                SessionId: "duplex-ticket-session-a",
                SessionEpoch: 7,
                TrackKey: "duplex-ticket-track-a",
                TeamCarKey: "duplex-ticket-team-car-a"),
            ownerPolicyHash: SHA256.HashData("duplex-ticket-owner-policy"u8),
            ownerPolicyEpoch: 7,
            publisherIdentity: publisherIdentity,
            publisherRole: OverlayBridgeMemberRole.TeamMember,
            viewerIdentity: viewerIdentity,
            viewerRole: OverlayBridgeMemberRole.ViewOnly,
            grantedCapabilities: OverlayBridgeCapability.ActiveTeamCar,
            publisherLeaseId: "duplex-ticket-publisher-lease-a",
            publisherLeaseEpoch: 2,
            publicationEpoch: 3,
            circuitId: Guid.NewGuid(),
            circuitNonce: SHA256.HashData("duplex-ticket-circuit-nonce"u8),
            issuedAtUtc: now.AddMinutes(-1),
            expiresAtUtc: now.AddMinutes(1));
        var circuit = new OverlayBridgeRelayDuplexCircuit(
            ticket.ToRelayCircuitBinding(expiresAtMonotonicMilliseconds),
            new OverlayBridgeRelayDuplexQueueLimits(
                new OverlayBridgeRelayQueueLimits(8, 32, 4),
                new OverlayBridgeRelayQueueLimits(8, 32, 4)));

        return new TicketDerivedCircuit(ticket, circuit);
    }

    private static void EnqueueBothDirections(OverlayBridgeRelayDuplexCircuit circuit)
    {
        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            circuit.ForwardFromEndpoint(circuit.PublisherEndpoint, new byte[] { 0x31 }, 1).Outcome);
        Assert.Equal(
            OverlayBridgeRelayDuplexForwardOutcome.Enqueued,
            circuit.ForwardFromEndpoint(circuit.ViewerEndpoint, new byte[] { 0x41 }, 2).Outcome);
    }

    private static void AssertQueuesCleared(OverlayBridgeRelayDuplexCircuitState state)
    {
        Assert.Equal(0, state.PublisherToViewer.QueuedFrameCount);
        Assert.Equal(0, state.PublisherToViewer.QueuedBytes);
        Assert.Equal(0, state.ViewerToPublisher.QueuedFrameCount);
        Assert.Equal(0, state.ViewerToPublisher.QueuedBytes);
    }

    private static string HashHex(string value) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record TicketDerivedCircuit(
        OverlayBridgeCircuitAdmissionTicket Ticket,
        OverlayBridgeRelayDuplexCircuit Circuit);
}
