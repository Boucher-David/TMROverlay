using System.Net.WebSockets;

namespace TmrOverlay.Core.OverlayBridge.Relay;

/// <summary>
/// Adapts one authenticated outer WebSocket endpoint into the ordered duplex byte stream required
/// by the inner Bridge <see cref="System.Net.Security.SslStream"/>. The adapter never decodes
/// inner TLS or Bridge payload bytes. It accepts binary messages only, serializes WebSocket reads
/// and writes, and bounds every logical outer message so a peer cannot turn a fragmented message
/// into unbounded retained state or unbounded receive work.
/// </summary>
internal sealed class OverlayBridgeWebSocketCircuitStream : Stream
{
    /// <summary>
    /// Inner TLS records can add a small amount of overhead to a maximum Bridge payload. This is
    /// deliberately aligned with the virtual-circuit unread-byte allowance rather than allowing
    /// arbitrary WebSocket message sizes.
    /// </summary>
    public const int DefaultMaximumOuterMessageBytes = OverlayBridgeVirtualCircuitStream.DefaultMaximumQueuedBytes;

    /// <summary>
    /// Callers may tighten the per-circuit outer-message limit, but cannot widen it beyond the
    /// virtual-circuit unread-byte safety boundary.
    /// </summary>
    public const int MaximumAllowedOuterMessageBytes = DefaultMaximumOuterMessageBytes;

    /// <summary>
    /// Bounds both data-bearing and zero-byte fragments in a single logical WebSocket message.
    /// The adapter writes one fragment per message; this permits interoperability fragmentation
    /// without allowing a peer to consume an unbounded amount of CPU with empty continuations.
    /// </summary>
    public const int MaximumInboundFragmentsPerMessage = 64;

    private const int ReceiveBufferBytes = 16 * 1024;
    private const int TerminalStateOpen = 0;
    private const int TerminalStateEndOfStream = 1;
    private const int TerminalStateFaulted = 2;

    private readonly WebSocket _socket;
    private readonly int _maximumOuterMessageBytes;
    private readonly byte[] _receiveBuffer = new byte[ReceiveBufferBytes];
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _termination = new();
    private readonly object _terminalGate = new();
    private int _pendingOffset;
    private int _pendingCount;
    private int _currentInboundMessageBytes;
    private int _currentInboundMessageFragments;
    private int _terminalState;
    private IOException? _terminalFault;
    private int _disposed;

    public OverlayBridgeWebSocketCircuitStream(
        WebSocket socket,
        int maximumOuterMessageBytes = DefaultMaximumOuterMessageBytes)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        if (maximumOuterMessageBytes <= 0 || maximumOuterMessageBytes > MaximumAllowedOuterMessageBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumOuterMessageBytes),
                maximumOuterMessageBytes,
                $"The outer-message bound must be between 1 and {MaximumAllowedOuterMessageBytes} bytes.");
        }

        _maximumOuterMessageBytes = maximumOuterMessageBytes;
    }

    public override bool CanRead =>
        Volatile.Read(ref _disposed) == 0 &&
        Volatile.Read(ref _terminalState) == TerminalStateOpen &&
        _socket.State == WebSocketState.Open;

    public override bool CanSeek => false;

    public override bool CanWrite =>
        Volatile.Read(ref _disposed) == 0 &&
        Volatile.Read(ref _terminalState) == TerminalStateOpen &&
        _socket.State == WebSocketState.Open;

    public override bool CanTimeout => false;

    public override long Length => throw new NotSupportedException("A WebSocket Bridge circuit is not seekable.");

    public override long Position
    {
        get => throw new NotSupportedException("A WebSocket Bridge circuit is not seekable.");
        set => throw new NotSupportedException("A WebSocket Bridge circuit is not seekable.");
    }

    public override void Flush() => ThrowIfUnavailableForWrite();

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        ThrowIfUnavailableForWrite();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        var readAvailability = GetReadAvailability();
        if (readAvailability == ReadAvailability.EndOfStream || buffer.IsEmpty)
        {
            return 0;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _termination.Token);
        var operationCancellation = linkedCancellation.Token;

        try
        {
            await _readGate.WaitAsync(operationCancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_termination.IsCancellationRequested)
        {
            return ReadAfterTermination();
        }

        try
        {
            while (true)
            {
                readAvailability = GetReadAvailability();
                if (readAvailability == ReadAvailability.EndOfStream)
                {
                    return 0;
                }

                if (_pendingCount > 0)
                {
                    var copied = Math.Min(buffer.Length, _pendingCount);
                    _receiveBuffer.AsSpan(_pendingOffset, copied).CopyTo(buffer.Span);
                    _pendingOffset += copied;
                    _pendingCount -= copied;
                    return copied;
                }

                WebSocketReceiveResult result;
                try
                {
                    result = await _socket.ReceiveAsync(
                            new ArraySegment<byte>(_receiveBuffer),
                            operationCancellation)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_termination.IsCancellationRequested)
                {
                    return ReadAfterTermination();
                }
                catch (WebSocketException) when (_termination.IsCancellationRequested)
                {
                    return ReadAfterTermination();
                }
                catch (ObjectDisposedException) when (_termination.IsCancellationRequested)
                {
                    return ReadAfterTermination();
                }
                catch (WebSocketException exception)
                {
                    throw Fault("The Bridge WebSocket circuit failed while receiving data.", exception);
                }
                catch (ObjectDisposedException exception)
                {
                    throw Fault("The Bridge WebSocket circuit was disposed by its outer host while receiving data.", exception);
                }

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (_currentInboundMessageFragments != 0)
                    {
                        throw Fault("The Bridge WebSocket circuit closed in the middle of a fragmented binary message.");
                    }

                    MarkEndOfStream();
                    return 0;
                }

                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    throw Fault("A Bridge circuit accepts binary WebSocket messages only.");
                }

                if (_currentInboundMessageFragments >= MaximumInboundFragmentsPerMessage)
                {
                    throw Fault("A Bridge circuit received too many fragments in one WebSocket message.");
                }

                _currentInboundMessageFragments++;
                if (result.Count > _maximumOuterMessageBytes - _currentInboundMessageBytes)
                {
                    throw Fault("A Bridge circuit received an oversized WebSocket message.");
                }

                _currentInboundMessageBytes += result.Count;
                if (result.Count > 0)
                {
                    _pendingOffset = 0;
                    _pendingCount = result.Count;
                }

                if (result.EndOfMessage)
                {
                    if (_currentInboundMessageBytes == 0)
                    {
                        throw Fault("A Bridge circuit rejects empty WebSocket messages.");
                    }

                    _currentInboundMessageBytes = 0;
                    _currentInboundMessageFragments = 0;
                }

                // A zero-byte nonterminal fragment carries no stream data. Its bounded fragment
                // count is still accounted for above; keep reading until there are bytes, EOF,
                // disposal, or a terminal protocol violation.
            }
        }
        finally
        {
            _readGate.Release();
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    public override Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailableForWrite();
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty)
        {
            return;
        }

        if (buffer.Length > _maximumOuterMessageBytes)
        {
            throw new IOException("A Bridge circuit cannot send an oversized WebSocket message.");
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _termination.Token);
        var operationCancellation = linkedCancellation.Token;

        try
        {
            await _writeGate.WaitAsync(operationCancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_termination.IsCancellationRequested)
        {
            ThrowIfUnavailableForWrite();
            throw new IOException("The Bridge WebSocket circuit was terminated while waiting to write.");
        }

        try
        {
            ThrowIfUnavailableForWrite();
            try
            {
                await _socket.SendAsync(
                        new ArraySegment<byte>(buffer.ToArray()),
                        WebSocketMessageType.Binary,
                        endOfMessage: true,
                        operationCancellation)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_termination.IsCancellationRequested)
            {
                ThrowIfUnavailableForWrite();
                throw new IOException("The Bridge WebSocket circuit was terminated while writing.");
            }
            catch (WebSocketException) when (_termination.IsCancellationRequested)
            {
                ThrowIfUnavailableForWrite();
                throw new IOException("The Bridge WebSocket circuit was terminated while writing.");
            }
            catch (ObjectDisposedException) when (_termination.IsCancellationRequested)
            {
                ThrowIfUnavailableForWrite();
                throw new IOException("The Bridge WebSocket circuit was terminated while writing.");
            }
            catch (WebSocketException exception)
            {
                throw Fault("The Bridge WebSocket circuit failed while sending data.", exception);
            }
            catch (ObjectDisposedException exception)
            {
                throw Fault("The Bridge WebSocket circuit was disposed by its outer host while sending data.", exception);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException("A WebSocket Bridge circuit is not seekable.");

    public override void SetLength(long value) =>
        throw new NotSupportedException("A WebSocket Bridge circuit has no length.");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            TerminateForDisposal();
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        TerminateForDisposal();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private ReadAvailability GetReadAvailability()
    {
        ThrowIfDisposed();

        return Volatile.Read(ref _terminalState) switch
        {
            TerminalStateOpen => ReadAvailability.Readable,
            TerminalStateEndOfStream => ReadAvailability.EndOfStream,
            TerminalStateFaulted => throw GetTerminalFault(),
            _ => throw new InvalidOperationException("The Bridge WebSocket circuit entered an unknown terminal state."),
        };
    }

    private int ReadAfterTermination()
    {
        return GetReadAvailability() == ReadAvailability.EndOfStream
            ? 0
            : throw new InvalidOperationException("The Bridge WebSocket circuit did not enter a terminal state.");
    }

    private void ThrowIfUnavailableForWrite()
    {
        ThrowIfDisposed();

        switch (Volatile.Read(ref _terminalState))
        {
            case TerminalStateOpen:
                if (_socket.State != WebSocketState.Open)
                {
                    throw Fault("The Bridge WebSocket circuit is not open for writing.");
                }

                return;
            case TerminalStateEndOfStream:
                throw new IOException("The Bridge WebSocket circuit reached end of stream and cannot write.");
            case TerminalStateFaulted:
                throw GetTerminalFault();
            default:
                throw new InvalidOperationException("The Bridge WebSocket circuit entered an unknown terminal state.");
        }
    }

    private IOException Fault(string message, Exception? innerException = null)
    {
        var exception = innerException is null
            ? new IOException(message)
            : new IOException(message, innerException);
        var shouldAbort = false;

        lock (_terminalGate)
        {
            if (_terminalState == TerminalStateOpen)
            {
                _terminalFault = exception;
                Volatile.Write(ref _terminalState, TerminalStateFaulted);
                shouldAbort = true;
            }
        }

        if (shouldAbort)
        {
            _termination.Cancel();
            AbortSocket();
            return exception;
        }

        return Volatile.Read(ref _terminalState) == TerminalStateFaulted
            ? GetTerminalFault()
            : exception;
    }

    private IOException GetTerminalFault() =>
        _terminalFault ?? new IOException("The Bridge WebSocket circuit terminated with an unspecified protocol fault.");

    private void MarkEndOfStream()
    {
        var shouldTerminatePendingOperations = false;
        lock (_terminalGate)
        {
            if (_terminalState == TerminalStateOpen)
            {
                Volatile.Write(ref _terminalState, TerminalStateEndOfStream);
                shouldTerminatePendingOperations = true;
            }
        }

        if (shouldTerminatePendingOperations)
        {
            // No later stream read may wait for more outer data and no in-flight write may race
            // past a peer close. This is intentionally not an Abort: the outer host may still
            // complete the WebSocket close handshake after this payload-blind adapter is done.
            _termination.Cancel();
        }
    }

    private void TerminateForDisposal()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _termination.Cancel();
            AbortSocket();
        }
    }

    private void AbortSocket()
    {
        try
        {
            _socket.Abort();
        }
        catch (WebSocketException)
        {
            // A failed abort still leaves the logical circuit terminal through _termination.
        }
        catch (ObjectDisposedException)
        {
            // The outer host disposed first; there is no payload path remaining to close.
        }
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(OverlayBridgeWebSocketCircuitStream));
        }
    }

    private enum ReadAvailability
    {
        Readable,
        EndOfStream,
    }
}
