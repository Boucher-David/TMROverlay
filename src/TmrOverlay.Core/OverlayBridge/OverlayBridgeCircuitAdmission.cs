using System.Formats.Cbor;
using System.Security.Cryptography;
using TmrOverlay.Core.OverlayBridge.Relay;

namespace TmrOverlay.Core.OverlayBridge;

/// <summary>
/// The public half of the long-lived key that signs short-lived remote circuit admissions.
/// This is deliberately distinct from a room Owner device: the admission authority can be a
/// service key without becoming a room member or gaining access to protected fact bytes.
/// </summary>
internal sealed class OverlayBridgeCircuitAdmissionAuthorityKey
{
    private readonly byte[] subjectPublicKeyInfo;

    private OverlayBridgeCircuitAdmissionAuthorityKey(string keyId, byte[] subjectPublicKeyInfo)
    {
        KeyId = keyId;
        this.subjectPublicKeyInfo = subjectPublicKeyInfo;
    }

    public string KeyId { get; }

    public ReadOnlyMemory<byte> SubjectPublicKeyInfo => subjectPublicKeyInfo;

    public static OverlayBridgeCircuitAdmissionAuthorityKey Create(
        string keyId,
        ReadOnlySpan<byte> subjectPublicKeyInfo)
    {
        if (!OverlayBridgeIdentityValidation.IsValidDeviceId(keyId))
        {
            throw new ArgumentException("Admission-authority key identifiers must be compact ASCII identifiers.", nameof(keyId));
        }

        if (!OverlayBridgeIdentityValidation.IsP256SubjectPublicKeyInfo(subjectPublicKeyInfo))
        {
            throw new ArgumentException("Admission-authority keys require one complete ECDSA P-256 SPKI value.", nameof(subjectPublicKeyInfo));
        }

        return new OverlayBridgeCircuitAdmissionAuthorityKey(keyId, subjectPublicKeyInfo.ToArray());
    }

    internal bool Matches(ReadOnlySpan<byte> presentedSubjectPublicKeyInfo)
    {
        return CryptographicOperations.FixedTimeEquals(subjectPublicKeyInfo, presentedSubjectPublicKeyInfo);
    }
}

/// <summary>
/// One short-lived, post-negotiation authorization for exactly one Publisher/Viewer circuit.
/// It binds public device SPKIs rather than certificate names or thumbprints so an outer mTLS
/// host and the payload-blind relay can agree on the same immutable endpoint identities.
/// </summary>
internal sealed class OverlayBridgeCircuitAdmissionTicket
{
    private readonly byte[] ownerPolicyHash;
    private readonly byte[] publisherSubjectPublicKeyInfo;
    private readonly byte[] viewerSubjectPublicKeyInfo;
    private readonly byte[] circuitNonce;

    public OverlayBridgeCircuitAdmissionTicket(
        string authorityKeyId,
        Guid admissionId,
        OverlayBridgeProtocolVersion negotiatedProtocolVersion,
        OverlayBridgeRelayCircuitScope scope,
        OverlayBridgeSessionBinding session,
        ReadOnlySpan<byte> ownerPolicyHash,
        long ownerPolicyEpoch,
        OverlayBridgeDeviceIdentity publisherIdentity,
        OverlayBridgeMemberRole publisherRole,
        OverlayBridgeDeviceIdentity viewerIdentity,
        OverlayBridgeMemberRole viewerRole,
        OverlayBridgeCapability grantedCapabilities,
        string publisherLeaseId,
        long publisherLeaseEpoch,
        long publicationEpoch,
        Guid circuitId,
        ReadOnlySpan<byte> circuitNonce,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        ArgumentNullException.ThrowIfNull(negotiatedProtocolVersion);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(publisherIdentity);
        ArgumentNullException.ThrowIfNull(viewerIdentity);

        AuthorityKeyId = authorityKeyId;
        AdmissionId = admissionId;
        NegotiatedProtocolVersion = negotiatedProtocolVersion;
        Scope = scope;
        Session = session;
        this.ownerPolicyHash = ownerPolicyHash.ToArray();
        OwnerPolicyEpoch = ownerPolicyEpoch;
        PublisherDeviceId = publisherIdentity.DeviceId;
        publisherSubjectPublicKeyInfo = publisherIdentity.SubjectPublicKeyInfo.ToArray();
        PublisherRole = publisherRole;
        ViewerDeviceId = viewerIdentity.DeviceId;
        viewerSubjectPublicKeyInfo = viewerIdentity.SubjectPublicKeyInfo.ToArray();
        ViewerRole = viewerRole;
        GrantedCapabilities = grantedCapabilities;
        PublisherLeaseId = publisherLeaseId;
        PublisherLeaseEpoch = publisherLeaseEpoch;
        PublicationEpoch = publicationEpoch;
        CircuitId = circuitId;
        this.circuitNonce = circuitNonce.ToArray();
        IssuedAtUtc = issuedAtUtc.ToUniversalTime();
        ExpiresAtUtc = expiresAtUtc.ToUniversalTime();

        if (!TryValidate(out var error))
        {
            throw new ArgumentException($"Overlay Bridge circuit admission is invalid: {error}.", nameof(admissionId));
        }
    }

    public string AuthorityKeyId { get; }

    /// <summary>Unique opaque id used for terminal lifecycle signals and audit correlation.</summary>
    public Guid AdmissionId { get; }

    /// <summary>Exact version selected before the circuit was admitted, not a compatibility range.</summary>
    public OverlayBridgeProtocolVersion NegotiatedProtocolVersion { get; }

    public OverlayBridgeRelayCircuitScope Scope { get; }

    public OverlayBridgeSessionBinding Session { get; }

    public ReadOnlyMemory<byte> OwnerPolicyHash => ownerPolicyHash;

    public long OwnerPolicyEpoch { get; }

    public string PublisherDeviceId { get; }

    public ReadOnlyMemory<byte> PublisherSubjectPublicKeyInfo => publisherSubjectPublicKeyInfo;

    public OverlayBridgeMemberRole PublisherRole { get; }

    public string ViewerDeviceId { get; }

    public ReadOnlyMemory<byte> ViewerSubjectPublicKeyInfo => viewerSubjectPublicKeyInfo;

    public OverlayBridgeMemberRole ViewerRole { get; }

    public OverlayBridgeCapability GrantedCapabilities { get; }

    public string PublisherLeaseId { get; }

    public long PublisherLeaseEpoch { get; }

    public long PublicationEpoch { get; }

    public Guid CircuitId { get; }

    public ReadOnlyMemory<byte> CircuitNonce => circuitNonce;

    public DateTimeOffset IssuedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public bool MatchesPublisher(OverlayBridgeDeviceIdentity? identity) => MatchesIdentity(
        PublisherDeviceId,
        publisherSubjectPublicKeyInfo,
        identity);

    public bool MatchesViewer(OverlayBridgeDeviceIdentity? identity) => MatchesIdentity(
        ViewerDeviceId,
        viewerSubjectPublicKeyInfo,
        identity);

    public bool TryValidate(out OverlayBridgeCircuitAdmissionValidationError error)
    {
        if (!OverlayBridgeIdentityValidation.IsValidDeviceId(AuthorityKeyId)
            || AdmissionId == Guid.Empty)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidAdmissionIdentity;
            return false;
        }

        if (NegotiatedProtocolVersion is null
            || NegotiatedProtocolVersion.Major != OverlayBridgeProtocolVersion.Current.Major
            || NegotiatedProtocolVersion.Minor < 0
            || NegotiatedProtocolVersion.Minor > OverlayBridgeProtocolVersion.Current.Minor)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidProtocolVersion;
            return false;
        }

        if (!IsValidScope(Scope) || !IsValidSession(Session))
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidScopeOrSession;
            return false;
        }

        if (ownerPolicyHash.Length != SHA256.HashSizeInBytes || OwnerPolicyEpoch <= 0)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidPolicyBinding;
            return false;
        }

        if (!OverlayBridgeIdentityValidation.IsValidDeviceId(PublisherDeviceId)
            || !OverlayBridgeIdentityValidation.IsP256SubjectPublicKeyInfo(publisherSubjectPublicKeyInfo)
            || !IsPublisherRole(PublisherRole)
            || !OverlayBridgeIdentityValidation.IsValidDeviceId(ViewerDeviceId)
            || !OverlayBridgeIdentityValidation.IsP256SubjectPublicKeyInfo(viewerSubjectPublicKeyInfo)
            || !IsViewerRole(ViewerRole)
            || string.Equals(PublisherDeviceId, ViewerDeviceId, StringComparison.Ordinal)
            || publisherSubjectPublicKeyInfo.AsSpan().SequenceEqual(viewerSubjectPublicKeyInfo))
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidEndpointBinding;
            return false;
        }

        if (!OverlayBridgeFactContracts.IsKnownCapabilitySet(GrantedCapabilities)
            || !OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(PublisherLeaseId)
            || PublisherLeaseEpoch <= 0
            || PublicationEpoch <= 0
            || CircuitId == Guid.Empty
            || !OverlayBridgeChannelHelloContracts.IsValidCircuitNonce(circuitNonce))
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidCircuitBinding;
            return false;
        }

        if (IssuedAtUtc.Offset != TimeSpan.Zero
            || ExpiresAtUtc.Offset != TimeSpan.Zero
            || IssuedAtUtc == default
            || ExpiresAtUtc <= IssuedAtUtc
            || ExpiresAtUtc - IssuedAtUtc > OverlayBridgeCircuitAdmissionContracts.MaximumTicketLifetime)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidLifetime;
            return false;
        }

        error = OverlayBridgeCircuitAdmissionValidationError.None;
        return true;
    }

    internal OverlayBridgeRelayAuthenticatedCircuitBinding ToRelayCircuitBinding(long expiresAtMonotonicMilliseconds)
    {
        return new OverlayBridgeRelayAuthenticatedCircuitBinding(
            CircuitId,
            Scope,
            Session,
            PublisherDeviceId,
            ViewerDeviceId,
            Convert.ToHexString(ownerPolicyHash),
            OwnerPolicyEpoch,
            Convert.ToHexString(circuitNonce),
            PublisherLeaseId,
            PublisherLeaseEpoch,
            PublicationEpoch,
            GrantedCapabilities,
            expiresAtMonotonicMilliseconds,
            NegotiatedProtocolVersion,
            AdmissionId);
    }

    private static bool MatchesIdentity(
        string expectedDeviceId,
        ReadOnlySpan<byte> expectedSubjectPublicKeyInfo,
        OverlayBridgeDeviceIdentity? identity)
    {
        return identity is not null
            && string.Equals(expectedDeviceId, identity.DeviceId, StringComparison.Ordinal)
            && CryptographicOperations.FixedTimeEquals(
                expectedSubjectPublicKeyInfo,
                identity.SubjectPublicKeyInfo.Span);
    }

    private static bool IsValidScope(OverlayBridgeRelayCircuitScope? scope) =>
        scope is not null
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(scope.RoomId)
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(scope.RoomInstanceId)
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(scope.StreamId);

    private static bool IsValidSession(OverlayBridgeSessionBinding? session) =>
        session is not null
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(session.SessionId)
        && session.SessionEpoch > 0
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(session.TrackKey)
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(session.TeamCarKey);

    private static bool IsPublisherRole(OverlayBridgeMemberRole role) =>
        role is OverlayBridgeMemberRole.Owner or OverlayBridgeMemberRole.TeamMember;

    private static bool IsViewerRole(OverlayBridgeMemberRole role) =>
        role is OverlayBridgeMemberRole.Owner or OverlayBridgeMemberRole.TeamMember or OverlayBridgeMemberRole.ViewOnly;
}

/// <summary>ECDSA P-256 signature over the canonical ticket body.</summary>
internal sealed class OverlayBridgeSignedCircuitAdmissionTicket
{
    private readonly byte[] signature;

    public OverlayBridgeSignedCircuitAdmissionTicket(
        OverlayBridgeCircuitAdmissionTicket ticket,
        ReadOnlySpan<byte> signature)
    {
        Ticket = ticket ?? throw new ArgumentNullException(nameof(ticket));
        if (signature.Length != OverlayBridgeCircuitAdmissionContracts.P256SignatureBytes)
        {
            throw new ArgumentException("An Overlay Bridge circuit-admission signature must be 64 bytes.", nameof(signature));
        }

        this.signature = signature.ToArray();
    }

    public OverlayBridgeCircuitAdmissionTicket Ticket { get; }

    public ReadOnlyMemory<byte> Signature => signature;
}

/// <summary>Creates tickets only when the supplied private key matches the configured authority SPKI.</summary>
internal sealed class OverlayBridgeCircuitAdmissionSigner
{
    private readonly ECDsa authorityPrivateKey;

    public OverlayBridgeCircuitAdmissionSigner(
        OverlayBridgeCircuitAdmissionAuthorityKey authority,
        ECDsa authorityPrivateKey)
    {
        Authority = authority ?? throw new ArgumentNullException(nameof(authority));
        this.authorityPrivateKey = authorityPrivateKey ?? throw new ArgumentNullException(nameof(authorityPrivateKey));
        if (!Authority.Matches(authorityPrivateKey.ExportSubjectPublicKeyInfo()))
        {
            throw new ArgumentException("The admission signing key must match the configured authority SPKI.", nameof(authorityPrivateKey));
        }
    }

    public OverlayBridgeCircuitAdmissionAuthorityKey Authority { get; }

    public OverlayBridgeSignedCircuitAdmissionTicket Sign(OverlayBridgeCircuitAdmissionTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (!string.Equals(ticket.AuthorityKeyId, Authority.KeyId, StringComparison.Ordinal))
        {
            throw new ArgumentException("An authority may only sign tickets naming its own key id.", nameof(ticket));
        }

        var signature = authorityPrivateKey.SignData(
            OverlayBridgeCircuitAdmissionCborCodec.Encode(ticket),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new OverlayBridgeSignedCircuitAdmissionTicket(ticket, signature);
    }
}

/// <summary>
/// Small host-facing verifier seam. An ASP.NET Core relay can call this before allocating a
/// circuit and consume only the accepted <see cref="OverlayBridgeCircuitAdmissionValidationResult.CircuitBinding"/>.
/// It receives no fact payload and does not open sockets.
/// </summary>
internal interface IOverlayBridgeCircuitAdmissionVerifier
{
    OverlayBridgeCircuitAdmissionValidationResult Validate(
        OverlayBridgeSignedCircuitAdmissionTicket? ticket,
        OverlayBridgeCircuitAdmissionVerificationRequest? request);
}

/// <summary>All evidence which an outer mTLS/control-plane host has authenticated for one validation.</summary>
internal sealed record OverlayBridgeCircuitAdmissionVerificationRequest(
    OverlayBridgeSignedRoomPolicy SignedPolicy,
    OverlayBridgeDeviceIdentity ExpectedOwnerIdentity,
    OverlayBridgeDeviceIdentity AuthenticatedPublisherIdentity,
    OverlayBridgeDeviceIdentity LocalViewerIdentity,
    DateTimeOffset VerifiedAtUtc,
    long ObservedMonotonicMilliseconds,
    string MonotonicClockId,
    OverlayBridgeCircuitAdmissionEndpointRole ClaimingEndpointRole);

/// <summary>
/// The one endpoint which is consuming a signed admission.  The relay/control-plane host makes
/// a separate claim for its Publisher and Viewer connections; a ticket is not a bearer token
/// that can be replayed to open an arbitrary number of either endpoint.
/// </summary>
internal enum OverlayBridgeCircuitAdmissionEndpointRole
{
    Publisher = 1,
    Viewer = 2
}

internal enum OverlayBridgeCircuitAdmissionEndpointClaimError
{
    None = 0,
    InvalidRequest = 1,
    EndpointIdentityMismatch = 2,
    TicketExpired = 3,
    TicketBindingMismatch = 4,
    EndpointAlreadyClaimed = 5,
    TerminalTombstone = 6,
    RegistryCapacityExceeded = 7
}

internal sealed record OverlayBridgeCircuitAdmissionEndpointClaimResult(
    OverlayBridgeCircuitAdmissionEndpointClaimError Error)
{
    public bool IsAccepted => Error == OverlayBridgeCircuitAdmissionEndpointClaimError.None;

    public static OverlayBridgeCircuitAdmissionEndpointClaimResult Accepted { get; } =
        new(OverlayBridgeCircuitAdmissionEndpointClaimError.None);

    public static OverlayBridgeCircuitAdmissionEndpointClaimResult Rejected(
        OverlayBridgeCircuitAdmissionEndpointClaimError error) => new(error);
}

/// <summary>
/// Thread-safe, bounded replay fence for endpoint admission. It stores only public ticket
/// bindings and terminal state; no TLS material, invite, or fact payload enters this registry.
/// Expired and explicitly closed admissions remain tombstoned for the lifetime of the in-memory
/// registry, and capacity pressure fails closed rather than evicting a live replay fence.
/// </summary>
internal sealed class OverlayBridgeCircuitAdmissionEndpointClaimRegistry
{
    private const int DefaultMaximumEntries = 2_048;
    private readonly object gate = new();
    private readonly int maximumEntries;
    private readonly Dictionary<Guid, Entry> entries = [];

    public OverlayBridgeCircuitAdmissionEndpointClaimRegistry(int maximumEntries = DefaultMaximumEntries)
    {
        if (maximumEntries is <= 0 or > 16_384)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        }

        this.maximumEntries = maximumEntries;
    }

    public OverlayBridgeCircuitAdmissionEndpointClaimResult TryClaim(
        OverlayBridgeCircuitAdmissionTicket? ticket,
        OverlayBridgeCircuitAdmissionEndpointRole endpointRole,
        OverlayBridgeDeviceIdentity? endpointIdentity,
        string? monotonicClockId,
        long observedMonotonicMilliseconds,
        long expiresAtMonotonicMilliseconds)
    {
        if (ticket is null
            || endpointIdentity is null
            || !IsValidEndpointRole(endpointRole)
            || monotonicClockId is null
            || !OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(monotonicClockId)
            || observedMonotonicMilliseconds < 0
            || expiresAtMonotonicMilliseconds <= observedMonotonicMilliseconds)
        {
            return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                OverlayBridgeCircuitAdmissionEndpointClaimError.InvalidRequest);
        }

        if (!MatchesEndpoint(ticket, endpointRole, endpointIdentity))
        {
            return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                OverlayBridgeCircuitAdmissionEndpointClaimError.EndpointIdentityMismatch);
        }

        lock (gate)
        {
            if (entries.TryGetValue(ticket.AdmissionId, out var existing))
            {
                if (!existing.Matches(ticket, monotonicClockId, expiresAtMonotonicMilliseconds))
                {
                    return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                        OverlayBridgeCircuitAdmissionEndpointClaimError.TicketBindingMismatch);
                }

                if (existing.IsTerminal || observedMonotonicMilliseconds >= existing.ExpiresAtMonotonicMilliseconds)
                {
                    existing.IsTerminal = true;
                    return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                        observedMonotonicMilliseconds >= existing.ExpiresAtMonotonicMilliseconds
                            ? OverlayBridgeCircuitAdmissionEndpointClaimError.TicketExpired
                            : OverlayBridgeCircuitAdmissionEndpointClaimError.TerminalTombstone);
                }

                if (existing.IsClaimed(endpointRole))
                {
                    return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                        OverlayBridgeCircuitAdmissionEndpointClaimError.EndpointAlreadyClaimed);
                }

                existing.Claim(endpointRole);
                return OverlayBridgeCircuitAdmissionEndpointClaimResult.Accepted;
            }

            PruneExpiredTombstones(observedMonotonicMilliseconds);
            if (entries.Count >= maximumEntries)
            {
                return OverlayBridgeCircuitAdmissionEndpointClaimResult.Rejected(
                    OverlayBridgeCircuitAdmissionEndpointClaimError.RegistryCapacityExceeded);
            }

            var entry = new Entry(ticket, monotonicClockId, expiresAtMonotonicMilliseconds);
            entry.Claim(endpointRole);
            entries.Add(ticket.AdmissionId, entry);
            return OverlayBridgeCircuitAdmissionEndpointClaimResult.Accepted;
        }
    }

    /// <summary>
    /// Records an authenticated terminal lifecycle event before a late endpoint can consume the
    /// remaining half of a ticket. The caller must retain the original ticket; the signal alone
    /// intentionally cannot manufacture a tombstone for an unknown admission id.
    /// </summary>
    public bool TryTombstone(
        OverlayBridgeCircuitAdmissionTicket? ticket,
        OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal? signal,
        string? monotonicClockId,
        long observedMonotonicMilliseconds,
        long expiresAtMonotonicMilliseconds)
    {
        if (ticket is null
            || signal is null
            || !signal.Matches(ticket)
            || monotonicClockId is null
            || !OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(monotonicClockId)
            || observedMonotonicMilliseconds < 0
            || expiresAtMonotonicMilliseconds <= observedMonotonicMilliseconds)
        {
            return false;
        }

        lock (gate)
        {
            if (entries.TryGetValue(ticket.AdmissionId, out var existing))
            {
                if (!existing.Matches(ticket, monotonicClockId, expiresAtMonotonicMilliseconds))
                {
                    return false;
                }

                existing.IsTerminal = true;
                return true;
            }

            PruneExpiredTombstones(observedMonotonicMilliseconds);
            if (entries.Count >= maximumEntries)
            {
                return false;
            }

            var tombstone = new Entry(ticket, monotonicClockId, expiresAtMonotonicMilliseconds)
            {
                IsTerminal = true
            };
            entries.Add(ticket.AdmissionId, tombstone);
            return true;
        }
    }

    private void PruneExpiredTombstones(long observedMonotonicMilliseconds)
    {
        // A ticket is independently lifetime-checked from signed UTC before this registry is
        // reached. Removing only already-expired entries therefore cannot make an unexpired
        // endpoint reusable, while retaining every live/tombstoned admission fails closed.
        var expired = entries
            .Where(pair => observedMonotonicMilliseconds >= pair.Value.ExpiresAtMonotonicMilliseconds)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var admissionId in expired)
        {
            entries.Remove(admissionId);
        }
    }

    private static bool IsValidEndpointRole(OverlayBridgeCircuitAdmissionEndpointRole role) =>
        role is OverlayBridgeCircuitAdmissionEndpointRole.Publisher
            or OverlayBridgeCircuitAdmissionEndpointRole.Viewer;

    private static bool MatchesEndpoint(
        OverlayBridgeCircuitAdmissionTicket ticket,
        OverlayBridgeCircuitAdmissionEndpointRole role,
        OverlayBridgeDeviceIdentity identity) => role switch
    {
        OverlayBridgeCircuitAdmissionEndpointRole.Publisher => ticket.MatchesPublisher(identity),
        OverlayBridgeCircuitAdmissionEndpointRole.Viewer => ticket.MatchesViewer(identity),
        _ => false
    };

    private sealed class Entry
    {
        private readonly byte[] ticketFingerprint;

        public Entry(
            OverlayBridgeCircuitAdmissionTicket ticket,
            string monotonicClockId,
            long expiresAtMonotonicMilliseconds)
        {
            ticketFingerprint = SHA256.HashData(OverlayBridgeCircuitAdmissionCborCodec.Encode(ticket));
            MonotonicClockId = monotonicClockId;
            ExpiresAtMonotonicMilliseconds = expiresAtMonotonicMilliseconds;
        }

        public string MonotonicClockId { get; }

        public long ExpiresAtMonotonicMilliseconds { get; }

        public bool PublisherClaimed { get; private set; }

        public bool ViewerClaimed { get; private set; }

        public bool IsTerminal { get; set; }

        public bool Matches(
            OverlayBridgeCircuitAdmissionTicket ticket,
            string monotonicClockId,
            long expiresAtMonotonicMilliseconds) =>
            string.Equals(MonotonicClockId, monotonicClockId, StringComparison.Ordinal)
            && ExpiresAtMonotonicMilliseconds == expiresAtMonotonicMilliseconds
            && CryptographicOperations.FixedTimeEquals(
                ticketFingerprint,
                SHA256.HashData(OverlayBridgeCircuitAdmissionCborCodec.Encode(ticket)));

        public bool IsClaimed(OverlayBridgeCircuitAdmissionEndpointRole role) => role switch
        {
            OverlayBridgeCircuitAdmissionEndpointRole.Publisher => PublisherClaimed,
            OverlayBridgeCircuitAdmissionEndpointRole.Viewer => ViewerClaimed,
            _ => true
        };

        public void Claim(OverlayBridgeCircuitAdmissionEndpointRole role)
        {
            switch (role)
            {
                case OverlayBridgeCircuitAdmissionEndpointRole.Publisher:
                    PublisherClaimed = true;
                    break;
                case OverlayBridgeCircuitAdmissionEndpointRole.Viewer:
                    ViewerClaimed = true;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(role));
            }
        }
    }
}

/// <summary>
/// Validates the ticket signature, owner policy, exact public endpoint identities, roles, policy
/// epoch/hash, and remaining lifetime before deriving the relay's monotonic circuit expiry.
/// </summary>
internal sealed class OverlayBridgeSignedCircuitAdmissionVerifier : IOverlayBridgeCircuitAdmissionVerifier
{
    private readonly OverlayBridgeCircuitAdmissionAuthorityKey authority;
    private readonly IOverlayBridgeCurrentRoomPolicyAuthority currentRoomPolicyAuthority;
    private readonly OverlayBridgeCircuitAdmissionEndpointClaimRegistry endpointClaims;

    public OverlayBridgeSignedCircuitAdmissionVerifier(
        OverlayBridgeCircuitAdmissionAuthorityKey authority,
        IOverlayBridgeCurrentRoomPolicyAuthority currentRoomPolicyAuthority,
        OverlayBridgeCircuitAdmissionEndpointClaimRegistry endpointClaims)
    {
        this.authority = authority ?? throw new ArgumentNullException(nameof(authority));
        this.currentRoomPolicyAuthority = currentRoomPolicyAuthority
            ?? throw new ArgumentNullException(nameof(currentRoomPolicyAuthority));
        this.endpointClaims = endpointClaims ?? throw new ArgumentNullException(nameof(endpointClaims));
    }

    public OverlayBridgeCircuitAdmissionValidationResult Validate(
        OverlayBridgeSignedCircuitAdmissionTicket? signedTicket,
        OverlayBridgeCircuitAdmissionVerificationRequest? request)
    {
        if (signedTicket is null || request is null
            || request.SignedPolicy is null
            || request.ExpectedOwnerIdentity is null
            || request.AuthenticatedPublisherIdentity is null
            || request.LocalViewerIdentity is null
            || request.VerifiedAtUtc == default
            || request.ObservedMonotonicMilliseconds < 0
            || !OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(request.MonotonicClockId)
            || request.ClaimingEndpointRole is not (OverlayBridgeCircuitAdmissionEndpointRole.Publisher
                or OverlayBridgeCircuitAdmissionEndpointRole.Viewer))
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.MissingRequiredEvidence);
        }

        var verifiedAtUtc = request.VerifiedAtUtc.ToUniversalTime();
        if (!TryVerifySignatureAndLifetime(signedTicket, authority, verifiedAtUtc, out var signatureError))
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(signatureError);
        }

        var ticket = signedTicket.Ticket;
        if (!OverlayBridgeRoomPolicySigner.TryVerify(
                request.SignedPolicy,
                request.ExpectedOwnerIdentity,
                verifiedAtUtc,
                out _))
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.PolicyVerificationFailed);
        }

        if (!currentRoomPolicyAuthority.IsExactCurrentPolicy(
                request.SignedPolicy,
                request.ExpectedOwnerIdentity,
                verifiedAtUtc))
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.PolicyIsNotDurablyCurrent);
        }

        var policy = request.SignedPolicy.Policy;
        if (!string.Equals(ticket.Scope.RoomId, policy.RoomId, StringComparison.Ordinal)
            || !string.Equals(ticket.Scope.RoomInstanceId, policy.RoomInstanceId, StringComparison.Ordinal)
            || ticket.OwnerPolicyEpoch != policy.PolicyEpoch
            || !CryptographicOperations.FixedTimeEquals(ticket.OwnerPolicyHash.Span, request.SignedPolicy.PolicyHashSha256.Span)
            || ticket.IssuedAtUtc < policy.IssuedAtUtc
            || ticket.ExpiresAtUtc > policy.ExpiresAtUtc)
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.PolicyBindingMismatch);
        }

        if (!ticket.MatchesPublisher(request.AuthenticatedPublisherIdentity)
            || !ticket.MatchesViewer(request.LocalViewerIdentity))
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.EndpointIdentityMismatch);
        }

        if (!TryResolvePolicyMembership(policy, request.AuthenticatedPublisherIdentity, out var publisherRole, out var publisherCapabilities)
            || !TryResolvePolicyMembership(policy, request.LocalViewerIdentity, out var viewerRole, out var viewerCapabilities)
            || publisherRole != ticket.PublisherRole
            || viewerRole != ticket.ViewerRole
            || (ticket.GrantedCapabilities & ~publisherCapabilities) != OverlayBridgeCapability.None
            || (ticket.GrantedCapabilities & ~viewerCapabilities) != OverlayBridgeCapability.None)
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.PolicyMembershipMismatch);
        }

        var remaining = ticket.ExpiresAtUtc - verifiedAtUtc;
        if (remaining <= TimeSpan.Zero
            || remaining.TotalMilliseconds > long.MaxValue - request.ObservedMonotonicMilliseconds)
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.TicketExpired);
        }

        var remainingMilliseconds = Math.Max(1L, (long)Math.Ceiling(remaining.TotalMilliseconds));
        var expiresAtMonotonicMilliseconds = checked(request.ObservedMonotonicMilliseconds + remainingMilliseconds);
        var claimingIdentity = request.ClaimingEndpointRole == OverlayBridgeCircuitAdmissionEndpointRole.Publisher
            ? request.AuthenticatedPublisherIdentity
            : request.LocalViewerIdentity;
        var claim = endpointClaims.TryClaim(
            ticket,
            request.ClaimingEndpointRole,
            claimingIdentity,
            request.MonotonicClockId,
            request.ObservedMonotonicMilliseconds,
            expiresAtMonotonicMilliseconds);
        if (!claim.IsAccepted)
        {
            return OverlayBridgeCircuitAdmissionValidationResult.Rejected(
                OverlayBridgeCircuitAdmissionValidationError.EndpointClaimRejected);
        }

        return OverlayBridgeCircuitAdmissionValidationResult.Accepted(
            ticket,
            ticket.ToRelayCircuitBinding(expiresAtMonotonicMilliseconds),
            expiresAtMonotonicMilliseconds,
            request.MonotonicClockId,
            request.ObservedMonotonicMilliseconds,
            request.ClaimingEndpointRole);
    }

    public static bool TryVerifySignatureAndLifetime(
        OverlayBridgeSignedCircuitAdmissionTicket? signedTicket,
        OverlayBridgeCircuitAdmissionAuthorityKey? expectedAuthority,
        DateTimeOffset verifiedAtUtc,
        out OverlayBridgeCircuitAdmissionValidationError error)
    {
        if (signedTicket is null || expectedAuthority is null || verifiedAtUtc == default)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.MissingRequiredEvidence;
            return false;
        }

        var ticket = signedTicket.Ticket;
        if (!ticket.TryValidate(out error))
        {
            return false;
        }

        if (!string.Equals(ticket.AuthorityKeyId, expectedAuthority.KeyId, StringComparison.Ordinal))
        {
            error = OverlayBridgeCircuitAdmissionValidationError.AuthorityKeyMismatch;
            return false;
        }

        var now = verifiedAtUtc.ToUniversalTime();
        if (now < ticket.IssuedAtUtc)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.TicketNotYetValid;
            return false;
        }

        if (now >= ticket.ExpiresAtUtc)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.TicketExpired;
            return false;
        }

        try
        {
            using var verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(expectedAuthority.SubjectPublicKeyInfo.Span, out var bytesRead);
            if (bytesRead != expectedAuthority.SubjectPublicKeyInfo.Length
                || verifier.KeySize != 256
                || !verifier.VerifyData(
                    OverlayBridgeCircuitAdmissionCborCodec.Encode(ticket),
                    signedTicket.Signature.Span,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                error = OverlayBridgeCircuitAdmissionValidationError.InvalidSignature;
                return false;
            }
        }
        catch (CryptographicException)
        {
            error = OverlayBridgeCircuitAdmissionValidationError.InvalidSignature;
            return false;
        }

        error = OverlayBridgeCircuitAdmissionValidationError.None;
        return true;
    }

    private static bool TryResolvePolicyMembership(
        OverlayBridgeRoomPolicy policy,
        OverlayBridgeDeviceIdentity identity,
        out OverlayBridgeMemberRole role,
        out OverlayBridgeCapability capabilities)
    {
        if (policy.OwnerBinding.Matches(identity))
        {
            role = OverlayBridgeMemberRole.Owner;
            capabilities = OverlayBridgeFactContracts.FirstRemoteReleaseCapabilities;
            return true;
        }

        if (policy.TryFindApprovedDevice(identity, out var approved) && approved is not null)
        {
            role = approved.Role;
            capabilities = approved.GrantedCapabilities;
            return true;
        }

        role = default;
        capabilities = OverlayBridgeCapability.None;
        return false;
    }
}

/// <summary>Accepted relay binding or a stable rejection reason; no telemetry enters this result.</summary>
internal sealed record OverlayBridgeCircuitAdmissionValidationResult(
    OverlayBridgeCircuitAdmissionValidationError Error,
    OverlayBridgeCircuitAdmissionTicket? Ticket,
    OverlayBridgeRelayAuthenticatedCircuitBinding? CircuitBinding,
    long? ExpiresAtMonotonicMilliseconds,
    string? MonotonicClockId,
    long? ValidatedAtMonotonicMilliseconds,
    OverlayBridgeCircuitAdmissionEndpointRole? ClaimedEndpointRole)
{
    public bool IsAccepted => Error == OverlayBridgeCircuitAdmissionValidationError.None
        && Ticket is not null
        && CircuitBinding is not null
        && ExpiresAtMonotonicMilliseconds is not null
        && ValidatedAtMonotonicMilliseconds is not null
        && (ClaimedEndpointRole is OverlayBridgeCircuitAdmissionEndpointRole.Publisher
            or OverlayBridgeCircuitAdmissionEndpointRole.Viewer)
        && OverlayBridgeChannelHelloContracts.IsValidOpaqueIdentifier(MonotonicClockId);

    public static OverlayBridgeCircuitAdmissionValidationResult Accepted(
        OverlayBridgeCircuitAdmissionTicket ticket,
        OverlayBridgeRelayAuthenticatedCircuitBinding circuitBinding,
        long expiresAtMonotonicMilliseconds,
        string monotonicClockId,
        long validatedAtMonotonicMilliseconds,
        OverlayBridgeCircuitAdmissionEndpointRole claimedEndpointRole) => new(
            OverlayBridgeCircuitAdmissionValidationError.None,
            ticket,
            circuitBinding,
            expiresAtMonotonicMilliseconds,
            monotonicClockId,
            validatedAtMonotonicMilliseconds,
            claimedEndpointRole);

    public static OverlayBridgeCircuitAdmissionValidationResult Rejected(
        OverlayBridgeCircuitAdmissionValidationError error) => new(error, null, null, null, null, null, null);
}

/// <summary>
/// A control-plane event that has already been authenticated by the remote host.  It contains
/// no command supplied by a fact frame: the ingress accepts it only when every immutable ticket
/// binding matches its currently admitted circuit, then closes that circuit permanently.
/// </summary>
internal sealed class OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal
{
    private readonly byte[] ownerPolicyHash;

    private OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal(
        Guid admissionId,
        Guid circuitId,
        string roomId,
        string roomInstanceId,
        ReadOnlySpan<byte> ownerPolicyHash,
        long admittedPolicyEpoch,
        OverlayBridgeCircuitAdmissionTerminalReason reason,
        long resultingPolicyEpoch)
    {
        AdmissionId = admissionId;
        CircuitId = circuitId;
        RoomId = roomId;
        RoomInstanceId = roomInstanceId;
        this.ownerPolicyHash = ownerPolicyHash.ToArray();
        AdmittedPolicyEpoch = admittedPolicyEpoch;
        Reason = reason;
        ResultingPolicyEpoch = resultingPolicyEpoch;
    }

    public Guid AdmissionId { get; }

    public Guid CircuitId { get; }

    public string RoomId { get; }

    public string RoomInstanceId { get; }

    public ReadOnlyMemory<byte> OwnerPolicyHash => ownerPolicyHash;

    public long AdmittedPolicyEpoch { get; }

    public OverlayBridgeCircuitAdmissionTerminalReason Reason { get; }

    /// <summary>
    /// Required for policy mutation signals so a stale prior policy cannot close a new circuit.
    /// It is zero only for an explicit circuit-disconnect signal.
    /// </summary>
    public long ResultingPolicyEpoch { get; }

    public static OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal Create(
        OverlayBridgeCircuitAdmissionTicket ticket,
        OverlayBridgeCircuitAdmissionTerminalReason reason,
        long resultingPolicyEpoch = 0)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (reason == OverlayBridgeCircuitAdmissionTerminalReason.None)
        {
            throw new ArgumentOutOfRangeException(nameof(reason));
        }

        if (reason is OverlayBridgeCircuitAdmissionTerminalReason.PolicySuperseded
            or OverlayBridgeCircuitAdmissionTerminalReason.Revoked)
        {
            if (resultingPolicyEpoch <= ticket.OwnerPolicyEpoch)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(resultingPolicyEpoch),
                    "A policy mutation must name a strictly newer owner-policy epoch.");
            }
        }
        else if (resultingPolicyEpoch != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(resultingPolicyEpoch),
                "Only a policy mutation carries a resulting owner-policy epoch.");
        }

        return new OverlayBridgeVerifiedCircuitAdmissionLifecycleSignal(
            ticket.AdmissionId,
            ticket.CircuitId,
            ticket.Scope.RoomId,
            ticket.Scope.RoomInstanceId,
            ticket.OwnerPolicyHash.Span,
            ticket.OwnerPolicyEpoch,
            reason,
            resultingPolicyEpoch);
    }

    internal bool Matches(OverlayBridgeCircuitAdmissionTicket ticket)
    {
        return AdmissionId == ticket.AdmissionId
            && CircuitId == ticket.CircuitId
            && string.Equals(RoomId, ticket.Scope.RoomId, StringComparison.Ordinal)
            && string.Equals(RoomInstanceId, ticket.Scope.RoomInstanceId, StringComparison.Ordinal)
            && AdmittedPolicyEpoch == ticket.OwnerPolicyEpoch
            && CryptographicOperations.FixedTimeEquals(ownerPolicyHash, ticket.OwnerPolicyHash.Span);
    }

    internal bool Matches(OverlayBridgeRelayAuthenticatedCircuitBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return binding.AdmissionId != Guid.Empty
            && AdmissionId == binding.AdmissionId
            && CircuitId == binding.CircuitId
            && string.Equals(RoomId, binding.Scope.RoomId, StringComparison.Ordinal)
            && string.Equals(RoomInstanceId, binding.Scope.RoomInstanceId, StringComparison.Ordinal)
            && AdmittedPolicyEpoch == binding.OwnerPolicyEpoch
            && CryptographicOperations.FixedTimeEquals(ownerPolicyHash, Convert.FromHexString(binding.OwnerPolicyHash));
    }
}

internal enum OverlayBridgeCircuitAdmissionTerminalReason
{
    None = 0,
    /// <summary>A newer owner policy replaced the one bound into this circuit.</summary>
    PolicySuperseded = 1,
    /// <summary>A newer owner policy removed or denied an endpoint on this circuit.</summary>
    Revoked = 2,
    /// <summary>The signed admission lifetime elapsed on the receiver's monotonic clock.</summary>
    AdmissionExpired = 3,
    /// <summary>Authenticated remote host explicitly closed this one circuit.</summary>
    CircuitClosed = 4
}

internal static class OverlayBridgeCircuitAdmissionContracts
{
    public const int CurrentTicketFormatVersion = 1;
    public const int MaximumEncodedTicketBytes = 12 * 1024;
    public const int P256SignatureBytes = 64;
    public static readonly TimeSpan MaximumTicketLifetime = TimeSpan.FromMinutes(10);
}

internal enum OverlayBridgeCircuitAdmissionValidationError
{
    None = 0,
    MissingRequiredEvidence = 1,
    InvalidAdmissionIdentity = 2,
    InvalidProtocolVersion = 3,
    InvalidScopeOrSession = 4,
    InvalidPolicyBinding = 5,
    InvalidEndpointBinding = 6,
    InvalidCircuitBinding = 7,
    InvalidLifetime = 8,
    AuthorityKeyMismatch = 9,
    TicketNotYetValid = 10,
    TicketExpired = 11,
    InvalidSignature = 12,
    PolicyVerificationFailed = 13,
    PolicyBindingMismatch = 14,
    EndpointIdentityMismatch = 15,
    PolicyMembershipMismatch = 16,
    PolicyIsNotDurablyCurrent = 17,
    EndpointClaimRejected = 18,
    ClockBindingMismatch = 19
}

/// <summary>Canonical, bounded ticket body. The signature remains outside this CBOR object.</summary>
internal static class OverlayBridgeCircuitAdmissionCborCodec
{
    private const int RootFields = 25;
    private const int SessionFields = 4;

    public static byte[] Encode(OverlayBridgeCircuitAdmissionTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (!ticket.TryValidate(out var error))
        {
            throw new ArgumentException($"Cannot encode invalid Overlay Bridge circuit admission: {error}.", nameof(ticket));
        }

        var writer = new CborWriter(CborConformanceMode.Canonical);
        writer.WriteStartMap(RootFields);
        Write(writer, 1, OverlayBridgeCircuitAdmissionContracts.CurrentTicketFormatVersion);
        Write(writer, 2, ticket.AuthorityKeyId);
        Write(writer, 3, ticket.AdmissionId.ToByteArray());
        Write(writer, 4, ticket.NegotiatedProtocolVersion.Major);
        Write(writer, 5, ticket.NegotiatedProtocolVersion.Minor);
        Write(writer, 6, ticket.Scope.RoomId);
        Write(writer, 7, ticket.Scope.RoomInstanceId);
        Write(writer, 8, ticket.Scope.StreamId);
        writer.WriteInt32(9);
        writer.WriteStartMap(SessionFields);
        Write(writer, 1, ticket.Session.SessionId);
        Write(writer, 2, ticket.Session.SessionEpoch);
        Write(writer, 3, ticket.Session.TrackKey);
        Write(writer, 4, ticket.Session.TeamCarKey);
        writer.WriteEndMap();
        Write(writer, 10, ticket.OwnerPolicyHash.Span);
        Write(writer, 11, ticket.OwnerPolicyEpoch);
        Write(writer, 12, ticket.PublisherDeviceId);
        Write(writer, 13, ticket.PublisherSubjectPublicKeyInfo.Span);
        Write(writer, 14, (int)ticket.PublisherRole);
        Write(writer, 15, ticket.ViewerDeviceId);
        Write(writer, 16, ticket.ViewerSubjectPublicKeyInfo.Span);
        Write(writer, 17, (int)ticket.ViewerRole);
        Write(writer, 18, (int)ticket.GrantedCapabilities);
        Write(writer, 19, ticket.PublisherLeaseId);
        Write(writer, 20, ticket.PublisherLeaseEpoch);
        Write(writer, 21, ticket.PublicationEpoch);
        Write(writer, 22, ticket.CircuitId.ToByteArray());
        Write(writer, 23, ticket.CircuitNonce.Span);
        Write(writer, 24, ticket.IssuedAtUtc.UtcDateTime.Ticks);
        Write(writer, 25, ticket.ExpiresAtUtc.UtcDateTime.Ticks);
        writer.WriteEndMap();
        var payload = writer.Encode();
        if (payload.Length > OverlayBridgeCircuitAdmissionContracts.MaximumEncodedTicketBytes)
        {
            throw new InvalidOperationException("Overlay Bridge circuit admission exceeds its bounded canonical-CBOR limit.");
        }

        return payload;
    }

    public static bool TryDecode(
        ReadOnlyMemory<byte> payload,
        out OverlayBridgeCircuitAdmissionTicket? ticket,
        out OverlayBridgeCircuitAdmissionDecodeError error)
    {
        ticket = null;
        if (payload.IsEmpty)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.EmptyPayload;
            return false;
        }

        if (payload.Length > OverlayBridgeCircuitAdmissionContracts.MaximumEncodedTicketBytes)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.OversizedPayload;
            return false;
        }

        try
        {
            var reader = new CborReader(payload, CborConformanceMode.Canonical);
            var count = reader.ReadStartMap();
            if (count is not { } rootCount || rootCount != RootFields)
            {
                error = OverlayBridgeCircuitAdmissionDecodeError.InvalidMapLength;
                return false;
            }

            var previous = 0;
            var format = 0;
            string? authorityKeyId = null;
            Guid admissionId = Guid.Empty;
            var major = 0;
            var minor = -1;
            string? roomId = null;
            string? roomInstanceId = null;
            string? streamId = null;
            OverlayBridgeSessionBinding? session = null;
            byte[]? policyHash = null;
            long policyEpoch = 0;
            string? publisherDeviceId = null;
            byte[]? publisherSpki = null;
            OverlayBridgeMemberRole publisherRole = default;
            string? viewerDeviceId = null;
            byte[]? viewerSpki = null;
            OverlayBridgeMemberRole viewerRole = default;
            OverlayBridgeCapability capabilities = default;
            string? publisherLeaseId = null;
            long publisherLeaseEpoch = 0;
            long publicationEpoch = 0;
            Guid circuitId = Guid.Empty;
            byte[]? nonce = null;
            long issuedTicks = 0;
            long expiresTicks = 0;

            for (var index = 0; index < rootCount; index++)
            {
                var key = ReadNextKey(reader, ref previous);
                switch (key)
                {
                    case 1: format = reader.ReadInt32(); break;
                    case 2: authorityKeyId = ReadBoundedText(reader); break;
                    case 3: admissionId = ReadGuid(reader); break;
                    case 4: major = reader.ReadInt32(); break;
                    case 5: minor = reader.ReadInt32(); break;
                    case 6: roomId = ReadBoundedText(reader); break;
                    case 7: roomInstanceId = ReadBoundedText(reader); break;
                    case 8: streamId = ReadBoundedText(reader); break;
                    case 9: session = ReadSession(reader); break;
                    case 10: policyHash = ReadExactBytes(reader, SHA256.HashSizeInBytes); break;
                    case 11: policyEpoch = reader.ReadInt64(); break;
                    case 12: publisherDeviceId = ReadBoundedText(reader); break;
                    case 13: publisherSpki = ReadBoundedSpki(reader); break;
                    case 14: publisherRole = (OverlayBridgeMemberRole)reader.ReadInt32(); break;
                    case 15: viewerDeviceId = ReadBoundedText(reader); break;
                    case 16: viewerSpki = ReadBoundedSpki(reader); break;
                    case 17: viewerRole = (OverlayBridgeMemberRole)reader.ReadInt32(); break;
                    case 18: capabilities = (OverlayBridgeCapability)reader.ReadInt32(); break;
                    case 19: publisherLeaseId = ReadBoundedText(reader); break;
                    case 20: publisherLeaseEpoch = reader.ReadInt64(); break;
                    case 21: publicationEpoch = reader.ReadInt64(); break;
                    case 22: circuitId = ReadGuid(reader); break;
                    case 23: nonce = ReadExactBytes(reader, OverlayBridgeChannelHelloContracts.CircuitNonceBytes); break;
                    case 24: issuedTicks = reader.ReadInt64(); break;
                    case 25: expiresTicks = reader.ReadInt64(); break;
                    default:
                        error = OverlayBridgeCircuitAdmissionDecodeError.UnknownRequiredField;
                        return false;
                }
            }

            reader.ReadEndMap();
            if (reader.BytesRemaining != 0
                || format != OverlayBridgeCircuitAdmissionContracts.CurrentTicketFormatVersion
                || authorityKeyId is null
                || roomId is null
                || roomInstanceId is null
                || streamId is null
                || session is null
                || policyHash is null
                || publisherDeviceId is null
                || publisherSpki is null
                || viewerDeviceId is null
                || viewerSpki is null
                || publisherLeaseId is null
                || nonce is null)
            {
                error = format == 0
                    ? OverlayBridgeCircuitAdmissionDecodeError.MissingRequiredField
                    : OverlayBridgeCircuitAdmissionDecodeError.UnsupportedFormatVersion;
                return false;
            }

            ticket = new OverlayBridgeCircuitAdmissionTicket(
                authorityKeyId,
                admissionId,
                new OverlayBridgeProtocolVersion(major, minor),
                new OverlayBridgeRelayCircuitScope(roomId, roomInstanceId, streamId),
                session,
                policyHash,
                policyEpoch,
                OverlayBridgeDeviceIdentity.Create(publisherDeviceId, publisherSpki),
                publisherRole,
                OverlayBridgeDeviceIdentity.Create(viewerDeviceId, viewerSpki),
                viewerRole,
                capabilities,
                publisherLeaseId,
                publisherLeaseEpoch,
                publicationEpoch,
                circuitId,
                nonce,
                new DateTimeOffset(issuedTicks, TimeSpan.Zero),
                new DateTimeOffset(expiresTicks, TimeSpan.Zero));

            if (!payload.Span.SequenceEqual(Encode(ticket)))
            {
                ticket = null;
                error = OverlayBridgeCircuitAdmissionDecodeError.NonCanonicalPayload;
                return false;
            }

            error = OverlayBridgeCircuitAdmissionDecodeError.None;
            return true;
        }
        catch (CborContentException)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.InvalidCbor;
            return false;
        }
        catch (ArgumentException)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.InvalidTicket;
            return false;
        }
        catch (OverflowException)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.InvalidTicket;
            return false;
        }
    }

    private static void Write(CborWriter writer, int key, int value)
    {
        writer.WriteInt32(key);
        writer.WriteInt32(value);
    }

    private static void Write(CborWriter writer, int key, long value)
    {
        writer.WriteInt32(key);
        writer.WriteInt64(value);
    }

    private static void Write(CborWriter writer, int key, string value)
    {
        writer.WriteInt32(key);
        writer.WriteTextString(value);
    }

    private static void Write(CborWriter writer, int key, ReadOnlySpan<byte> value)
    {
        writer.WriteInt32(key);
        writer.WriteByteString(value);
    }

    private static int ReadNextKey(CborReader reader, ref int previousKey)
    {
        var key = reader.ReadInt32();
        if (key <= previousKey)
        {
            throw new CborContentException("Circuit-admission map keys must be strictly increasing.");
        }

        previousKey = key;
        return key;
    }

    private static string ReadBoundedText(CborReader reader)
    {
        var value = reader.ReadTextString();
        if (value.Length > OverlayBridgeFactContracts.MaxOpaqueIdentifierLength)
        {
            throw new CborContentException("Circuit-admission text exceeds the bounded identifier limit.");
        }

        return value;
    }

    private static byte[] ReadExactBytes(CborReader reader, int expectedLength)
    {
        var value = reader.ReadByteString();
        if (value.Length != expectedLength)
        {
            throw new CborContentException("Circuit-admission byte string has an invalid length.");
        }

        return value;
    }

    private static byte[] ReadBoundedSpki(CborReader reader)
    {
        var value = reader.ReadByteString();
        if (value.Length == 0 || value.Length > 1024)
        {
            throw new CborContentException("Circuit-admission SPKI exceeds its bound.");
        }

        return value;
    }

    private static Guid ReadGuid(CborReader reader)
    {
        var value = ReadExactBytes(reader, 16);
        return new Guid(value);
    }

    private static OverlayBridgeSessionBinding ReadSession(CborReader reader)
    {
        var fields = reader.ReadStartMap();
        if (fields is not { } count || count != SessionFields)
        {
            throw new CborContentException("Circuit-admission session has an invalid map size.");
        }

        var previous = 0;
        string? sessionId = null;
        long epoch = 0;
        string? trackKey = null;
        string? teamCarKey = null;
        for (var index = 0; index < count; index++)
        {
            switch (ReadNextKey(reader, ref previous))
            {
                case 1: sessionId = ReadBoundedText(reader); break;
                case 2: epoch = reader.ReadInt64(); break;
                case 3: trackKey = ReadBoundedText(reader); break;
                case 4: teamCarKey = ReadBoundedText(reader); break;
                default: throw new CborContentException("Circuit-admission session has an unknown required field.");
            }
        }

        reader.ReadEndMap();
        if (sessionId is null || trackKey is null || teamCarKey is null)
        {
            throw new CborContentException("Circuit-admission session is incomplete.");
        }

        return new OverlayBridgeSessionBinding(sessionId, epoch, trackKey, teamCarKey);
    }
}

/// <summary>
/// Canonical envelope for a signed admission ticket passed to an authenticated remote admission
/// endpoint. The relay validates this envelope before it ever allocates a circuit; it contains
/// only public identity/control metadata and never a TLS private key or protected fact byte.
/// </summary>
internal static class OverlayBridgeSignedCircuitAdmissionTicketCborCodec
{
    private const int EnvelopeFields = 3;
    private const int CurrentEnvelopeFormatVersion = 1;
    private const int MaximumEnvelopeBytes = OverlayBridgeCircuitAdmissionContracts.MaximumEncodedTicketBytes
        + OverlayBridgeCircuitAdmissionContracts.P256SignatureBytes
        + 256;

    public static byte[] Encode(OverlayBridgeSignedCircuitAdmissionTicket signedTicket)
    {
        ArgumentNullException.ThrowIfNull(signedTicket);
        var ticketBytes = OverlayBridgeCircuitAdmissionCborCodec.Encode(signedTicket.Ticket);
        var writer = new CborWriter(CborConformanceMode.Canonical);
        writer.WriteStartMap(EnvelopeFields);
        writer.WriteInt32(1);
        writer.WriteInt32(CurrentEnvelopeFormatVersion);
        writer.WriteInt32(2);
        writer.WriteByteString(ticketBytes);
        writer.WriteInt32(3);
        writer.WriteByteString(signedTicket.Signature.Span);
        writer.WriteEndMap();
        var payload = writer.Encode();
        if (payload.Length > MaximumEnvelopeBytes)
        {
            throw new InvalidOperationException("Overlay Bridge signed circuit admission exceeds its bounded canonical-CBOR limit.");
        }

        return payload;
    }

    public static bool TryDecode(
        ReadOnlyMemory<byte> payload,
        out OverlayBridgeSignedCircuitAdmissionTicket? signedTicket,
        out OverlayBridgeCircuitAdmissionDecodeError error)
    {
        signedTicket = null;
        if (payload.IsEmpty)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.EmptyPayload;
            return false;
        }

        if (payload.Length > MaximumEnvelopeBytes)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.OversizedPayload;
            return false;
        }

        try
        {
            var reader = new CborReader(payload, CborConformanceMode.Canonical);
            var fields = reader.ReadStartMap();
            if (fields is not { } count || count != EnvelopeFields)
            {
                error = OverlayBridgeCircuitAdmissionDecodeError.InvalidMapLength;
                return false;
            }

            var previous = 0;
            var format = 0;
            byte[]? ticketBytes = null;
            byte[]? signature = null;
            for (var index = 0; index < count; index++)
            {
                var key = reader.ReadInt32();
                if (key <= previous)
                {
                    throw new CborContentException("Signed circuit-admission envelope keys must be strictly increasing.");
                }

                previous = key;
                switch (key)
                {
                    case 1:
                        format = reader.ReadInt32();
                        break;
                    case 2:
                        ticketBytes = reader.ReadByteString();
                        if (ticketBytes.Length == 0
                            || ticketBytes.Length > OverlayBridgeCircuitAdmissionContracts.MaximumEncodedTicketBytes)
                        {
                            throw new CborContentException("Signed circuit-admission body is outside its bound.");
                        }

                        break;
                    case 3:
                        signature = reader.ReadByteString();
                        if (signature.Length != OverlayBridgeCircuitAdmissionContracts.P256SignatureBytes)
                        {
                            throw new CborContentException("Signed circuit-admission signature has an invalid length.");
                        }

                        break;
                    default:
                        error = OverlayBridgeCircuitAdmissionDecodeError.UnknownRequiredField;
                        return false;
                }
            }

            reader.ReadEndMap();
            if (reader.BytesRemaining != 0
                || format != CurrentEnvelopeFormatVersion
                || ticketBytes is null
                || signature is null)
            {
                error = format == 0
                    ? OverlayBridgeCircuitAdmissionDecodeError.MissingRequiredField
                    : OverlayBridgeCircuitAdmissionDecodeError.UnsupportedFormatVersion;
                return false;
            }

            if (!OverlayBridgeCircuitAdmissionCborCodec.TryDecode(ticketBytes, out var ticket, out error)
                || ticket is null)
            {
                return false;
            }

            signedTicket = new OverlayBridgeSignedCircuitAdmissionTicket(ticket, signature);
            if (!payload.Span.SequenceEqual(Encode(signedTicket)))
            {
                signedTicket = null;
                error = OverlayBridgeCircuitAdmissionDecodeError.NonCanonicalPayload;
                return false;
            }

            error = OverlayBridgeCircuitAdmissionDecodeError.None;
            return true;
        }
        catch (CborContentException)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.InvalidCbor;
            return false;
        }
        catch (ArgumentException)
        {
            error = OverlayBridgeCircuitAdmissionDecodeError.InvalidTicket;
            return false;
        }
    }
}

internal enum OverlayBridgeCircuitAdmissionDecodeError
{
    None = 0,
    EmptyPayload = 1,
    OversizedPayload = 2,
    InvalidMapLength = 3,
    UnknownRequiredField = 4,
    MissingRequiredField = 5,
    UnsupportedFormatVersion = 6,
    InvalidCbor = 7,
    InvalidTicket = 8,
    NonCanonicalPayload = 9
}
