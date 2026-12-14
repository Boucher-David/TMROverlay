using System.Security.Cryptography;

namespace TmrOverlay.Core.OverlayBridge;

/// <summary>
/// Key used by the app-owned durable room-authority repository.  It deliberately contains only
/// opaque public identifiers and is never an invitation capability or a room secret.
/// </summary>
internal sealed record OverlayBridgeRoomAuthorityKey
{
    public OverlayBridgeRoomAuthorityKey(string roomId, string roomInstanceId)
    {
        if (!OverlayBridgeRoomPolicyValidation.IsValidOpaqueIdentifier(roomId))
        {
            throw new ArgumentException("Room identifiers must be compact opaque identifiers.", nameof(roomId));
        }

        if (!OverlayBridgeRoomPolicyValidation.IsValidOpaqueIdentifier(roomInstanceId))
        {
            throw new ArgumentException("Room-instance identifiers must be compact opaque identifiers.", nameof(roomInstanceId));
        }

        RoomId = roomId;
        RoomInstanceId = roomInstanceId;
    }

    public string RoomId { get; }

    public string RoomInstanceId { get; }

    public bool Matches(string? roomId, string? roomInstanceId) =>
        string.Equals(RoomId, roomId, StringComparison.Ordinal)
        && string.Equals(RoomInstanceId, roomInstanceId, StringComparison.Ordinal);
}

/// <summary>
/// Persistence boundary for public Overlay Bridge room authority. Implementations must never
/// write an Owner private key, an invite token, a TLS private key, or live telemetry.
/// </summary>
internal interface IOverlayBridgeRoomAuthorityRepository
{
    OverlayBridgeRoomAuthorityRepositoryLoadResult Load(OverlayBridgeRoomAuthorityKey key);

    /// <summary>
    /// Evaluates the current room record while the repository's per-room read/write exclusion is
    /// held. Admission decisions use this rather than a load-then-compare sequence, so another
    /// process cannot persist a revocation between selecting the current policy and returning an
    /// allow decision.
    /// </summary>
    bool TryEvaluateCurrent(
        OverlayBridgeRoomAuthorityKey key,
        Func<OverlayBridgeRoomAuthorityRepositoryLoadResult, bool> evaluator);

    void Save(OverlayBridgeRoomAuthorityState state);
}

/// <summary>
/// Read-only admission seam over the one durable room authority.  Remote circuit admission must
/// use this seam instead of trusting a policy supplied by a relay client merely because its
/// Owner signature is valid.  It intentionally exposes no private key, invitation, or policy
/// mutation operation.
/// </summary>
internal interface IOverlayBridgeCurrentRoomPolicyAuthority
{
    bool IsExactCurrentPolicy(
        OverlayBridgeSignedRoomPolicy? candidate,
        OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
        DateTimeOffset verifiedAtUtc);
}

/// <summary>
/// Read-only current-policy authority for a non-Owner participant.  It pins the Owner's public
/// SPKI obtained during pairing and reads the signed public room record for every decision.  It
/// deliberately accepts neither an Owner signer nor any private-key material, so a viewer can
/// reject a stale/revoked policy without becoming a policy writer.
/// </summary>
internal sealed class OverlayBridgePublicRoomPolicyAuthority : IOverlayBridgeCurrentRoomPolicyAuthority
{
    private readonly IOverlayBridgeRoomAuthorityRepository _repository;
    private readonly OverlayBridgeRoomAuthorityKey _key;
    private readonly OverlayBridgeDeviceIdentity _ownerTrustAnchor;

    public OverlayBridgePublicRoomPolicyAuthority(
        IOverlayBridgeRoomAuthorityRepository repository,
        string roomId,
        string roomInstanceId,
        OverlayBridgeDeviceIdentity ownerTrustAnchor)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _key = new OverlayBridgeRoomAuthorityKey(roomId, roomInstanceId);
        _ownerTrustAnchor = ownerTrustAnchor ?? throw new ArgumentNullException(nameof(ownerTrustAnchor));
    }

    /// <summary>
    /// A valid Owner signature is insufficient: the candidate must be byte-for-byte the policy
    /// in the current durable public record, anchored to the Owner SPKI selected at pairing.
    /// A repository error, unsupported record, changed trust anchor, or malformed state rejects
    /// the candidate rather than falling back to a previously read policy.
    /// </summary>
    public bool IsExactCurrentPolicy(
        OverlayBridgeSignedRoomPolicy? candidate,
        OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
        DateTimeOffset verifiedAtUtc)
    {
        if (candidate is null
            || expectedOwnerIdentity is null
            || verifiedAtUtc == default
            || !_ownerTrustAnchor.MatchesPresentedSubjectPublicKeyInfo(
                expectedOwnerIdentity.DeviceId,
                expectedOwnerIdentity.SubjectPublicKeyInfo.Span))
        {
            return false;
        }

        try
        {
            return _repository.TryEvaluateCurrent(_key, loaded =>
            {
                if (loaded.Outcome != OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded
                    || loaded.State is null
                    || !_key.Matches(loaded.State.RoomId, loaded.State.RoomInstanceId)
                    || !loaded.State.TryRehydrate(_ownerTrustAnchor, out _, out _)
                    || !loaded.State.IsCurrentPolicy(candidate, _ownerTrustAnchor))
                {
                    return false;
                }

                return OverlayBridgeRoomPolicySigner.TryVerify(
                    candidate,
                    _ownerTrustAnchor,
                    verifiedAtUtc.ToUniversalTime(),
                    out _);
            });
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

internal enum OverlayBridgeRoomAuthorityRepositoryLoadOutcome
{
    NotFound = 0,
    Loaded = 1,
    UnsupportedFormat = 2,
    Invalid = 3
}

internal sealed record OverlayBridgeRoomAuthorityRepositoryLoadResult(
    OverlayBridgeRoomAuthorityRepositoryLoadOutcome Outcome,
    OverlayBridgeRoomAuthorityState? State)
{
    public static OverlayBridgeRoomAuthorityRepositoryLoadResult NotFound { get; } =
        new(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.NotFound, null);

    public static OverlayBridgeRoomAuthorityRepositoryLoadResult UnsupportedFormat { get; } =
        new(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.UnsupportedFormat, null);

    public static OverlayBridgeRoomAuthorityRepositoryLoadResult Invalid { get; } =
        new(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Invalid, null);

    public static OverlayBridgeRoomAuthorityRepositoryLoadResult Loaded(OverlayBridgeRoomAuthorityState state) =>
        new(OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded, state ?? throw new ArgumentNullException(nameof(state)));
}

/// <summary>
/// Versioned public-only state needed to make policy rollback visible after an application
/// restart.  The signed canonical policy is the membership authority; the duplicated member and
/// revocation summaries are checked against it before the state is accepted.  They are retained
/// so a future host can close/reject already-admitted devices immediately without treating a
/// stale policy as current.
/// </summary>
internal sealed class OverlayBridgeRoomAuthorityState
{
    public const int CurrentFormatVersion = 1;
    public const int MaximumStoredRevocations = 128;

    private readonly byte[] _ownerSubjectPublicKeyInfo;
    private readonly byte[] _signedPolicyBytes;
    private readonly byte[] _signedPolicySignature;
    private readonly OverlayBridgePersistedMember[] _approvedMembers;
    private readonly OverlayBridgePersistedRevocation[] _revokedMembers;

    private OverlayBridgeRoomAuthorityState(
        int formatVersion,
        string roomId,
        string roomInstanceId,
        string ownerDeviceId,
        ReadOnlySpan<byte> ownerSubjectPublicKeyInfo,
        long currentPolicyEpoch,
        long highestPolicyEpoch,
        ReadOnlySpan<byte> signedPolicyBytes,
        ReadOnlySpan<byte> signedPolicySignature,
        IEnumerable<OverlayBridgePersistedMember> approvedMembers,
        IEnumerable<OverlayBridgePersistedRevocation> revokedMembers)
    {
        FormatVersion = formatVersion;
        RoomId = roomId;
        RoomInstanceId = roomInstanceId;
        OwnerDeviceId = ownerDeviceId;
        _ownerSubjectPublicKeyInfo = ownerSubjectPublicKeyInfo.ToArray();
        CurrentPolicyEpoch = currentPolicyEpoch;
        HighestPolicyEpoch = highestPolicyEpoch;
        _signedPolicyBytes = signedPolicyBytes.ToArray();
        _signedPolicySignature = signedPolicySignature.ToArray();
        _approvedMembers = approvedMembers.Select(member => member.Clone()).ToArray();
        _revokedMembers = revokedMembers.Select(revocation => revocation.Clone()).ToArray();
    }

    public int FormatVersion { get; }

    public string RoomId { get; }

    public string RoomInstanceId { get; }

    /// <summary>
    /// The full public Owner SPKI is the room-instance trust anchor. It is intentionally public;
    /// only the corresponding platform-kept private key can sign a newer policy.
    /// </summary>
    public string OwnerDeviceId { get; }

    public ReadOnlyMemory<byte> OwnerSubjectPublicKeyInfo => _ownerSubjectPublicKeyInfo;

    public long CurrentPolicyEpoch { get; }

    /// <summary>
    /// Monotonic local floor. A policy below this epoch is rejected even after this process
    /// restarts. The current first-release representation retains only one active policy, so the
    /// current policy epoch must exactly equal this floor.
    /// </summary>
    public long HighestPolicyEpoch { get; }

    /// <summary>Exact canonical-CBOR bytes covered by <see cref="SignedPolicySignature"/>.</summary>
    public ReadOnlyMemory<byte> SignedPolicyBytes => _signedPolicyBytes;

    /// <summary>Raw IEEE-P1363 P-256 signature over <see cref="SignedPolicyBytes"/>.</summary>
    public ReadOnlyMemory<byte> SignedPolicySignature => _signedPolicySignature;

    public IReadOnlyList<OverlayBridgePersistedMember> ApprovedMembers => _approvedMembers;

    public IReadOnlyList<OverlayBridgePersistedRevocation> RevokedMembers => _revokedMembers;

    public static OverlayBridgeRoomAuthorityState Create(
        OverlayBridgeSignedRoomPolicy signedPolicy,
        OverlayBridgeDeviceIdentity ownerTrustAnchor,
        long highestPolicyEpoch,
        IEnumerable<OverlayBridgePersistedRevocation> revokedMembers)
    {
        ArgumentNullException.ThrowIfNull(signedPolicy);
        ArgumentNullException.ThrowIfNull(ownerTrustAnchor);
        ArgumentNullException.ThrowIfNull(revokedMembers);

        var policy = signedPolicy.Policy;
        return new OverlayBridgeRoomAuthorityState(
            CurrentFormatVersion,
            policy.RoomId,
            policy.RoomInstanceId,
            ownerTrustAnchor.DeviceId,
            ownerTrustAnchor.SubjectPublicKeyInfo.Span,
            policy.PolicyEpoch,
            highestPolicyEpoch,
            OverlayBridgeRoomPolicyCborCodec.Encode(policy),
            signedPolicy.Signature.Span,
            policy.ApprovedDevices.Select(OverlayBridgePersistedMember.FromApprovedDevice),
            revokedMembers);
    }

    public OverlayBridgeRoomAuthorityPersistenceRecord ToPersistenceRecord() => new()
    {
        FormatVersion = FormatVersion,
        RoomId = RoomId,
        RoomInstanceId = RoomInstanceId,
        OwnerDeviceId = OwnerDeviceId,
        OwnerSubjectPublicKeyInfo = _ownerSubjectPublicKeyInfo.ToArray(),
        CurrentPolicyEpoch = CurrentPolicyEpoch,
        HighestPolicyEpoch = HighestPolicyEpoch,
        SignedPolicyBytes = _signedPolicyBytes.ToArray(),
        SignedPolicySignature = _signedPolicySignature.ToArray(),
        ApprovedMembers = _approvedMembers.Select(member => member.ToPersistenceRecord()).ToArray(),
        RevokedMembers = _revokedMembers.Select(revocation => revocation.ToPersistenceRecord()).ToArray()
    };

    public static bool TryFromPersistenceRecord(
        OverlayBridgeRoomAuthorityPersistenceRecord? record,
        out OverlayBridgeRoomAuthorityState? state,
        out OverlayBridgeRoomAuthorityStateError error)
    {
        state = null;
        if (record is null)
        {
            error = OverlayBridgeRoomAuthorityStateError.MissingState;
            return false;
        }

        if (record.FormatVersion != CurrentFormatVersion)
        {
            error = OverlayBridgeRoomAuthorityStateError.UnsupportedFormatVersion;
            return false;
        }

        try
        {
            var approved = (record.ApprovedMembers ?? [])
                .Select(OverlayBridgePersistedMember.FromPersistenceRecord)
                .ToArray();
            var revoked = (record.RevokedMembers ?? [])
                .Select(OverlayBridgePersistedRevocation.FromPersistenceRecord)
                .ToArray();
            state = new OverlayBridgeRoomAuthorityState(
                record.FormatVersion,
                record.RoomId ?? string.Empty,
                record.RoomInstanceId ?? string.Empty,
                record.OwnerDeviceId ?? string.Empty,
                record.OwnerSubjectPublicKeyInfo ?? [],
                record.CurrentPolicyEpoch,
                record.HighestPolicyEpoch,
                record.SignedPolicyBytes ?? [],
                record.SignedPolicySignature ?? [],
                approved,
                revoked);
        }
        catch (ArgumentException)
        {
            error = OverlayBridgeRoomAuthorityStateError.InvalidPersistedMember;
            return false;
        }

        error = OverlayBridgeRoomAuthorityStateError.None;
        return true;
    }

    /// <summary>
    /// Rehydrates the one active policy using its exact serialized canonical bytes and proves it
    /// is still bound to the persisted Owner trust anchor. The caller supplies the live platform
    /// identity so a copied public state cannot be opened with a different local Owner key.
    /// Lifetime is intentionally checked at the policy issue instant here; an expired but valid
    /// authority can be restored and renewed at a higher epoch rather than being discarded.
    /// </summary>
    public bool TryRehydrate(
        OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
        out OverlayBridgeSignedRoomPolicy? signedPolicy,
        out OverlayBridgeRoomAuthorityStateError error)
    {
        signedPolicy = null;
        if (FormatVersion != CurrentFormatVersion)
        {
            error = OverlayBridgeRoomAuthorityStateError.UnsupportedFormatVersion;
            return false;
        }

        if (expectedOwnerIdentity is null
            || !string.Equals(OwnerDeviceId, expectedOwnerIdentity.DeviceId, StringComparison.Ordinal)
            || !expectedOwnerIdentity.MatchesPresentedSubjectPublicKeyInfo(
                OwnerDeviceId,
                _ownerSubjectPublicKeyInfo))
        {
            error = OverlayBridgeRoomAuthorityStateError.OwnerTrustAnchorMismatch;
            return false;
        }

        if (!OverlayBridgeRoomPolicyValidation.IsValidOpaqueIdentifier(RoomId)
            || !OverlayBridgeRoomPolicyValidation.IsValidOpaqueIdentifier(RoomInstanceId)
            || CurrentPolicyEpoch <= 0
            || HighestPolicyEpoch <= 0
            || CurrentPolicyEpoch != HighestPolicyEpoch)
        {
            error = OverlayBridgeRoomAuthorityStateError.InvalidEpochState;
            return false;
        }

        if (!OverlayBridgeRoomPolicyCborCodec.TryDecode(_signedPolicyBytes, out var decodedPolicy, out _)
            || decodedPolicy is null
            || !CryptographicOperations.FixedTimeEquals(
                _signedPolicyBytes,
                OverlayBridgeRoomPolicyCborCodec.Encode(decodedPolicy)))
        {
            error = OverlayBridgeRoomAuthorityStateError.InvalidSignedPolicyBytes;
            return false;
        }

        if (decodedPolicy.PolicyEpoch != CurrentPolicyEpoch
            || !string.Equals(decodedPolicy.RoomId, RoomId, StringComparison.Ordinal)
            || !string.Equals(decodedPolicy.RoomInstanceId, RoomInstanceId, StringComparison.Ordinal)
            || !decodedPolicy.OwnerBinding.Matches(expectedOwnerIdentity)
            || _signedPolicySignature.Length != 64)
        {
            error = OverlayBridgeRoomAuthorityStateError.PolicyBindingMismatch;
            return false;
        }

        var candidate = new OverlayBridgeSignedRoomPolicy(decodedPolicy, _signedPolicySignature);
        if (!OverlayBridgeRoomPolicySigner.TryVerify(
                candidate,
                expectedOwnerIdentity,
                decodedPolicy.IssuedAtUtc,
                out _))
        {
            error = OverlayBridgeRoomAuthorityStateError.InvalidPolicySignature;
            return false;
        }

        if (!MatchesApprovedMembers(decodedPolicy.ApprovedDevices)
            || !ValidateRevocations(decodedPolicy))
        {
            error = OverlayBridgeRoomAuthorityStateError.MemberStateMismatch;
            return false;
        }

        signedPolicy = candidate;
        error = OverlayBridgeRoomAuthorityStateError.None;
        return true;
    }

    /// <summary>
    /// Ensures a policy received by a later remote control plane is exactly the currently
    /// persisted authority, rather than merely a valid signature from the Owner. This is the
    /// restart-safe rollback guard that channel/circuit admission must use.
    /// </summary>
    public bool IsCurrentPolicy(
        OverlayBridgeSignedRoomPolicy? candidate,
        OverlayBridgeDeviceIdentity? expectedOwnerIdentity)
    {
        if (!TryRehydrate(expectedOwnerIdentity, out var current, out _)
            || current is null
            || candidate is null
            || candidate.Policy.PolicyEpoch != HighestPolicyEpoch)
        {
            return false;
        }

        var candidateBytes = OverlayBridgeRoomPolicyCborCodec.Encode(candidate.Policy);
        return CryptographicOperations.FixedTimeEquals(_signedPolicyBytes, candidateBytes)
            && CryptographicOperations.FixedTimeEquals(current.Signature.Span, candidate.Signature.Span);
    }

    private bool MatchesApprovedMembers(IReadOnlyList<OverlayBridgeApprovedDevice> policyMembers)
    {
        if (policyMembers.Count != _approvedMembers.Length)
        {
            return false;
        }

        var persisted = _approvedMembers
            .OrderBy(member => member.DeviceId, StringComparer.Ordinal)
            .ToArray();
        var policy = policyMembers
            .OrderBy(member => member.Binding.DeviceId, StringComparer.Ordinal)
            .ToArray();
        for (var index = 0; index < persisted.Length; index++)
        {
            if (!persisted[index].Matches(policy[index]))
            {
                return false;
            }
        }

        return true;
    }

    private bool ValidateRevocations(OverlayBridgeRoomPolicy policy)
    {
        if (_revokedMembers.Length > MaximumStoredRevocations)
        {
            return false;
        }

        var revokedDeviceIds = new HashSet<string>(StringComparer.Ordinal);
        var revokedFingerprints = new HashSet<string>(StringComparer.Ordinal);
        foreach (var revoked in _revokedMembers)
        {
            if (revoked.RevokedAtPolicyEpoch <= 0
                || revoked.RevokedAtPolicyEpoch > HighestPolicyEpoch
                || !revokedDeviceIds.Add(revoked.DeviceId)
                || !revokedFingerprints.Add(Convert.ToHexString(revoked.SubjectPublicKeyInfoSha256.Span))
                || string.Equals(revoked.DeviceId, policy.OwnerBinding.DeviceId, StringComparison.Ordinal)
                || CryptographicOperations.FixedTimeEquals(
                    revoked.SubjectPublicKeyInfoSha256.Span,
                    policy.OwnerBinding.SubjectPublicKeyInfoSha256.Span)
                || policy.ApprovedDevices.Any(member => revoked.Matches(member.Binding)))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Serialization-only record. It contains public data only and has no behavior.</summary>
internal sealed class OverlayBridgeRoomAuthorityPersistenceRecord
{
    public int FormatVersion { get; init; }

    public string? RoomId { get; init; }

    public string? RoomInstanceId { get; init; }

    public string? OwnerDeviceId { get; init; }

    public byte[]? OwnerSubjectPublicKeyInfo { get; init; }

    public long CurrentPolicyEpoch { get; init; }

    public long HighestPolicyEpoch { get; init; }

    public byte[]? SignedPolicyBytes { get; init; }

    public byte[]? SignedPolicySignature { get; init; }

    public OverlayBridgePersistedMemberRecord[]? ApprovedMembers { get; init; }

    public OverlayBridgePersistedRevocationRecord[]? RevokedMembers { get; init; }
}

internal sealed class OverlayBridgePersistedMember
{
    private readonly byte[] _subjectPublicKeyInfoSha256;

    public OverlayBridgePersistedMember(
        string deviceId,
        ReadOnlySpan<byte> subjectPublicKeyInfoSha256,
        OverlayBridgeMemberRole role,
        OverlayBridgeCapability grantedCapabilities)
    {
        Binding = new OverlayBridgeDevicePolicyBinding(deviceId, subjectPublicKeyInfoSha256);
        if (!OverlayBridgeRoomPolicyValidation.IsAllowedInvitedMemberRole(role)
            || !OverlayBridgeRoomPolicyValidation.IsAllowedFirstReleaseCapabilities(grantedCapabilities))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        _subjectPublicKeyInfoSha256 = subjectPublicKeyInfoSha256.ToArray();
        Role = role;
        GrantedCapabilities = grantedCapabilities;
    }

    public OverlayBridgeDevicePolicyBinding Binding { get; }

    public string DeviceId => Binding.DeviceId;

    public ReadOnlyMemory<byte> SubjectPublicKeyInfoSha256 => _subjectPublicKeyInfoSha256;

    public OverlayBridgeMemberRole Role { get; }

    public OverlayBridgeCapability GrantedCapabilities { get; }

    public static OverlayBridgePersistedMember FromApprovedDevice(OverlayBridgeApprovedDevice approved)
    {
        ArgumentNullException.ThrowIfNull(approved);
        return new OverlayBridgePersistedMember(
            approved.Binding.DeviceId,
            approved.Binding.SubjectPublicKeyInfoSha256.Span,
            approved.Role,
            approved.GrantedCapabilities);
    }

    public static OverlayBridgePersistedMember FromPersistenceRecord(OverlayBridgePersistedMemberRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new OverlayBridgePersistedMember(
            record.DeviceId ?? string.Empty,
            record.SubjectPublicKeyInfoSha256 ?? [],
            record.Role,
            record.GrantedCapabilities);
    }

    public OverlayBridgePersistedMemberRecord ToPersistenceRecord() => new()
    {
        DeviceId = DeviceId,
        SubjectPublicKeyInfoSha256 = _subjectPublicKeyInfoSha256.ToArray(),
        Role = Role,
        GrantedCapabilities = GrantedCapabilities
    };

    public OverlayBridgePersistedMember Clone() => new(
        DeviceId,
        _subjectPublicKeyInfoSha256,
        Role,
        GrantedCapabilities);

    public bool Matches(OverlayBridgeApprovedDevice approved) =>
        approved is not null
        && string.Equals(DeviceId, approved.Binding.DeviceId, StringComparison.Ordinal)
        && Role == approved.Role
        && GrantedCapabilities == approved.GrantedCapabilities
        && CryptographicOperations.FixedTimeEquals(
            _subjectPublicKeyInfoSha256,
            approved.Binding.SubjectPublicKeyInfoSha256.Span);
}

internal sealed class OverlayBridgePersistedMemberRecord
{
    public string? DeviceId { get; init; }

    public byte[]? SubjectPublicKeyInfoSha256 { get; init; }

    public OverlayBridgeMemberRole Role { get; init; }

    public OverlayBridgeCapability GrantedCapabilities { get; init; }
}

internal sealed class OverlayBridgePersistedRevocation
{
    private readonly byte[] _subjectPublicKeyInfoSha256;

    public OverlayBridgePersistedRevocation(
        string deviceId,
        ReadOnlySpan<byte> subjectPublicKeyInfoSha256,
        long revokedAtPolicyEpoch)
    {
        Binding = new OverlayBridgeDevicePolicyBinding(deviceId, subjectPublicKeyInfoSha256);
        if (revokedAtPolicyEpoch <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(revokedAtPolicyEpoch));
        }

        _subjectPublicKeyInfoSha256 = subjectPublicKeyInfoSha256.ToArray();
        RevokedAtPolicyEpoch = revokedAtPolicyEpoch;
    }

    public OverlayBridgeDevicePolicyBinding Binding { get; }

    public string DeviceId => Binding.DeviceId;

    public ReadOnlyMemory<byte> SubjectPublicKeyInfoSha256 => _subjectPublicKeyInfoSha256;

    public long RevokedAtPolicyEpoch { get; }

    public static OverlayBridgePersistedRevocation FromPersistenceRecord(OverlayBridgePersistedRevocationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new OverlayBridgePersistedRevocation(
            record.DeviceId ?? string.Empty,
            record.SubjectPublicKeyInfoSha256 ?? [],
            record.RevokedAtPolicyEpoch);
    }

    public OverlayBridgePersistedRevocationRecord ToPersistenceRecord() => new()
    {
        DeviceId = DeviceId,
        SubjectPublicKeyInfoSha256 = _subjectPublicKeyInfoSha256.ToArray(),
        RevokedAtPolicyEpoch = RevokedAtPolicyEpoch
    };

    public OverlayBridgePersistedRevocation Clone() => new(
        DeviceId,
        _subjectPublicKeyInfoSha256,
        RevokedAtPolicyEpoch);

    public bool Matches(OverlayBridgeDevicePolicyBinding binding) =>
        string.Equals(DeviceId, binding.DeviceId, StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(
            _subjectPublicKeyInfoSha256,
            binding.SubjectPublicKeyInfoSha256.Span);
}

internal sealed class OverlayBridgePersistedRevocationRecord
{
    public string? DeviceId { get; init; }

    public byte[]? SubjectPublicKeyInfoSha256 { get; init; }

    public long RevokedAtPolicyEpoch { get; init; }
}

internal enum OverlayBridgeRoomAuthorityStateError
{
    None = 0,
    MissingState = 1,
    UnsupportedFormatVersion = 2,
    InvalidPersistedMember = 3,
    OwnerTrustAnchorMismatch = 4,
    InvalidEpochState = 5,
    InvalidSignedPolicyBytes = 6,
    PolicyBindingMismatch = 7,
    InvalidPolicySignature = 8,
    MemberStateMismatch = 9
}

/// <summary>
/// Coordinates the in-memory pairing state with a durable public-only repository. It is a
/// control-plane seam only: it opens no socket, calls no relay, and issues no remote lease. A
/// policy-affecting change is committed to disk before this service reports success; if that
/// write fails, the in-memory pairing state is rehydrated from the last persisted authority so a
/// caller cannot continue using a membership/revocation change that would disappear on restart.
/// </summary>
internal sealed class OverlayBridgeDurableRoomAuthority : IOverlayBridgeCurrentRoomPolicyAuthority
{
    private readonly object _gate = new();
    private readonly IOverlayBridgeRoomAuthorityRepository _repository;
    private readonly OverlayBridgeRoomAuthorityKey _key;
    private readonly OverlayBridgeRoomPolicySigner _policySigner;
    private OverlayBridgeRoomAuthorityState _state;
    private OverlayBridgePairingControlPlane _pairing;
    private bool _isUsable = true;

    private OverlayBridgeDurableRoomAuthority(
        IOverlayBridgeRoomAuthorityRepository repository,
        OverlayBridgeRoomAuthorityKey key,
        OverlayBridgeRoomPolicySigner policySigner,
        OverlayBridgeRoomAuthorityState state,
        OverlayBridgePairingControlPlane pairing)
    {
        _repository = repository;
        _key = key;
        _policySigner = policySigner;
        _state = state;
        _pairing = pairing;
    }

    public OverlayBridgeRoomAuthorityState State
    {
        get
        {
            lock (_gate)
            {
                EnsureFreshAuthorityOrThrow();
                return _state;
            }
        }
    }

    /// <summary>Current durable signed policy. The implicit Owner is not duplicated as a member.</summary>
    public OverlayBridgeSignedRoomPolicy CurrentPolicy
    {
        get
        {
            lock (_gate)
            {
                EnsureFreshAuthorityOrThrow();
                return _pairing.CurrentPolicy
                    ?? throw new InvalidOperationException("A durable room authority always has an initial Owner policy.");
            }
        }
    }

    /// <summary>
    /// Creates a short-lived capability without persisting it. The token must be relayed out of
    /// band and is intentionally lost on restart; only explicit approval changes authority.
    /// </summary>
    public OverlayBridgeViewerInvite CreateViewerInvite(DateTimeOffset now, TimeSpan lifetime)
    {
        lock (_gate)
        {
            EnsureFreshAuthorityOrThrow();
            return _pairing.CreateViewerInvite(now, lifetime);
        }
    }

    /// <summary>Records an ephemeral pending request; this cannot change membership by itself.</summary>
    public OverlayBridgePairingRedemptionResult RedeemViewerInvite(
        string? inviteToken,
        OverlayBridgeDeviceIdentity deviceIdentity,
        DateTimeOffset now)
    {
        lock (_gate)
        {
            return _pairing.RedeemViewerInvite(inviteToken, deviceIdentity, now);
        }
    }

    /// <summary>Checks the recovered current policy and local revocation fuse for one device.</summary>
    public bool TryAuthorizeCurrentDevice(
        OverlayBridgeDeviceIdentity? deviceIdentity,
        DateTimeOffset now,
        out OverlayBridgeApprovedDevice? approved,
        out OverlayBridgeRoomPolicyVerificationError verificationError)
    {
        lock (_gate)
        {
            if (!TryRefreshCurrentAuthority())
            {
                approved = null;
                verificationError = OverlayBridgeRoomPolicyVerificationError.MissingPolicyOrOwner;
                return false;
            }

            return _pairing.TryAuthorizeCurrentDevice(deviceIdentity, now, out approved, out verificationError);
        }
    }

    /// <summary>
    /// Returns true only for the exact canonical signed policy currently persisted by this room
    /// authority.  A previously valid owner-signed policy is deliberately rejected after an
    /// approval, revocation, renewal, or restart has advanced the durable policy state.
    /// </summary>
    public bool IsExactCurrentPolicy(
        OverlayBridgeSignedRoomPolicy? candidate,
        OverlayBridgeDeviceIdentity? expectedOwnerIdentity,
        DateTimeOffset verifiedAtUtc)
    {
        if (candidate is null || expectedOwnerIdentity is null || verifiedAtUtc == default)
        {
            return false;
        }

        lock (_gate)
        {
            // Always re-read and rehydrate immediately before answering an admission question.
            // This prevents an already-running Owner process from accepting the policy it held
            // before another process persisted a revocation or newer policy epoch.
            return TryEvaluateCurrentAuthority(() =>
            {
                if (!_policySigner.OwnerIdentity.MatchesPresentedSubjectPublicKeyInfo(
                        expectedOwnerIdentity.DeviceId,
                        expectedOwnerIdentity.SubjectPublicKeyInfo.Span)
                    || !_state.IsCurrentPolicy(candidate, _policySigner.OwnerIdentity))
                {
                    return false;
                }

                return OverlayBridgeRoomPolicySigner.TryVerify(
                    candidate,
                    _policySigner.OwnerIdentity,
                    verifiedAtUtc.ToUniversalTime(),
                    out _);
            });
        }
    }

    public static OverlayBridgeDurableRoomAuthorityOpenResult OpenOrCreate(
        IOverlayBridgeRoomAuthorityRepository repository,
        string roomId,
        string roomInstanceId,
        OverlayBridgeRoomPolicySigner policySigner,
        DateTimeOffset now,
        TimeSpan initialPolicyLifetime,
        OverlayBridgeInviteTokenGenerator? inviteTokenGenerator = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(policySigner);
        var key = new OverlayBridgeRoomAuthorityKey(roomId, roomInstanceId);
        var loaded = repository.Load(key);
        switch (loaded.Outcome)
        {
            case OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded:
                var stateError = OverlayBridgeRoomAuthorityStateError.MissingState;
                if (loaded.State is null
                    || !key.Matches(loaded.State.RoomId, loaded.State.RoomInstanceId)
                    || !loaded.State.TryRehydrate(policySigner.OwnerIdentity, out _, out stateError))
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                        OverlayBridgeRoomAuthorityOpenError.InvalidPersistedAuthority,
                        stateError);
                }

                try
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Opened(
                        new OverlayBridgeDurableRoomAuthority(
                            repository,
                            key,
                            policySigner,
                            loaded.State,
                            OverlayBridgePairingControlPlane.RestoreFromRoomAuthorityState(loaded.State, policySigner)));
                }
                catch (ArgumentException)
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                        OverlayBridgeRoomAuthorityOpenError.InvalidPersistedAuthority,
                        OverlayBridgeRoomAuthorityStateError.InvalidPersistedMember);
                }

            case OverlayBridgeRoomAuthorityRepositoryLoadOutcome.NotFound:
                try
                {
                    var pairing = new OverlayBridgePairingControlPlane(
                        key.RoomId,
                        key.RoomInstanceId,
                        policySigner,
                        inviteTokenGenerator);
                    _ = pairing.EnsureCurrentPolicy(now, initialPolicyLifetime);
                    var state = pairing.ExportRoomAuthorityState();
                    repository.Save(state);
                    return OverlayBridgeDurableRoomAuthorityOpenResult.CreatedAuthority(
                        new OverlayBridgeDurableRoomAuthority(repository, key, policySigner, state, pairing));
                }
                catch (ArgumentOutOfRangeException)
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                        OverlayBridgeRoomAuthorityOpenError.InvalidInitialPolicyLifetime,
                        OverlayBridgeRoomAuthorityStateError.None);
                }
                catch (IOException)
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                        OverlayBridgeRoomAuthorityOpenError.PersistenceFailed,
                        OverlayBridgeRoomAuthorityStateError.None);
                }
                catch (UnauthorizedAccessException)
                {
                    return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                        OverlayBridgeRoomAuthorityOpenError.PersistenceFailed,
                        OverlayBridgeRoomAuthorityStateError.None);
                }

            case OverlayBridgeRoomAuthorityRepositoryLoadOutcome.UnsupportedFormat:
                return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                    OverlayBridgeRoomAuthorityOpenError.UnsupportedPersistedFormat,
                    OverlayBridgeRoomAuthorityStateError.UnsupportedFormatVersion);

            default:
                return OverlayBridgeDurableRoomAuthorityOpenResult.Rejected(
                    OverlayBridgeRoomAuthorityOpenError.InvalidPersistedAuthority,
                    OverlayBridgeRoomAuthorityStateError.MissingState);
        }
    }

    public OverlayBridgeSignedRoomPolicy? EnsureCurrentPolicy(
        DateTimeOffset now,
        TimeSpan policyLifetime,
        out OverlayBridgeRoomAuthorityMutationError error)
    {
        lock (_gate)
        {
            var policy = _pairing.EnsureCurrentPolicy(now, policyLifetime);
            if (policy.Policy.PolicyEpoch == _state.CurrentPolicyEpoch)
            {
                error = OverlayBridgeRoomAuthorityMutationError.None;
                return policy;
            }

            return TryPersistMutation(policy, out error) ? policy : null;
        }
    }

    public OverlayBridgePairingApprovalResult Approve(
        Guid requestId,
        OverlayBridgeMemberRole role,
        DateTimeOffset now,
        TimeSpan policyLifetime,
        out OverlayBridgeRoomAuthorityMutationError persistenceError)
    {
        lock (_gate)
        {
            var result = _pairing.Approve(requestId, role, now, policyLifetime);
            if (!result.IsApproved)
            {
                persistenceError = OverlayBridgeRoomAuthorityMutationError.None;
                return result;
            }

            if (TryPersistMutation(result.SignedPolicy!, out persistenceError))
            {
                return result;
            }

            return OverlayBridgePairingApprovalResult.Rejected(OverlayBridgePairingRejectionReason.PersistenceFailed);
        }
    }

    public OverlayBridgePairingRevocationResult Revoke(
        string? deviceId,
        DateTimeOffset now,
        TimeSpan policyLifetime,
        out OverlayBridgeRoomAuthorityMutationError persistenceError)
    {
        lock (_gate)
        {
            var result = _pairing.Revoke(deviceId, now, policyLifetime);
            if (!result.IsRevoked)
            {
                persistenceError = OverlayBridgeRoomAuthorityMutationError.None;
                return result;
            }

            if (TryPersistMutation(result.SignedPolicy!, out persistenceError))
            {
                return result;
            }

            return OverlayBridgePairingRevocationResult.Rejected(OverlayBridgePairingRejectionReason.PersistenceFailed);
        }
    }

    private bool TryPersistMutation(
        OverlayBridgeSignedRoomPolicy expectedPolicy,
        out OverlayBridgeRoomAuthorityMutationError error)
    {
        var candidate = _pairing.ExportRoomAuthorityState();
        if (candidate.CurrentPolicyEpoch <= _state.HighestPolicyEpoch
            || candidate.CurrentPolicyEpoch != expectedPolicy.Policy.PolicyEpoch)
        {
            _ = TryRefreshCurrentAuthority(forceRestorePairing: true);
            error = OverlayBridgeRoomAuthorityMutationError.PolicyEpochRegression;
            return false;
        }

        try
        {
            _repository.Save(candidate);
            _state = candidate;
            error = OverlayBridgeRoomAuthorityMutationError.None;
            return true;
        }
        catch (IOException)
        {
            _ = TryRefreshCurrentAuthority(forceRestorePairing: true);
            error = OverlayBridgeRoomAuthorityMutationError.PersistenceFailed;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            _ = TryRefreshCurrentAuthority(forceRestorePairing: true);
            error = OverlayBridgeRoomAuthorityMutationError.PersistenceFailed;
            return false;
        }
    }

    /// <summary>
    /// Refreshes from the durable public record. Any read/rehydration anomaly permanently closes
    /// this in-memory authority rather than allowing it to continue making decisions from a
    /// pre-conflict cache. A lower persisted epoch is also fail-closed: this running process has
    /// already observed a stronger rollback floor and must not accept a disk rollback.
    /// </summary>
    private bool TryRefreshCurrentAuthority(bool forceRestorePairing = false)
    {
        if (!_isUsable)
        {
            return false;
        }

        try
        {
            var loaded = _repository.Load(_key);
            return TryApplyLoadedAuthority(loaded, forceRestorePairing);
        }
        catch (IOException)
        {
            _isUsable = false;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            _isUsable = false;
            return false;
        }
        catch (ArgumentException)
        {
            _isUsable = false;
            return false;
        }
    }

    private bool TryEvaluateCurrentAuthority(Func<bool> evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        if (!_isUsable)
        {
            return false;
        }

        try
        {
            return _repository.TryEvaluateCurrent(_key, loaded =>
                TryApplyLoadedAuthority(loaded, forceRestorePairing: false) && evaluator());
        }
        catch (IOException)
        {
            _isUsable = false;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            _isUsable = false;
            return false;
        }
        catch (ArgumentException)
        {
            _isUsable = false;
            return false;
        }
    }

    private bool TryApplyLoadedAuthority(
        OverlayBridgeRoomAuthorityRepositoryLoadResult loaded,
        bool forceRestorePairing)
    {
        OverlayBridgeSignedRoomPolicy? loadedPolicy = null;
        if (loaded.Outcome != OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded
            || loaded.State is null
            || !_key.Matches(loaded.State.RoomId, loaded.State.RoomInstanceId)
            || loaded.State.HighestPolicyEpoch < _state.HighestPolicyEpoch
            || !loaded.State.TryRehydrate(_policySigner.OwnerIdentity, out loadedPolicy, out _)
            || loadedPolicy is null)
        {
            _isUsable = false;
            return false;
        }

        // Equal epochs must identify the same signed policy. The store itself refuses such a
        // conflicting write; treating it as fatal here also protects alternate repository
        // implementations and a manually replaced authority file.
        if (loaded.State.HighestPolicyEpoch == _state.HighestPolicyEpoch
            && !_state.IsCurrentPolicy(loadedPolicy, _policySigner.OwnerIdentity))
        {
            _isUsable = false;
            return false;
        }

        if (!forceRestorePairing
            && loaded.State.HighestPolicyEpoch == _state.HighestPolicyEpoch)
        {
            // Preserve locally held, explicitly ephemeral invite/pending-request state when
            // the durable membership authority has not changed.
            return true;
        }

        _state = loaded.State;
        _pairing = OverlayBridgePairingControlPlane.RestoreFromRoomAuthorityState(_state, _policySigner);
        return true;
    }

    private void EnsureFreshAuthorityOrThrow()
    {
        if (!TryRefreshCurrentAuthority())
        {
            throw new InvalidOperationException(
                "The durable Overlay Bridge room authority is unavailable or no longer current.");
        }
    }
}

internal sealed record OverlayBridgeDurableRoomAuthorityOpenResult(
    OverlayBridgeDurableRoomAuthority? Authority,
    bool Created,
    OverlayBridgeRoomAuthorityOpenError Error,
    OverlayBridgeRoomAuthorityStateError StateError)
{
    public bool IsSuccess => Authority is not null && Error == OverlayBridgeRoomAuthorityOpenError.None;

    public static OverlayBridgeDurableRoomAuthorityOpenResult Opened(OverlayBridgeDurableRoomAuthority authority) =>
        new(authority, false, OverlayBridgeRoomAuthorityOpenError.None, OverlayBridgeRoomAuthorityStateError.None);

    public static OverlayBridgeDurableRoomAuthorityOpenResult CreatedAuthority(OverlayBridgeDurableRoomAuthority authority) =>
        new(authority, true, OverlayBridgeRoomAuthorityOpenError.None, OverlayBridgeRoomAuthorityStateError.None);

    public static OverlayBridgeDurableRoomAuthorityOpenResult Rejected(
        OverlayBridgeRoomAuthorityOpenError error,
        OverlayBridgeRoomAuthorityStateError stateError) =>
        new(null, false, error, stateError);
}

internal enum OverlayBridgeRoomAuthorityOpenError
{
    None = 0,
    UnsupportedPersistedFormat = 1,
    InvalidPersistedAuthority = 2,
    InvalidInitialPolicyLifetime = 3,
    PersistenceFailed = 4
}

internal enum OverlayBridgeRoomAuthorityMutationError
{
    None = 0,
    PolicyEpochRegression = 1,
    PersistenceFailed = 2
}
