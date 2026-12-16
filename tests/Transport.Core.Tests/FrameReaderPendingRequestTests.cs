namespace Transport.Core.Tests
{
    using Transport;
    using Xunit;

    /// <summary>
    ///     请求上下文钩子 <see cref="IProtocolCodec.SetPendingRequest" /> ——
    ///     <c>FrameReader.SendAndReceiveFrameAsync</c> 必须在 <c>SendAsync</c> **之前**把请求帧
    ///     交给 codec，解锁「响应定帧依赖请求帧」的协议（HSL FetchWrite：响应长度 =
    ///     SendBytes[12]*256+SendBytes[13]；MelsecA1E：subheader 0x80/0x81 分支读 SendBytes[10]）。
    ///     接口契约：默认接口方法（no-op），既有实现零改动可编译。
    /// </summary>
    public sealed class FrameReaderPendingRequestTests
    {
        /// <summary>记录 SetPendingRequest 与 SendAsync 的相对顺序及收到的请求字节。</summary>
        private sealed class PendingRequestCodec : IProtocolCodec
        {
            private readonly List<string> _log;

            public PendingRequestCodec(List<string> log) => _log = log;

            public ReadOnlyMemory<byte> LastPendingRequest { get; private set; }
            public int SetPendingRequestCallCount { get; private set; }

            public string ProtocolName => "PendingRequestProbe";
            public int MinimumHeaderSize => 4;

            public void SetPendingRequest(ReadOnlyMemory<byte> request)
            {
                SetPendingRequestCallCount++;
                LastPendingRequest = request;
                _log.Add("SetPendingRequest");
            }

            public int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes)
            {
                // 与 FrameReaderTransactionTests.TagEchoCodec 同约定：AA 55 + uint16 BE(总长-2)。
                if (availableBytes < 4)
                {
                    return FrameFraming.NeedMoreData;
                }

                if (buffer[0] != 0xAA || buffer[1] != 0x55)
                {
                    return FrameFraming.Desynchronized;
                }

                int declared = (buffer[2] << 8) | buffer[3];
                int total = 2 + declared;
                return total < 4 ? FrameFraming.Desynchronized : total;
            }

            public byte[] Encode(ProtocolRequest request) => [];
            public ProtocolResponse Decode(byte[] data) => new() { IsSuccess = true, Data = data };
            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) => FrameCheckResult.Complete;
        }

        /// <summary>
        ///     记录 SendAsync 时序的传输替身（仿 FrameReaderTransactionTests.RequestResponseDevice
        ///     的扁平字节线模式）：SendAsync 时把 echo 响应帧压入 wire，ReadExactAsync 精确读走。
        /// </summary>
        private sealed class OrderTrackingDevice : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly object _gate = new();
            private readonly List<string> _log;

            public OrderTrackingDevice(List<string> log) => _log = log;

            public bool IsMessageOriented => false;
            public string ConnectionToken => "fake://order";
            public bool IsConnected => true;
            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public void EnqueueResponse(byte[] frame)
            {
                lock (_gate)
                {
                    foreach (byte b in frame)
                    {
                        _wire.Enqueue(b);
                    }
                }
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _log.Add("SendAsync");
                return Task.CompletedTask;
            }

            public ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
            {
                if (count == 0)
                {
                    return ValueTask.FromResult(0);
                }

                lock (_gate)
                {
                    if (_wire.Count < count)
                    {
                        throw new TransportException(ErrorCode.ConnectionLost,
                            $"EOF: want {count}, have {_wire.Count}");
                    }

                    for (int i = 0; i < count; i++)
                    {
                        buffer.Span[i] = _wire.Dequeue();
                    }
                }

                return ValueTask.FromResult(count);
            }

            private Task<byte[]> ReceiveAllAsync(CancellationToken ct = default) =>
                Task.FromResult(Array.Empty<byte>());

            /// <summary>机械平移：旧 <c>ReceiveAsync(ct)</c> 的响应注入语义在 <c>ReceiveAllAsync</c> 原样保留，本包装 = 旧接口 DIM 桥（copy + min 截断）。</summary>
            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] response = await ReceiveAllAsync(ct);
                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return count;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        [Fact]
        public async Task SendAndReceive_SetsPendingRequest_BeforeSendAsync()
        {
            List<string> log = [];
            PendingRequestCodec codec = new(log);
            OrderTrackingDevice device = new(log);
            device.EnqueueResponse([0xAA, 0x55, 0x00, 0x03, 0x42]);
            FrameReader reader = new(device, codec);

            byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { 0x42, 0x99 });

            Assert.Equal([0xAA, 0x55, 0x00, 0x03, 0x42], response);
            // 顺序契约：SetPendingRequest 必须在 SendAsync 之前
            Assert.Equal(["SetPendingRequest", "SendAsync"], log);
            Assert.Equal(1, codec.SetPendingRequestCallCount);
            Assert.Equal(new byte[] { 0x42, 0x99 }, codec.LastPendingRequest.ToArray());
        }

        [Fact]
        public async Task SendAndReceive_SequentialTransactions_UpdatePendingRequestEachTime()
        {
            List<string> log = [];
            PendingRequestCodec codec = new(log);
            OrderTrackingDevice device = new(log);
            FrameReader reader = new(device, codec);

            for (byte tag = 1; tag <= 3; tag++)
            {
                device.EnqueueResponse([0xAA, 0x55, 0x00, 0x03, tag]);
                await reader.SendAndReceiveFrameAsync(new byte[] { tag });
                Assert.Equal(tag, codec.LastPendingRequest.Span[0]);
            }

            Assert.Equal(3, codec.SetPendingRequestCallCount);
        }

        [Fact]
        public async Task ReadFrameAsync_DoesNotSetPendingRequest()
        {
            // 钩子只挂在 SendAndReceiveFrameAsync（请求上下文只存在于发送事务）。
            // 纯接收路径无请求可设 —— 若未来需要，另行设计挂载点。
            List<string> log = [];
            PendingRequestCodec codec = new(log);
            OrderTrackingDevice device = new(log);
            device.EnqueueResponse([0xAA, 0x55, 0x00, 0x03, 0x42]);
            FrameReader reader = new(device, codec);

            byte[] response = await reader.ReadFrameAsync();

            Assert.Equal([0xAA, 0x55, 0x00, 0x03, 0x42], response);
            Assert.Equal(0, codec.SetPendingRequestCallCount);
            Assert.DoesNotContain("SendAsync", log);
        }

        [Fact]
        public async Task DefaultImplementation_IsNoOp_ExistingCodecsUnaffected()
        {
            // 默认接口方法（no-op）：不覆写的 codec（如下面这个最小实现）走
            // SendAndReceiveFrameAsync 不受影响 —— 这是「全部 codec 实现类编译失败」
            // 爆炸半径约束的行为面锁定（编译面由全量构建锁定）。
            MinimalCodec codec = new();
            OrderTrackingDevice device = new([]);
            device.EnqueueResponse([0xAA, 0x55, 0x00, 0x03, 0x42]);
            FrameReader reader = new(device, codec);

            byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { 0x42 });

            Assert.Equal([0xAA, 0x55, 0x00, 0x03, 0x42], response);
        }

        /// <summary>不覆写 SetPendingRequest 的最小 codec（默认 DIM no-op 路径）。</summary>
        private sealed class MinimalCodec : IProtocolCodec
        {
            public string ProtocolName => "Minimal";
            public int MinimumHeaderSize => 4;

            public int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes)
            {
                if (availableBytes < 4)
                {
                    return FrameFraming.NeedMoreData;
                }

                if (buffer[0] != 0xAA || buffer[1] != 0x55)
                {
                    return FrameFraming.Desynchronized;
                }

                int declared = (buffer[2] << 8) | buffer[3];
                int total = 2 + declared;
                return total < 4 ? FrameFraming.Desynchronized : total;
            }

            public byte[] Encode(ProtocolRequest request) => [];
            public ProtocolResponse Decode(byte[] data) => new() { IsSuccess = true, Data = data };
            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) => FrameCheckResult.Complete;
        }
    }
}
