using System.Net.WebSockets;
using System.Threading.Channels;
using TmrOverlay.Core.OverlayBridge.Relay;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

public sealed class OverlayBridgeWebSocketCircuitStreamTests
{
    [Fact]
    public async Task Stream_PreservesOrderedBinaryBytesAcrossBoundedWebSocketMessages()
    {
        var sockets = LoopbackWebSocketPair.Create();
        await using var sender = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 8);
        await using var receiver = new OverlayBridgeWebSocketCircuitStream(sockets.Second, maximumOuterMessageBytes: 8);

        await sender.WriteAsync(new byte[] { 0x01, 0x02, 0x03 });
        await sender.WriteAsync(new byte[] { 0x04, 0x05 });

        var first = new byte[2];
        var second = new byte[3];
        Assert.Equal(2, await receiver.ReadAsync(first));
        Assert.Equal(3, await receiver.ReadAsync(second));
        Assert.Equal([0x01, 0x02], first);
        Assert.Equal([0x03, 0x04, 0x05], second);
    }

    [Fact]
    public async Task Stream_RejectsTextEmptyAndOversizedOuterMessages()
    {
        var sockets = LoopbackWebSocketPair.Create();
        await using var stream = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 4);

        sockets.First.EnqueueInbound("text"u8.ToArray(), WebSocketMessageType.Text, endOfMessage: true);
        await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8]));

        var emptySockets = LoopbackWebSocketPair.Create();
        await using var emptyStream = new OverlayBridgeWebSocketCircuitStream(emptySockets.First, maximumOuterMessageBytes: 4);
        emptySockets.First.EnqueueInbound([], WebSocketMessageType.Binary, endOfMessage: true);
        await Assert.ThrowsAsync<IOException>(async () => await emptyStream.ReadAsync(new byte[8]));

        var oversizedSockets = LoopbackWebSocketPair.Create();
        await using var oversizedStream = new OverlayBridgeWebSocketCircuitStream(oversizedSockets.First, maximumOuterMessageBytes: 4);
        oversizedSockets.First.EnqueueInbound([0x01, 0x02, 0x03, 0x04, 0x05], WebSocketMessageType.Binary, endOfMessage: true);
        await Assert.ThrowsAsync<IOException>(async () => await oversizedStream.ReadAsync(new byte[8]));
        await Assert.ThrowsAsync<IOException>(async () => await oversizedStream.WriteAsync(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 }));
    }

    [Fact]
    public async Task Stream_ProtocolViolationIsTerminalForBothDirections()
    {
        var sockets = LoopbackWebSocketPair.Create();
        await using var stream = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 8);

        sockets.First.EnqueueInbound("text"u8.ToArray(), WebSocketMessageType.Text, endOfMessage: true);

        var firstFailure = await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8]));
        var nextReadFailure = await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8]));
        var writeFailure = await Assert.ThrowsAsync<IOException>(async () => await stream.WriteAsync(new byte[] { 0x01 }));

        Assert.Same(firstFailure, nextReadFailure);
        Assert.Same(firstFailure, writeFailure);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanWrite);
        Assert.Equal(WebSocketState.Aborted, sockets.First.State);
    }

    [Fact]
    public async Task Stream_LatchesEofAndRejectsCloseInTheMiddleOfAFragmentedMessage()
    {
        var sockets = LoopbackWebSocketPair.Create();
        await using var stream = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 8);

        sockets.First.EnqueueInbound([0x01, 0x02], WebSocketMessageType.Binary, endOfMessage: false);
        Assert.Equal(2, await stream.ReadAsync(new byte[8]));
        sockets.First.EnqueueInbound([], WebSocketMessageType.Close, endOfMessage: true);

        var truncated = await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8]));
        Assert.Contains("middle", truncated.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(truncated, await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8])));

        var eofSockets = LoopbackWebSocketPair.Create();
        await using var eofStream = new OverlayBridgeWebSocketCircuitStream(eofSockets.First, maximumOuterMessageBytes: 8);
        eofSockets.First.EnqueueInbound([], WebSocketMessageType.Close, endOfMessage: true);

        Assert.Equal(0, await eofStream.ReadAsync(new byte[8]));
        Assert.Equal(0, await eofStream.ReadAsync(new byte[8]));
        Assert.False(eofStream.CanRead);
        Assert.False(eofStream.CanWrite);
        await Assert.ThrowsAsync<IOException>(async () => await eofStream.WriteAsync(new byte[] { 0x01 }));
    }

    [Fact]
    public async Task Stream_BoundsFragmentCountIncludingEmptyNonterminalFragments()
    {
        var sockets = LoopbackWebSocketPair.Create();
        await using var stream = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 8);

        for (var index = 0; index < OverlayBridgeWebSocketCircuitStream.MaximumInboundFragmentsPerMessage; index++)
        {
            sockets.First.EnqueueInbound([], WebSocketMessageType.Binary, endOfMessage: false);
        }

        sockets.First.EnqueueInbound([0x01], WebSocketMessageType.Binary, endOfMessage: true);

        var exception = await Assert.ThrowsAsync<IOException>(async () => await stream.ReadAsync(new byte[8]));
        Assert.Contains("too many fragments", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task Stream_DisposeAndDisposeAsyncAbortPendingReads()
    {
        var sockets = LoopbackWebSocketPair.Create();
        var stream = new OverlayBridgeWebSocketCircuitStream(sockets.First, maximumOuterMessageBytes: 8);
        var pendingRead = stream.ReadAsync(new byte[8]).AsTask();

        stream.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await pendingRead.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(WebSocketState.Aborted, sockets.First.State);

        var asyncSockets = LoopbackWebSocketPair.Create();
        var asyncStream = new OverlayBridgeWebSocketCircuitStream(asyncSockets.First, maximumOuterMessageBytes: 8);
        var pendingAsyncRead = asyncStream.ReadAsync(new byte[8]).AsTask();

        await asyncStream.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await pendingAsyncRead.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(WebSocketState.Aborted, asyncSockets.First.State);
    }

    [Fact]
    public void Stream_RejectsOuterMessageBoundAboveTheHardCircuitCap()
    {
        var sockets = LoopbackWebSocketPair.Create();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new OverlayBridgeWebSocketCircuitStream(
                sockets.First,
                OverlayBridgeWebSocketCircuitStream.MaximumAllowedOuterMessageBytes + 1));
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
        private readonly Channel<WebSocketFragment> _inbound = Channel.CreateUnbounded<WebSocketFragment>();
        private LoopbackWebSocket? _peer;
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => _state;

        public override string? SubProtocol => null;

        public void Connect(LoopbackWebSocket peer) => _peer = peer;

        public void EnqueueInbound(byte[] bytes, WebSocketMessageType messageType, bool endOfMessage)
        {
            _inbound.Writer.TryWrite(new WebSocketFragment(bytes, messageType, endOfMessage));
        }

        public override void Abort()
        {
            _state = WebSocketState.Aborted;
            _inbound.Writer.TryComplete();
        }

        public override Task CloseAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken)
        {
            _ = closeStatus;
            _ = statusDescription;
            cancellationToken.ThrowIfCancellationRequested();
            _state = WebSocketState.Closed;
            _inbound.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(
            WebSocketCloseStatus closeStatus,
            string? statusDescription,
            CancellationToken cancellationToken) =>
            CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose()
        {
            _state = WebSocketState.Closed;
            _inbound.Writer.TryComplete();
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(
            ArraySegment<byte> buffer,
            CancellationToken cancellationToken)
        {
            try
            {
                var fragment = await _inbound.Reader.ReadAsync(cancellationToken);
                Assert.True(fragment.Bytes.Length <= buffer.Count, "Loopback test messages must fit one receive buffer.");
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
            if (_state != WebSocketState.Open || _peer is null)
            {
                throw new WebSocketException(WebSocketError.InvalidState);
            }

            _peer.EnqueueInbound(buffer.ToArray(), messageType, endOfMessage);
            return Task.CompletedTask;
        }

        private sealed record WebSocketFragment(byte[] Bytes, WebSocketMessageType MessageType, bool EndOfMessage);
    }
}
