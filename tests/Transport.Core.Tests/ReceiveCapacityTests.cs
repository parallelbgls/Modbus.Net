using Microsoft.Extensions.Logging.Abstractions;
using Transport.Configuration;
using Xunit;

namespace Transport.Core.Tests
{
    /// <summary>
    ///     <c>ITransport.ReceiveCapacity</c>（帧长上界防护）。
    ///
    ///     上游对标：<c>TransportInstance.getReceiveCapacity()</c>，上游各类 transport 均覆写为
    ///     <c>return ringBuffer.capacity()</c>。上游同类修复
    ///     "a length the transport can never hold is not worth waiting for"，源码注释：
    ///       *"A codec frames on a length the peer chose. A length larger than this can never be
    ///        satisfied — the bytes it asks for will not all be here at the same time however long
    ///        we wait — so knowing the limit is what lets waiting be told apart from waiting forever."*
    ///     即：对端可声称一个我方缓冲永远装不下的长度，无上界 → 静默永久等待（连接还显示 open）。
    ///     Netty 的等价物是 <c>LengthFieldBasedFrameDecoder.maxFrameLength</c>（超出抛 TooLongFrameException）。
    ///
    ///     ⚠️ **有意避开上游的一处不一致**：上游 <c>TransportInstance.getReceiveCapacity()</c> 的
    ///     默认实现返回 <c>Integer.MAX_VALUE</c>，而 <b>serial transport 未覆写它</b>
    ///     （实测 <c>grep -c getReceiveCapacity SerialTransportInstance.java</c> = 0）——
    ///     于是它有 65536 的 ringBuffer，但上界防护对串口**实际失效**。
    ///     本设计的 DIM 默认值取**有限的保守值**，保证任何忘记覆写的实现仍受防护。
    ///
    ///     各传输默认值取自上游对应模块实测常量：
    ///       TCP    <c>TcpTransportInstance.DEFAULT_BUFFER_SIZE = 81920</c>（L56）
    ///       UDP    <c>max(receiveBufferSize(8192), maxPacketSize(65507)) = 65507</c>（L85-86）
    ///       Serial <c>SerialTransportInstance.DEFAULT_BUFFER_SIZE = 65536</c>（L55）
    /// </summary>
    public class ReceiveCapacityTests
    {
        /// <summary>不覆写任何帧相关成员的最小传输替身（验证 DIM 默认可见性）。</summary>
        private sealed class MinimalTransport : ITransport
        {
            public string ConnectionToken => "minimal://test";
            public bool IsConnected => false;
            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;
            private Task<byte[]> ReceiveAllAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<byte>());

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

        private static TcpTransport NewTcp(TcpTransportOptions? options = null) =>
            new(options ?? new TcpTransportOptions(), NullLogger<TcpTransport>.Instance);

        private static UdpTransport NewUdp(UdpTransportOptions? options = null) =>
            new(options ?? new UdpTransportOptions(), NullLogger<UdpTransport>.Instance);

        private static ComTransport NewCom(ComTransportOptions? options = null) =>
            new(options ?? new ComTransportOptions(), NullLogger<ComTransport>.Instance);

        // ============================================================
        // 1. DIM 默认值：有限、正数（避开上游 Integer.MAX_VALUE 的失效坑）
        // ============================================================

        [Fact]
        public void ReceiveCapacity_DimDefault_IsFiniteAndPositive()
        {
            MinimalTransport transport = new();
            ITransport via = transport; // DIM 只对接口引用可见

            int capacity = via.ReceiveCapacity;

            // 上游默认是 Integer.MAX_VALUE —— 那等于没有防护（serial transport 正是因此失效）。
            // Transport 的默认必须是有限的正数。
            Assert.True(capacity > 0, $"容量必须为正，实得 {capacity}");
            Assert.True(capacity < int.MaxValue,
                $"DIM 默认容量必须是有限值（上游 Integer.MAX_VALUE 会让防护形同虚设），实得 {capacity}");
            Assert.Equal(TransportDefaults.DefaultReceiveCapacity, capacity);
        }

        // ============================================================
        // 2. 三个传输的默认容量 = 上游对应模块实测常量
        // ============================================================

        [Fact]
        public async Task TcpTransport_DefaultCapacity_MatchesUpstreamTcpBufferSize()
        {
            await using TcpTransport transport = NewTcp();

            // 上游 TcpTransportInstance.DEFAULT_BUFFER_SIZE = 81920
            Assert.Equal(81920, transport.ReceiveCapacity);
        }

        [Fact]
        public async Task UdpTransport_DefaultCapacity_MatchesUpstreamUdpMaxPacketSize()
        {
            await using UdpTransport transport = NewUdp();

            // 上游 UdpTransportInstance L85-86：max(ringSize, maxPacketSize)，
            // maxPacketSize 默认 65507（UDP 数据报上限）> DEFAULT_BUFFER_SIZE 8192
            Assert.Equal(65507, transport.ReceiveCapacity);
        }

        [Fact]
        public void ComTransport_DefaultCapacity_MatchesUpstreamSerialBufferSize()
        {
            using ComTransport transport = NewCom(); // ComTransport 实现 IDisposable

            // 上游 SerialTransportInstance.DEFAULT_BUFFER_SIZE = 65536
            Assert.Equal(65536, transport.ReceiveCapacity);
        }

        // ============================================================
        // 3. 可配置（对标上游 @ConfigurationParameter("receive-buffer-size")）
        // ============================================================

        [Theory]
        [InlineData(1024)]
        [InlineData(8192)]   // 上游较小 transport 容量样本（比 TCP 小一个数量级）
        [InlineData(260)]    // Modbus TCP 单帧上界
        [InlineData(1 << 20)]
        public async Task TcpTransport_ConfiguredCapacity_IsHonoured(int configured)
        {
            await using TcpTransport transport = NewTcp(new TcpTransportOptions { ReceiveBufferSize = configured });

            Assert.Equal(configured, transport.ReceiveCapacity);
        }

        [Fact]
        public async Task UdpTransport_ConfiguredCapacity_IsHonoured()
        {
            await using UdpTransport transport = NewUdp(new UdpTransportOptions { ReceiveBufferSize = 4096 });

            Assert.Equal(4096, transport.ReceiveCapacity);
        }

        [Fact]
        public void ComTransport_ConfiguredCapacity_IsHonoured()
        {
            using ComTransport transport = NewCom(new ComTransportOptions { ReceiveBufferSize = 2048 });

            Assert.Equal(2048, transport.ReceiveCapacity);
        }

        // ============================================================
        // 4. 0 / 负数守卫 —— 上游缺陷的正面规避
        // ============================================================
        //
        // 上游同一语义在两处实现不一致：
        //   UDP    L80-82  receiveBufferSize > 0 ? configured : DEFAULT   ← 正确
        //   TCP    L74     new RingBuffer(configuration.receiveBufferSize) ← 无守卫
        //   → 文档写 "0 uses system default"，实际 TCP 会抛
        //     IllegalArgumentException("Capacity must be greater than zero")（RingBuffer L53-55）。
        //     已核查该路径上游零测试覆盖（构造级测试全部显式设 81920）。
        // Transport 按上游 **UDP 的正确做法**统一处理：<= 0 落到各自默认，绝不抛。

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public async Task TcpTransport_NonPositiveCapacity_FallsBackToDefault(int configured)
        {
            await using TcpTransport transport = NewTcp(new TcpTransportOptions { ReceiveBufferSize = configured });

            Assert.Equal(81920, transport.ReceiveCapacity);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public async Task UdpTransport_NonPositiveCapacity_FallsBackToDefault(int configured)
        {
            await using UdpTransport transport = NewUdp(new UdpTransportOptions { ReceiveBufferSize = configured });

            Assert.Equal(65507, transport.ReceiveCapacity);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void ComTransport_NonPositiveCapacity_FallsBackToDefault(int configured)
        {
            using ComTransport transport = NewCom(new ComTransportOptions { ReceiveBufferSize = configured });

            Assert.Equal(65536, transport.ReceiveCapacity);
        }

        // ============================================================
        // 5. 不变式：任何实现的容量都必须 > 0
        // ============================================================

        [Fact]
        public async Task ReceiveCapacity_AllImplementations_ArePositive()
        {
            // 容量为 0 会让接收循环 read(0) → 消费零字节 → 活锁
            // （上游定长头下限注释警示的同一类危害）
            MinimalTransport minimal = new();
            await using TcpTransport tcp = NewTcp();
            await using UdpTransport udp = NewUdp();
            using ComTransport com = NewCom();

            ITransport[] transports = [minimal, tcp, udp, com];

            foreach (ITransport transport in transports)
            {
                Assert.True(transport.ReceiveCapacity > 0,
                    $"{transport.GetType().Name}.ReceiveCapacity 必须 > 0，实得 {transport.ReceiveCapacity}");
            }
        }

        // ============================================================
        // 6. 容量必须容得下已声明的协议帧上界（跨层一致性）
        // ============================================================

        [Fact]
        public async Task TcpTransport_Capacity_FitsLargestDeclaredProtocolFrame()
        {
            // Modbus TCP 的协议规范上界是 260（上游 MODBUS_TCP_MAX_ADU_SIZE，已落地为
            // ModbusTcpMSpecCodec.MaxTotalFrameLength）。若传输容量小于协议上界，
            // 合法帧会被误判为"装不下"而丢弃 —— 两道防护必须协调。
            await using TcpTransport transport = NewTcp();

            Assert.True(transport.ReceiveCapacity >= 260,
                $"TCP 容量 {transport.ReceiveCapacity} 必须 ≥ Modbus TCP ADU 上界 260");
        }
    }
}
