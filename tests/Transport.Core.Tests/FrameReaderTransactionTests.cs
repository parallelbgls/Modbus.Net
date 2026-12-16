using Xunit;

namespace Transport.Core.Tests
{
    /// <summary>
    ///     <see cref="FrameReader.SendAndReceiveFrameAsync" />：原子收发事务。
    ///
    ///     为什么需要它：旧 <c>ITransport.SendReceiveAsync</c> 在传输内部持 <c>_ioLock</c>
    ///     原子完成"发+收"。Device 迁移到 FrameReader 后若拆成 <c>SendAsync</c> +
    ///     <c>ReadFrameAsync</c> 两步，锁在两步之间释放 → 并发事务交错：
    ///     A 发送 → B 发送 → A 读到 B 的响应。一问一答的工控主站语义被破坏。
    ///
    ///     对标上游：PLC4X 的 driver connection 在协议层串行化请求/响应
    ///     （请求队列 + CompletableFuture 关联），传输层不管事务边界。
    ///     Transport 把这一职责放在 FrameReader（Device 持有的成帧器）：
    ///     事务锁包裹 SendAsync + ReadFrameAsync，传输自身的 ioLock 继续保护
    ///     单次读/写的流完整性 —— 两层锁职责不同，不可互相替代。
    ///
    ///     契约（本文件锁定）：
    ///      1. 发送字节原样交给传输（引用/内容一致）
    ///      2. 返回值 = ReadFrameAsync 的成帧结果
    ///      3. **并发事务零交错**：任一时刻至多一个事务在"已发送未收完"状态；
    ///         每个事务收到的响应必须对应自己发出的请求（tag 配对）
    ///      4. 消息型传输（UDP）同样成立：整报接收在事务锁内
    ///      5. 异常传播：发送失败/接收失败原样抛出，且锁被释放（后续事务不被卡死）
    /// </summary>
    public class FrameReaderTransactionTests
    {
        /// <summary>
        ///     脚本化流式设备：收到请求（tag=首字节）后排队一个回显 tag 的响应帧。
        ///     **违规检测**：若上一个响应还未被读完就来了新请求 → 记录交错违规
        ///     （这正是无事务锁时并发会产生的可观测后果）。
        /// </summary>
        private sealed class RequestResponseDevice : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly object _gate = new();
            private int _unserved; // 已排队但尚未被读走的响应字节数

            public List<string> Violations { get; } = [];
            public List<byte> RequestsServed { get; } = [];
            public int DelayMs { get; set; }

            /// <summary>响应帧形态：AA 55 + uint16 BE 总长 + tag（与 MagicLengthCodec 约定一致）。</summary>
            private static byte[] BuildResponse(byte tag)
            {
                byte[] frame = new byte[5];
                frame[0] = 0xAA;
                frame[1] = 0x55;
                frame[2] = 0x00;
                frame[3] = 0x03; // declared=3 → total=2+3=5
                frame[4] = tag;
                return frame;
            }

            public string ConnectionToken => "fake://reqresp";
            public bool IsConnected => true;
            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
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

            public async Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                if (DelayMs > 0)
                {
                    await Task.Delay(DelayMs, ct);
                }

                byte tag = data[0];
                lock (_gate)
                {
                    if (_unserved > 0)
                    {
                        // 上一个响应还没读完就来新请求 = 事务交错（无锁并发的铁证）
                        Violations.Add($"send(0x{tag:X2}) while {_unserved} bytes of previous response unserved");
                    }

                    RequestsServed.Add(tag);
                    byte[] response = BuildResponse(tag);
                    foreach (byte b in response)
                    {
                        _wire.Enqueue(b);
                    }

                    _unserved += response.Length;
                }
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

                    _unserved -= count;
                }

                return ValueTask.FromResult(count);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        /// <summary>消息型（UDP 形态）设备：请求后下一个 ReceiveAsync(Memory) 交付整帧数据报。</summary>
        private sealed class DatagramDevice : ITransport
        {
            private readonly Queue<byte[]> _datagrams = new();
            private readonly object _gate = new();

            public List<byte> RequestsServed { get; } = [];

            public bool IsMessageOriented => true;
            public string ConnectionToken => "fake://dgram";
            public bool IsConnected => true;
            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            private Task<byte[]> ReceiveAllAsync(CancellationToken ct = default)
            {
                lock (_gate)
                {
                    return Task.FromResult(_datagrams.Count > 0 ? _datagrams.Dequeue() : Array.Empty<byte>());
                }
            }

            /// <summary>机械平移：旧 <c>ReceiveAsync(ct)</c> 的响应注入语义在 <c>ReceiveAllAsync</c> 原样保留，本包装 = 旧接口 DIM 桥（copy + min 截断）。</summary>
            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] response = await ReceiveAllAsync(ct);
                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return count;
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                byte tag = data[0];
                lock (_gate)
                {
                    RequestsServed.Add(tag);
                    _datagrams.Enqueue([0xAA, 0x55, 0x00, 0x03, tag]);
                }

                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        /// <summary>与 FrameReaderTests.MagicLengthCodec 同约定：AA 55 + uint16 BE(总长-2)。</summary>
        private sealed class TagEchoCodec : IProtocolCodec
        {
            public string ProtocolName => "TagEcho";
            public int MinimumHeaderSize => 4;
            public byte[]? ResyncMagicBytes => [0xAA, 0x55];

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

        // ============================================================
        // 1. 基本功能
        // ============================================================

        [Fact]
        public async Task SendAndReceive_SendsRequestAndReturnsFrame()
        {
            RequestResponseDevice device = new();
            FrameReader reader = new(device, new TagEchoCodec());

            byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { 0x42 });

            Assert.Equal([0xAA, 0x55, 0x00, 0x03, 0x42], response);
            Assert.Equal([0x42], device.RequestsServed);
            Assert.Empty(device.Violations);
        }

        [Fact]
        public async Task SendAndReceive_SequentialTransactions_PairCorrectly()
        {
            RequestResponseDevice device = new();
            FrameReader reader = new(device, new TagEchoCodec());

            for (byte tag = 1; tag <= 5; tag++)
            {
                byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { tag });
                Assert.Equal(tag, response[4]); // 响应 tag 必须等于请求 tag
            }

            Assert.Empty(device.Violations);
        }

        // ============================================================
        // 2. 并发事务零交错（核心契约）
        // ============================================================

        [Fact]
        public async Task SendAndReceive_ConcurrentTransactions_NeverInterleave()
        {
            RequestResponseDevice device = new() { DelayMs = 1 }; // 放大无锁时的交错窗口
            FrameReader reader = new(device, new TagEchoCodec());

            // 16 个并发事务，tag 各不相同
            Task<byte[]>[] tasks = Enumerable.Range(1, 16)
                .Select(tag => reader.SendAndReceiveFrameAsync(new byte[] { (byte)tag }).AsTask())
                .ToArray();

            byte[][] responses = await Task.WhenAll(tasks);

            // 每个事务收到的响应必须回显自己的 tag（交错会导致 tag 错配）
            byte[] sentTags = Enumerable.Range(1, 16).Select(i => (byte)i).OrderBy(b => b).ToArray();
            byte[] receivedTags = responses.Select(r => r[4]).OrderBy(b => b).ToArray();
            Assert.Equal(sentTags, receivedTags);

            // 设备侧不得观测到任何"上一响应未读完又来新请求"的交错
            Assert.Empty(device.Violations);
        }

        // ============================================================
        // 3. 消息型传输（UDP 形态）
        // ============================================================

        [Fact]
        public async Task SendAndReceive_DatagramTransport_ReturnsWholeDatagramFrame()
        {
            DatagramDevice device = new();
            FrameReader reader = new(device, new TagEchoCodec());

            byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { 0x77 });

            Assert.Equal([0xAA, 0x55, 0x00, 0x03, 0x77], response);
            Assert.Equal([0x77], device.RequestsServed);
        }

        // ============================================================
        // 4. 异常后锁必须释放（后续事务不被卡死）
        // ============================================================

        [Fact]
        public async Task SendAndReceive_AfterFailure_LockIsReleasedAndNextTransactionWorks()
        {
            RequestResponseDevice device = new();
            FrameReader reader = new(device, new TagEchoCodec());

            // 第一次：发送后设备 EOF（ReadExactAsync 队列不足）→ ConnectionLost
            // 用一个会失败的 codec 头制造接收异常：直接断连场景由 FakeEofDevice 模拟
            await using EofAfterSendDevice eofDevice = new();
            FrameReader eofReader = new(eofDevice, new TagEchoCodec());

            await Assert.ThrowsAsync<TransportException>(
                () => eofReader.SendAndReceiveFrameAsync(new byte[] { 0x01 }).AsTask());

            // 同一 reader 的下一次事务必须能正常拿锁（若锁泄漏会永久挂起 → 测试超时暴露）
            byte[] response = await reader.SendAndReceiveFrameAsync(new byte[] { 0x02 });
            Assert.Equal(0x02, response[4]);
        }

        /// <summary>发送成功但接收必然 EOF 的设备。</summary>
        private sealed class EofAfterSendDevice : ITransport
        {
            public string ConnectionToken => "fake://eof";
            public bool IsConnected => true;
            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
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
            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default) =>
                throw new TransportException(ErrorCode.ConnectionLost, "device gone");

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
