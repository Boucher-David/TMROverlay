using System.Security.Cryptography;
using System.Text.Json;
using TmrOverlay.App.OverlayBridge;
using TmrOverlay.App.Storage;
using TmrOverlay.Core.OverlayBridge;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeRoomAuthorityStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SaveAndLoad_RoundTripsOnlyPublicSignedAuthorityMaterial()
    {
        var root = Path.Combine(Path.GetTempPath(), "tmr-overlay-bridge-authority", Guid.NewGuid().ToString("N"));
        try
        {
            using var owner = CreateParticipant("owner");
            using var viewer = CreateParticipant("viewer");
            var storage = CreateStorage(root);
            var store = new OverlayBridgeRoomAuthorityStore(storage);
            var signer = new OverlayBridgeRoomPolicySigner(owner.Identity, owner.Key);
            var authority = OverlayBridgeDurableRoomAuthority.OpenOrCreate(
                store,
                "room-alpha",
                "instance-alpha",
                signer,
                Now,
                TimeSpan.FromHours(4),
                new FixedTokenGenerator());
            var opened = Assert.IsType<OverlayBridgeDurableRoomAuthority>(authority.Authority);
            var invite = opened.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
            var pending = opened.RedeemViewerInvite(invite.Token, viewer.Identity, Now);
            Assert.True(opened.Approve(
                pending.PendingRequest!.RequestId,
                OverlayBridgeMemberRole.ViewOnly,
                Now.AddMinutes(1),
                TimeSpan.FromHours(4),
                out _).IsApproved);

            var key = new OverlayBridgeRoomAuthorityKey("room-alpha", "instance-alpha");
            var path = store.FilePathFor(key);
            var persistedJson = File.ReadAllText(path);
            using var document = JsonDocument.Parse(persistedJson);
            var persisted = document.RootElement;
            Assert.Equal(OverlayBridgeRoomAuthorityState.CurrentFormatVersion, persisted.GetProperty("formatVersion").GetInt32());
            Assert.Equal("room-alpha", persisted.GetProperty("roomId").GetString());
            Assert.Equal("instance-alpha", persisted.GetProperty("roomInstanceId").GetString());
            Assert.True(persisted.TryGetProperty("ownerSubjectPublicKeyInfo", out _));
            Assert.True(persisted.TryGetProperty("signedPolicyBytes", out _));
            Assert.True(persisted.TryGetProperty("signedPolicySignature", out _));
            Assert.False(persisted.TryGetProperty("privateKey", out _));
            Assert.False(persisted.TryGetProperty("inviteToken", out _));
            Assert.False(persisted.TryGetProperty("certificate", out _));
            Assert.DoesNotContain(invite.Token, persistedJson, StringComparison.Ordinal);

            var loaded = store.Load(key);
            var restored = Assert.IsType<OverlayBridgeRoomAuthorityState>(loaded.State);
            Assert.Equal(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded, loaded.Outcome);
            Assert.True(restored.TryRehydrate(owner.Identity, out var signedPolicy, out var stateError));
            Assert.Equal(OverlayBridgeRoomAuthorityStateError.None, stateError);
            Assert.NotNull(signedPolicy);
            Assert.Single(signedPolicy!.Policy.ApprovedDevices);
        }
        finally
        {
            DeleteIfExists(root);
        }
    }

    [Fact]
    public void Load_LeavesUnknownFutureFormatUntouchedAndReportsUnsupported()
    {
        var root = Path.Combine(Path.GetTempPath(), "tmr-overlay-bridge-authority", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new OverlayBridgeRoomAuthorityStore(CreateStorage(root));
            var key = new OverlayBridgeRoomAuthorityKey("room-alpha", "instance-alpha");
            var path = store.FilePathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            const string futureDocument = """
                {
                  "formatVersion": 999,
                  "roomId": "room-alpha",
                  "roomInstanceId": "instance-alpha"
                }
                """;
            File.WriteAllText(path, futureDocument);

            var loaded = store.Load(key);

            Assert.Equal(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.UnsupportedFormat, loaded.Outcome);
            Assert.Equal(futureDocument, File.ReadAllText(path));
        }
        finally
        {
            DeleteIfExists(root);
        }
    }

    [Fact]
    public void ConcurrentStores_RejectSameEpochLostUpdateAndPreserveThePersistedRevocationBoundary()
    {
        var root = Path.Combine(Path.GetTempPath(), "tmr-overlay-bridge-authority", Guid.NewGuid().ToString("N"));
        try
        {
            using var owner = CreateParticipant("owner");
            using var firstViewer = CreateParticipant("viewer-first");
            using var staleViewer = CreateParticipant("viewer-stale");
            var storage = CreateStorage(root);
            var signer = new OverlayBridgeRoomPolicySigner(owner.Identity, owner.Key);
            var firstStore = new OverlayBridgeRoomAuthorityStore(storage);
            var staleStore = new OverlayBridgeRoomAuthorityStore(storage);
            var first = Assert.IsType<OverlayBridgeDurableRoomAuthority>(
                OverlayBridgeDurableRoomAuthority.OpenOrCreate(
                    firstStore,
                    "room-alpha",
                    "instance-alpha",
                    signer,
                    Now,
                    TimeSpan.FromHours(4),
                    new FixedTokenGenerator()).Authority);
            var stale = Assert.IsType<OverlayBridgeDurableRoomAuthority>(
                OverlayBridgeDurableRoomAuthority.OpenOrCreate(
                    staleStore,
                    "room-alpha",
                    "instance-alpha",
                    signer,
                    Now,
                    TimeSpan.FromHours(4),
                    new FixedTokenGenerator()).Authority);

            // The stale process has a pending membership mutation based on epoch 1.
            var staleInvite = stale.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
            var stalePending = stale.RedeemViewerInvite(staleInvite.Token, staleViewer.Identity, Now);

            var firstInvite = first.CreateViewerInvite(Now, TimeSpan.FromMinutes(10));
            var firstPending = first.RedeemViewerInvite(firstInvite.Token, firstViewer.Identity, Now);
            Assert.True(first.Approve(
                firstPending.PendingRequest!.RequestId,
                OverlayBridgeMemberRole.ViewOnly,
                Now.AddMinutes(1),
                TimeSpan.FromHours(4),
                out _).IsApproved);
            Assert.True(first.Revoke(
                firstViewer.Identity.DeviceId,
                Now.AddMinutes(2),
                TimeSpan.FromHours(4),
                out _).IsRevoked);

            var staleApproval = stale.Approve(
                stalePending.PendingRequest!.RequestId,
                OverlayBridgeMemberRole.ViewOnly,
                Now.AddMinutes(3),
                TimeSpan.FromHours(4),
                out var staleError);
            Assert.False(staleApproval.IsApproved);
            Assert.Equal(OverlayBridgeRoomAuthorityMutationError.PersistenceFailed, staleError);

            var reopened = OverlayBridgeDurableRoomAuthority.OpenOrCreate(
                new OverlayBridgeRoomAuthorityStore(storage),
                "room-alpha",
                "instance-alpha",
                signer,
                Now.AddMinutes(4),
                TimeSpan.FromHours(4));
            var recovered = Assert.IsType<OverlayBridgeDurableRoomAuthority>(reopened.Authority);
            Assert.False(recovered.TryAuthorizeCurrentDevice(firstViewer.Identity, Now.AddMinutes(4), out _, out _));
            Assert.False(recovered.TryAuthorizeCurrentDevice(staleViewer.Identity, Now.AddMinutes(4), out _, out _));
        }
        finally
        {
            DeleteIfExists(root);
        }
    }

    [Fact]
    public void Load_RejectsOversizedAuthorityDocumentWithoutReplacingIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "tmr-overlay-bridge-authority", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new OverlayBridgeRoomAuthorityStore(CreateStorage(root));
            var key = new OverlayBridgeRoomAuthorityKey("room-alpha", "instance-alpha");
            var path = store.FilePathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var oversized = new string('x', 300 * 1024);
            File.WriteAllText(path, oversized);

            var loaded = store.Load(key);

            Assert.Equal(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Invalid, loaded.Outcome);
            Assert.Equal(oversized.Length, new FileInfo(path).Length);
        }
        finally
        {
            DeleteIfExists(root);
        }
    }

    private static Participant CreateParticipant(string deviceId)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new Participant(key, OverlayBridgeDeviceIdentity.Create(deviceId, key.ExportSubjectPublicKeyInfo()));
    }

    private static AppStorageOptions CreateStorage(string root)
    {
        return new AppStorageOptions
        {
            AppDataRoot = root,
            CaptureRoot = Path.Combine(root, "captures"),
            UserHistoryRoot = Path.Combine(root, "history", "user"),
            BaselineHistoryRoot = Path.Combine(root, "history", "baseline"),
            LogsRoot = Path.Combine(root, "logs"),
            SettingsRoot = Path.Combine(root, "settings"),
            DiagnosticsRoot = Path.Combine(root, "diagnostics"),
            TrackMapRoot = Path.Combine(root, "track-maps", "user"),
            EventsRoot = Path.Combine(root, "logs", "events"),
            RuntimeStatePath = Path.Combine(root, "runtime-state.json")
        };
    }

    private static void DeleteIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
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
}
