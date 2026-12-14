using System.Security.Cryptography;
using TmrOverlay.Core.OverlayBridge;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeRoomAuthorityTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 18, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan PolicyLifetime = TimeSpan.FromHours(4);

    [Fact]
    public void OpenOrCreate_RestoresCurrentSignedAuthorityAndRejectsStalePolicyAfterRestart()
    {
        using var owner = CreateParticipant("owner");
        using var viewer = CreateParticipant("viewer");
        var repository = new InMemoryRepository();
        var opened = Open(repository, owner);
        var authority = Assert.IsType<OverlayBridgeDurableRoomAuthority>(opened.Authority);
        Assert.True(opened.IsSuccess);
        Assert.True(opened.Created);
        var initialPolicy = authority.CurrentPolicy;

        var invite = authority.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var pending = authority.RedeemViewerInvite(invite.Token, viewer.Identity, Now.AddMinutes(1));
        var approval = authority.Approve(
            pending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.TeamMember,
            Now.AddMinutes(2),
            PolicyLifetime,
            out var approvalPersistenceError);
        Assert.True(approval.IsApproved);
        Assert.Equal(OverlayBridgeRoomAuthorityMutationError.None, approvalPersistenceError);
        var approvedPolicy = approval.SignedPolicy!;

        var revocation = authority.Revoke(
            viewer.Identity.DeviceId,
            Now.AddMinutes(3),
            PolicyLifetime,
            out var revocationPersistenceError);
        Assert.True(revocation.IsRevoked);
        Assert.Equal(OverlayBridgeRoomAuthorityMutationError.None, revocationPersistenceError);
        var currentPolicy = revocation.SignedPolicy!;
        Assert.Equal(initialPolicy.Policy.PolicyEpoch + 2, currentPolicy.Policy.PolicyEpoch);
        Assert.Equal(currentPolicy.Policy.PolicyEpoch, authority.State.CurrentPolicyEpoch);
        Assert.Equal(currentPolicy.Policy.PolicyEpoch, authority.State.HighestPolicyEpoch);
        Assert.Single(authority.State.RevokedMembers);

        var reopened = Open(repository, owner, Now.AddMinutes(4));
        var recovered = Assert.IsType<OverlayBridgeDurableRoomAuthority>(reopened.Authority);
        Assert.True(reopened.IsSuccess);
        Assert.False(reopened.Created);
        Assert.Equal(currentPolicy.Policy.PolicyEpoch, recovered.State.HighestPolicyEpoch);
        Assert.True(recovered.State.IsCurrentPolicy(currentPolicy, owner.Identity));
        Assert.False(recovered.State.IsCurrentPolicy(approvedPolicy, owner.Identity));
        Assert.False(recovered.State.IsCurrentPolicy(initialPolicy, owner.Identity));
        Assert.False(recovered.TryAuthorizeCurrentDevice(
            viewer.Identity,
            Now.AddMinutes(4),
            out _,
            out var verificationError));
        Assert.Equal(OverlayBridgeRoomPolicyVerificationError.InvalidPolicy, verificationError);
    }

    [Fact]
    public void OpenOrCreate_RefusesOwnerAnchorSubstitutionAndMemberSummaryTampering()
    {
        using var owner = CreateParticipant("owner");
        using var sameIdDifferentKey = CreateParticipant("owner");
        using var viewer = CreateParticipant("viewer");
        var repository = new InMemoryRepository();
        var authority = Assert.IsType<OverlayBridgeDurableRoomAuthority>(Open(repository, owner).Authority);
        var invite = authority.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var pending = authority.RedeemViewerInvite(invite.Token, viewer.Identity, Now);
        Assert.True(authority.Approve(
            pending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.ViewOnly,
            Now.AddMinutes(1),
            PolicyLifetime,
            out _).IsApproved);

        var wrongOwner = OverlayBridgeDurableRoomAuthority.OpenOrCreate(
            repository,
            "room-alpha",
            "instance-alpha",
            new OverlayBridgeRoomPolicySigner(sameIdDifferentKey.Identity, sameIdDifferentKey.Key),
            Now.AddMinutes(2),
            PolicyLifetime);
        Assert.False(wrongOwner.IsSuccess);
        Assert.Equal(OverlayBridgeRoomAuthorityStateError.OwnerTrustAnchorMismatch, wrongOwner.StateError);

        var persisted = Assert.IsType<OverlayBridgeRoomAuthorityState>(repository.State);
        var record = persisted.ToPersistenceRecord();
        repository.State = FromRecord(new OverlayBridgeRoomAuthorityPersistenceRecord
        {
            FormatVersion = record.FormatVersion,
            RoomId = record.RoomId,
            RoomInstanceId = record.RoomInstanceId,
            OwnerDeviceId = record.OwnerDeviceId,
            OwnerSubjectPublicKeyInfo = record.OwnerSubjectPublicKeyInfo,
            CurrentPolicyEpoch = record.CurrentPolicyEpoch,
            HighestPolicyEpoch = record.HighestPolicyEpoch,
            SignedPolicyBytes = record.SignedPolicyBytes,
            SignedPolicySignature = record.SignedPolicySignature,
            ApprovedMembers = [],
            RevokedMembers = record.RevokedMembers
        });

        var tampered = Open(repository, owner, Now.AddMinutes(2));
        Assert.False(tampered.IsSuccess);
        Assert.Equal(OverlayBridgeRoomAuthorityStateError.MemberStateMismatch, tampered.StateError);
    }

    [Fact]
    public void ApprovalPersistenceFailure_RestoresLastDurableAuthorityInsteadOfLeavingTransientMembership()
    {
        using var owner = CreateParticipant("owner");
        using var viewer = CreateParticipant("viewer");
        var repository = new InMemoryRepository();
        var authority = Assert.IsType<OverlayBridgeDurableRoomAuthority>(Open(repository, owner).Authority);
        var originalEpoch = authority.State.CurrentPolicyEpoch;
        var invite = authority.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var pending = authority.RedeemViewerInvite(invite.Token, viewer.Identity, Now);

        repository.FailWrites = true;
        var approval = authority.Approve(
            pending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.TeamMember,
            Now.AddMinutes(1),
            PolicyLifetime,
            out var persistenceError);

        Assert.False(approval.IsApproved);
        Assert.Equal(OverlayBridgePairingRejectionReason.PersistenceFailed, approval.RejectionReason);
        Assert.Equal(OverlayBridgeRoomAuthorityMutationError.PersistenceFailed, persistenceError);
        Assert.Equal(originalEpoch, authority.State.CurrentPolicyEpoch);
        Assert.False(authority.TryAuthorizeCurrentDevice(viewer.Identity, Now.AddMinutes(2), out _, out _));
        Assert.Empty(authority.CurrentPolicy.Policy.ApprovedDevices);
    }

    [Fact]
    public void PublicViewerAuthority_UsesPinnedOwnerSpkiAndRejectsReplacedPolicyWithoutAnOwnerSigner()
    {
        using var owner = CreateParticipant("owner");
        using var viewer = CreateParticipant("viewer");
        using var impostorOwner = CreateParticipant("owner");
        var repository = new InMemoryRepository();
        var ownerAuthority = Assert.IsType<OverlayBridgeDurableRoomAuthority>(Open(repository, owner).Authority);
        var viewerAuthority = new OverlayBridgePublicRoomPolicyAuthority(
            repository,
            "room-alpha",
            "instance-alpha",
            owner.Identity);
        var initialPolicy = ownerAuthority.CurrentPolicy;

        // The viewer-side reader is constructed solely from public room state and the paired
        // Owner SPKI. It has no signer and cannot mutate the authority.
        Assert.True(viewerAuthority.IsExactCurrentPolicy(initialPolicy, owner.Identity, Now.AddMinutes(1)));
        Assert.False(viewerAuthority.IsExactCurrentPolicy(initialPolicy, impostorOwner.Identity, Now.AddMinutes(1)));

        var invite = ownerAuthority.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var pending = ownerAuthority.RedeemViewerInvite(invite.Token, viewer.Identity, Now.AddMinutes(1));
        var approval = ownerAuthority.Approve(
            pending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.ViewOnly,
            Now.AddMinutes(2),
            PolicyLifetime,
            out var persistenceError);

        Assert.True(approval.IsApproved);
        Assert.Equal(OverlayBridgeRoomAuthorityMutationError.None, persistenceError);
        Assert.False(viewerAuthority.IsExactCurrentPolicy(initialPolicy, owner.Identity, Now.AddMinutes(3)));
        Assert.True(viewerAuthority.IsExactCurrentPolicy(approval.SignedPolicy, owner.Identity, Now.AddMinutes(3)));
    }

    [Fact]
    public void StaleOwnerAuthority_ReloadsAfterPersistenceConflictAndCannotAdmitPreRevocationPolicy()
    {
        using var owner = CreateParticipant("owner");
        using var revokedViewer = CreateParticipant("revoked-viewer");
        using var staleViewer = CreateParticipant("stale-viewer");
        var repository = new InMemoryRepository();
        var current = Assert.IsType<OverlayBridgeDurableRoomAuthority>(Open(repository, owner).Authority);
        var stale = Assert.IsType<OverlayBridgeDurableRoomAuthority>(Open(repository, owner).Authority);
        var preRevocationPolicy = stale.CurrentPolicy;

        // Keep an unpersisted mutation in the stale process while the current process advances
        // and then revokes the other viewer.
        var staleInvite = stale.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var stalePending = stale.RedeemViewerInvite(staleInvite.Token, staleViewer.Identity, Now);
        var currentInvite = current.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
        var currentPending = current.RedeemViewerInvite(currentInvite.Token, revokedViewer.Identity, Now);
        Assert.True(current.Approve(
            currentPending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.TeamMember,
            Now.AddMinutes(1),
            PolicyLifetime,
            out _).IsApproved);
        var revocation = current.Revoke(
            revokedViewer.Identity.DeviceId,
            Now.AddMinutes(2),
            PolicyLifetime,
            out _);
        Assert.True(revocation.IsRevoked);

        var staleApproval = stale.Approve(
            stalePending.PendingRequest!.RequestId,
            OverlayBridgeMemberRole.ViewOnly,
            Now.AddMinutes(3),
            PolicyLifetime,
            out var stalePersistenceError);
        Assert.False(staleApproval.IsApproved);
        Assert.Equal(OverlayBridgePairingRejectionReason.PersistenceFailed, staleApproval.RejectionReason);
        Assert.Equal(OverlayBridgeRoomAuthorityMutationError.PersistenceFailed, stalePersistenceError);

        // The stale authority cannot answer from its former in-memory policy after the conflict.
        Assert.False(stale.IsExactCurrentPolicy(preRevocationPolicy, owner.Identity, Now.AddMinutes(4)));
        Assert.True(stale.IsExactCurrentPolicy(revocation.SignedPolicy, owner.Identity, Now.AddMinutes(4)));
        Assert.False(stale.TryAuthorizeCurrentDevice(revokedViewer.Identity, Now.AddMinutes(4), out _, out _));
    }

    [Fact]
    public void PersistenceRecord_RejectsUnknownFutureFormatWithoutTryingToMigrateIt()
    {
        using var owner = CreateParticipant("owner");
        var repository = new InMemoryRepository
        {
            NextLoad = OverlayBridgeRoomAuthorityRepositoryLoadResult.UnsupportedFormat
        };

        var opened = Open(repository, owner);

        Assert.False(opened.IsSuccess);
        Assert.Equal(OverlayBridgeRoomAuthorityOpenError.UnsupportedPersistedFormat, opened.Error);
        Assert.Equal(OverlayBridgeRoomAuthorityStateError.UnsupportedFormatVersion, opened.StateError);
        Assert.Equal(0, repository.SaveCount);
    }

    private static OverlayBridgeDurableRoomAuthorityOpenResult Open(
        InMemoryRepository repository,
        Participant owner,
        DateTimeOffset? now = null)
    {
        return OverlayBridgeDurableRoomAuthority.OpenOrCreate(
            repository,
            "room-alpha",
            "instance-alpha",
            new OverlayBridgeRoomPolicySigner(owner.Identity, owner.Key),
            now ?? Now,
            PolicyLifetime,
            new FixedTokenGenerator());
    }

    private static OverlayBridgeRoomAuthorityState FromRecord(OverlayBridgeRoomAuthorityPersistenceRecord record)
    {
        Assert.True(OverlayBridgeRoomAuthorityState.TryFromPersistenceRecord(record, out var state, out var error));
        Assert.Equal(OverlayBridgeRoomAuthorityStateError.None, error);
        return Assert.IsType<OverlayBridgeRoomAuthorityState>(state);
    }

    private static Participant CreateParticipant(string deviceId)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new Participant(key, OverlayBridgeDeviceIdentity.Create(deviceId, key.ExportSubjectPublicKeyInfo()));
    }

    private sealed class Participant(ECDsa key, OverlayBridgeDeviceIdentity identity) : IDisposable
    {
        public ECDsa Key { get; } = key;

        public OverlayBridgeDeviceIdentity Identity { get; } = identity;

        public void Dispose() => Key.Dispose();
    }

    private sealed class FixedTokenGenerator : OverlayBridgeInviteTokenGenerator
    {
        public override string CreateToken() => "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    }

    private sealed class InMemoryRepository : IOverlayBridgeRoomAuthorityRepository
    {
        public OverlayBridgeRoomAuthorityState? State { get; set; }

        public OverlayBridgeRoomAuthorityRepositoryLoadResult? NextLoad { get; init; }

        public bool FailWrites { get; set; }

        public int SaveCount { get; private set; }

        public OverlayBridgeRoomAuthorityRepositoryLoadResult Load(OverlayBridgeRoomAuthorityKey key) =>
            NextLoad ?? (State is null
                ? OverlayBridgeRoomAuthorityRepositoryLoadResult.NotFound
                : OverlayBridgeRoomAuthorityRepositoryLoadResult.Loaded(State));

        public bool TryEvaluateCurrent(
            OverlayBridgeRoomAuthorityKey key,
            Func<OverlayBridgeRoomAuthorityRepositoryLoadResult, bool> evaluator)
        {
            ArgumentNullException.ThrowIfNull(evaluator);
            return evaluator(Load(key));
        }

        public void Save(OverlayBridgeRoomAuthorityState state)
        {
            if (FailWrites)
            {
                throw new IOException("Synthetic persistence failure.");
            }

            if (State is not null
                && (state.CurrentPolicyEpoch < State.CurrentPolicyEpoch
                    || state.HighestPolicyEpoch < State.HighestPolicyEpoch
                    || (state.CurrentPolicyEpoch == State.CurrentPolicyEpoch
                        && (!CryptographicOperations.FixedTimeEquals(
                                state.SignedPolicyBytes.Span,
                                State.SignedPolicyBytes.Span)
                            || !CryptographicOperations.FixedTimeEquals(
                                state.SignedPolicySignature.Span,
                                State.SignedPolicySignature.Span)))))
            {
                throw new IOException("Synthetic stale authority write.");
            }

            State = state;
            SaveCount++;
        }
    }
}
