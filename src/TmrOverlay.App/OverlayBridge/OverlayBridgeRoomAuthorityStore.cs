using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TmrOverlay.App.Storage;
using TmrOverlay.Core.OverlayBridge;

namespace TmrOverlay.App.OverlayBridge;

/// <summary>
/// AppData repository for the public, signed Overlay Bridge room authority. Each room instance
/// is stored independently under settings/overlay-bridge/rooms. The file may contain public
/// identities, policy hashes, signatures, and revoked-device bindings, but never an invite,
/// private key, certificate private material, telemetry packet, capture, or race history.
/// </summary>
internal sealed class OverlayBridgeRoomAuthorityStore : IOverlayBridgeRoomAuthorityRepository
{
    // This is public signed policy state, but it is still untrusted AppData at read time. Keep
    // the parser below a deliberately small bound so a malformed local file cannot make startup
    // allocate an arbitrary JSON graph before the signed-policy checks run.
    private const long MaximumDocumentBytes = 256 * 1024;
    private static readonly TimeSpan CrossProcessLockTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 32
    };

    private readonly object _sync = new();
    private readonly string _root;

    public OverlayBridgeRoomAuthorityStore(AppStorageOptions storageOptions)
    {
        ArgumentNullException.ThrowIfNull(storageOptions);
        _root = Path.Combine(storageOptions.SettingsRoot, "overlay-bridge", "rooms");
    }

    public OverlayBridgeRoomAuthorityRepositoryLoadResult Load(OverlayBridgeRoomAuthorityKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_sync)
        {
            var path = FilePathFor(key);
            try
            {
                using var writeLock = AcquireCrossProcessLock(path);
                if (!File.Exists(path))
                {
                    return OverlayBridgeRoomAuthorityRepositoryLoadResult.NotFound;
                }

                return TryLoadState(path, key);
            }
            catch (IOException)
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
            }
            catch (UnauthorizedAccessException)
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
            }
        }
    }

    /// <summary>
    /// Runs a read-only current-policy decision while holding the same per-room exclusion used
    /// by <see cref="Save"/>. The evaluator must not call back into this repository; it may only
    /// validate the supplied public state. This closes the load-then-admit race where a second
    /// process could otherwise persist a revocation immediately after a reader selected policy.
    /// </summary>
    public bool TryEvaluateCurrent(
        OverlayBridgeRoomAuthorityKey key,
        Func<OverlayBridgeRoomAuthorityRepositoryLoadResult, bool> evaluator)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(evaluator);
        lock (_sync)
        {
            var path = FilePathFor(key);
            try
            {
                using var writeLock = AcquireCrossProcessLock(path);
                var loaded = File.Exists(path)
                    ? TryLoadState(path, key)
                    : OverlayBridgeRoomAuthorityRepositoryLoadResult.NotFound;
                return evaluator(loaded);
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

    public void Save(OverlayBridgeRoomAuthorityState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var key = new OverlayBridgeRoomAuthorityKey(state.RoomId, state.RoomInstanceId);
        lock (_sync)
        {
            Directory.CreateDirectory(_root);
            var path = FilePathFor(key);
            using var writeLock = AcquireCrossProcessLock(path);
            if (File.Exists(path))
            {
                var current = TryLoadState(path, key);
                if (current.Outcome != OverlayBridgeRoomAuthorityRepositoryLoadOutcome.Loaded
                    || current.State is null)
                {
                    throw new IOException("The existing Overlay Bridge authority is invalid and cannot be replaced.");
                }

                // A state at the same epoch is an idempotent retry only when the exact signed
                // policy matches. Otherwise it is a lost-update attempt from a stale process;
                // refusing it preserves a revocation rather than letting a second writer erase
                // that revocation with an equally numbered policy.
                if (state.CurrentPolicyEpoch < current.State.CurrentPolicyEpoch
                    || state.HighestPolicyEpoch < current.State.HighestPolicyEpoch
                    || (state.CurrentPolicyEpoch == current.State.CurrentPolicyEpoch
                        && !HasSameSignedPolicy(state, current.State)))
                {
                    throw new IOException("The Overlay Bridge authority changed in another process.");
                }
            }

            var temporaryPath = Path.Combine(
                _root,
                $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                var serialized = JsonSerializer.Serialize(state.ToPersistenceRecord(), JsonOptions);
                WriteDurably(temporaryPath, serialized);
                File.Move(temporaryPath, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
    }

    internal string FilePathFor(OverlayBridgeRoomAuthorityKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        // Do not put a potentially 256-character room/id pair directly into a Windows file name.
        // This is a path-stability hash over public opaque identifiers, not a secret or an
        // authorization check; the state body repeats and validates the original bindings.
        var bytes = Encoding.UTF8.GetBytes($"{key.RoomId}\0{key.RoomInstanceId}");
        var fileName = $"{Convert.ToHexString(SHA256.HashData(bytes))}.json";
        return Path.Combine(_root, fileName);
    }

    private static OverlayBridgeRoomAuthorityRepositoryLoadResult TryLoadState(
        string path,
        OverlayBridgeRoomAuthorityKey key)
    {
        try
        {
            var length = new FileInfo(path).Length;
            if (length <= 0 || length > MaximumDocumentBytes)
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var record = JsonSerializer.Deserialize<OverlayBridgeRoomAuthorityPersistenceRecord>(stream, JsonOptions);
            if (record?.FormatVersion != OverlayBridgeRoomAuthorityState.CurrentFormatVersion)
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.UnsupportedFormat;
            }

            // Reject oversized arrays before the Core persistence object clones them. The signed
            // CBOR policy has its own stricter cap; these bounds cover JSON-only summaries.
            if (record.ApprovedMembers is { Length: > OverlayBridgeRoomPolicyValidation.MaximumApprovedDevices }
                || record.RevokedMembers is { Length: > OverlayBridgeRoomAuthorityState.MaximumStoredRevocations }
                || record.OwnerSubjectPublicKeyInfo is { Length: > 4096 }
                || record.SignedPolicyBytes is { Length: > 16 * 1024 }
                || record.SignedPolicySignature is { Length: > 128 })
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
            }

            if (!OverlayBridgeRoomAuthorityState.TryFromPersistenceRecord(record, out var state, out _)
                || state is null
                || !string.Equals(state.RoomId, key.RoomId, StringComparison.Ordinal)
                || !string.Equals(state.RoomInstanceId, key.RoomInstanceId, StringComparison.Ordinal))
            {
                return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
            }

            return OverlayBridgeRoomAuthorityRepositoryLoadResult.Loaded(state);
        }
        catch (JsonException)
        {
            return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
        }
        catch (IOException)
        {
            return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
        }
        catch (UnauthorizedAccessException)
        {
            return OverlayBridgeRoomAuthorityRepositoryLoadResult.Invalid;
        }
    }

    private static bool HasSameSignedPolicy(
        OverlayBridgeRoomAuthorityState left,
        OverlayBridgeRoomAuthorityState right)
    {
        return left.CurrentPolicyEpoch == right.CurrentPolicyEpoch
            && left.HighestPolicyEpoch == right.HighestPolicyEpoch
            && CryptographicOperations.FixedTimeEquals(left.SignedPolicyBytes.Span, right.SignedPolicyBytes.Span)
            && CryptographicOperations.FixedTimeEquals(left.SignedPolicySignature.Span, right.SignedPolicySignature.Span);
    }

    private static void WriteDurably(string path, string serialized)
    {
        var bytes = Encoding.UTF8.GetBytes(serialized);
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static IDisposable AcquireCrossProcessLock(string authorityPath)
    {
        var nameMaterial = Encoding.UTF8.GetBytes(authorityPath);
        var name = $"TmrOverlay.OverlayBridge.Authority.{Convert.ToHexString(SHA256.HashData(nameMaterial))}";
        var mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            var acquired = false;
            try
            {
                acquired = mutex.WaitOne(CrossProcessLockTimeout);
            }
            catch (AbandonedMutexException)
            {
                // The prior writer died while holding the mutex. Its temp file is ignored; the
                // atomic destination remains the only authority accepted below.
                acquired = true;
            }

            if (!acquired)
            {
                throw new IOException("Timed out waiting for the Overlay Bridge authority lock.");
            }

            return new AcquiredMutex(mutex);
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    private sealed class AcquiredMutex(Mutex mutex) : IDisposable
    {
        private Mutex? _mutex = mutex;

        public void Dispose()
        {
            var owned = Interlocked.Exchange(ref _mutex, null);
            if (owned is null)
            {
                return;
            }

            try
            {
                owned.ReleaseMutex();
            }
            finally
            {
                owned.Dispose();
            }
        }
    }
}
