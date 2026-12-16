using System.IO.Ports;
using Microsoft.Extensions.Logging.Abstractions;
using Transport;
using Transport.Configuration;

namespace Transport.Core.Tests
{

    /// <summary>
    ///     ComTransport 集成测试，基于 RJCP 虚拟串口对进行全双工通信验证。
    /// </summary>
    public class ComTransportTests : IAsyncLifetime
    {
        /// <summary>
        ///     夹具串口对的读/写超时（毫秒）。大数据用例刻意沿用同一值，不放大窗口。
        /// </summary>
        private const int FixtureReadTimeoutMs = 1000;

        /// <summary>
        ///     大数据用例的读缓冲上限（字节）。刻意大于预期的 1024B；把它改小（如 512）
        ///     会截断 ⇒ 用例真红，以此保留判别力（不是永真）。
        /// </summary>
        private const int BulkReadCapacityBytes = 4096;

        /// <summary>
        ///     确定性收满的**兜底** deadline（毫秒）。正常路径由「字节数达标」提前返回，
        ///     只有「数据永远不来 / 来不满」这类真回归才会命中它并带诊断失败。
        /// </summary>
        private const int DeterministicFallbackMs = 15000;

        /// <summary>
        ///     轮询接收缓冲 <c>BytesToRead</c> 的间隔（毫秒）。
        /// </summary>
        private const int BufferPollIntervalMs = 5;

        private VirtualSerialPortPair _pair = null!;

        public Task InitializeAsync()
        {
            _pair = new VirtualSerialPortPair(readTimeoutMs: FixtureReadTimeoutMs);
            return Task.CompletedTask;
        }

        public Task DisposeAsync()
        {
            _pair.Dispose();
            return Task.CompletedTask;
        }

        // =====================================================================
        // 构造函数测试
        // =====================================================================

        [Fact]
        public void Constructor_WithPortContext_ShouldSetConnectionToken()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            Assert.Equal("COM_A", transport.ConnectionToken);
            Assert.False(transport.IsConnected);
        }

        [Fact]
        public void Constructor_WithComTransportOptions_ShouldSetConnectionToken()
        {
            ComTransportOptions options = new ComTransportOptions
            {
                PortName = "COM99",
                BaudRate = 19200,
                DataBits = 7,
                StopBits = StopBits.Two,
                Parity = Parity.Even,
                ReadTimeoutMs = 500,
                WriteTimeoutMs = 500
            };

            using ComTransport transport = new ComTransport(options, NullLogger<ComTransport>.Instance);

            Assert.Equal("COM99", transport.ConnectionToken);
        }

        [Fact]
        public void Constructor_WithParameters_ShouldSetConnectionToken()
        {
            using ComTransport transport = new ComTransport("COM42", 115200);

            Assert.Equal("COM42", transport.ConnectionToken);
        }

        [Fact]
        public void Constructor_WithSerialPortInstance_ShouldSetConnectionToken()
        {
            SerialPort sp = new SerialPort("COM77", 9600);
            using ComTransport transport = new ComTransport(sp, NullLogger<ComTransport>.Instance);

            Assert.Equal("COM77", transport.ConnectionToken);
        }

        // =====================================================================
        // 连接生命周期测试
        // =====================================================================

        [Fact]
        public async Task ConnectAsync_ShouldOpenPort()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            Assert.False(transport.IsConnected);
            await transport.ConnectAsync();
            Assert.True(transport.IsConnected);
        }

        [Fact]
        public async Task DisconnectAsync_WhenConnected_ShouldClosePort()
        {
            _pair.Open();
            using ComTransport transport = CreateTransport(_pair.PortA);
            await transport.ConnectAsync();

            await transport.DisconnectAsync();

            Assert.False(transport.IsConnected);
        }

        [Fact]
        public async Task DisconnectAsync_WhenNotConnected_ShouldNotThrow()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            await transport.DisconnectAsync();
            Assert.False(transport.IsConnected);
        }

        [Fact]
        public async Task ConnectAsync_WhenAlreadyConnected_ShouldNotThrow()
        {
            _pair.Open();
            using ComTransport transport = CreateTransport(_pair.PortA);
            await transport.ConnectAsync();

            await transport.ConnectAsync();
            Assert.True(transport.IsConnected);
        }

        // =====================================================================
        // 数据传输测试（全双工）
        // =====================================================================

        [Fact]
        public async Task SendReceiveAsync_ShouldSendAndReceiveData()
        {
            _pair.Open();
            using ComTransport transportA = CreateTransport(_pair.PortA);
            using ComTransport transportB = CreateTransport(_pair.PortB);
            await transportA.ConnectAsync();
            await transportB.ConnectAsync();

            byte[] sendData = new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01, 0x84, 0x0A };
            byte[] responseData = new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64, 0xB9, 0xAF };

            // byte[] 重载已删 → 幸存 Memory 重载（同原生实现路径）
            byte[] responseBuffer = new byte[64];
            ValueTask<int> sendTask = transportA.SendReceiveAsync(sendData, responseBuffer);
            byte[] received = await ReceiveAllAsync(transportB);
            await transportB.SendAsync(responseData);
            int count = await sendTask;

            Assert.Equal(sendData, received);
            Assert.Equal(responseData, responseBuffer.AsSpan(0, count).ToArray());
        }

        [Fact]
        public async Task SendAsync_ShouldDeliverData()
        {
            _pair.Open();
            using ComTransport transportA = CreateTransport(_pair.PortA);
            using ComTransport transportB = CreateTransport(_pair.PortB);
            await transportA.ConnectAsync();
            await transportB.ConnectAsync();

            byte[] sendData = new byte[] { 0xAA, 0xBB, 0xCC };

            await transportA.SendAsync(sendData);
            byte[] received = await ReceiveAllAsync(transportB);

            Assert.Equal(sendData, received);
        }

        [Fact]
        public async Task ReceiveAsync_ShouldReturnReceivedData()
        {
            _pair.Open();
            using ComTransport transportA = CreateTransport(_pair.PortA);
            using ComTransport transportB = CreateTransport(_pair.PortB);
            await transportA.ConnectAsync();
            await transportB.ConnectAsync();

            byte[] data = new byte[] { 0x11, 0x22, 0x33, 0x44 };

            Task<byte[]> receiveTask = ReceiveAllAsync(transportA);
            await Task.Delay(10);
            await transportB.SendAsync(data);
            byte[] result = await receiveTask;

            Assert.Equal(data, result);
        }

        [Fact]
        public async Task MultipleRoundTrips_ShouldWorkReliably()
        {
            _pair.Open();
            using ComTransport transportA = CreateTransport(_pair.PortA);
            using ComTransport transportB = CreateTransport(_pair.PortB);
            await transportA.ConnectAsync();
            await transportB.ConnectAsync();

            for (int i = 0; i < 10; i++)
            {
                byte[] request = new byte[] { (byte)i, 0x03, 0x00, 0x00, 0x00, 0x01 };
                byte[] response = new byte[] { (byte)i, 0x03, 0x02, (byte)(i * 10), (byte)(i * 10 + 1) };

                byte[] respBuf = new byte[64];
                ValueTask<int> sendTask = transportA.SendReceiveAsync(request, respBuf);
                byte[] reqFromA = await ReceiveAllAsync(transportB);
                Assert.Equal(request, reqFromA);

                await transportB.SendAsync(response);
                int n = await sendTask;
                byte[] respFromB = respBuf.AsSpan(0, n).ToArray();
                Assert.Equal(response, respFromB);
            }
        }

        /// <summary>
        ///     1024B 全量收发。两点刻意选择：
        ///     <para>
        ///         ① 使用**独立串口对** BULK_A/BULK_B，不与类内其它用例共用 COM_A/COM_B，
        ///         消除同一对缓冲被并发用例互相干扰的可能。
        ///     </para>
        ///     <para>
        ///         ② 等待语义为**确定性**：完成条件是「收到的字节数 == 预期字节数」，每轮只在
        ///         接收缓冲已有字节（<c>BytesToRead &gt; 0</c>）时才发起读。这样就不依赖
        ///         <see cref="ComTransport" /> 的 <c>ReadIntoAsync</c> 那条「首段读必须在
        ///         <c>ReadTimeout</c> 内拿到 ≥1 字节，否则抛 Timeout」的绝对墙钟窗口——
        ///         全解决方案并行时虚拟串口的 relay 线程会被 CPU 争抢饿死超过 1s，
        ///         旧写法因此在并行态误报 <c>Serial port read timeout after 1000ms</c>、
        ///         隔离态必绿（时序型抖动，不是传输缺陷）。
        ///     </para>
        ///     <para>
        ///         读超时保持与夹具同值（<see cref="FixtureReadTimeoutMs" />），不放大时间窗口；
        ///         唯一的时钟元素是 <see cref="DeterministicFallbackMs" /> **兜底** deadline，
        ///         只有真回归才会命中。判别力由 <see cref="BulkReadCapacityBytes" /> 保留：
        ///         把它改小（如 512）会截断 ⇒ 本用例真红。
        ///     </para>
        /// </summary>
        [Fact]
        public async Task LargeDataTransfer_ShouldWork()
        {
            using VirtualSerialPortPair pair = new VirtualSerialPortPair("BULK_A", "BULK_B", readTimeoutMs: FixtureReadTimeoutMs);
            pair.Open();
            using ComTransport transportA = CreateTransport(pair.PortA);
            using ComTransport transportB = CreateTransport(pair.PortB);
            await transportA.ConnectAsync();
            await transportB.ConnectAsync();

            byte[] largeData = new byte[1024];
            for (int i = 0; i < largeData.Length; i++)
            {
                largeData[i] = (byte)(i % 256);
            }

            // 先挂接收再发送：与真实半双工请求/响应同形，也避免接收缓冲装满后把写侧堵死
            Task<byte[]> receiveTask = ReceiveDeterministicAsync(transportB, pair.PortB,
                expectedBytes: largeData.Length, capacity: BulkReadCapacityBytes);
            await transportA.SendAsync(largeData);
            byte[] result = await receiveTask;

            Assert.Equal(largeData, result);
        }

        // =====================================================================
        // 异常处理测试
        // =====================================================================

        [Fact]
        public async Task SendReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendReceiveAsync(new byte[] { 0x01 }, new byte[16]).AsTask());
        }

        [Fact]
        public async Task SendAsync_WhenNotConnected_ShouldThrow()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendAsync(new byte[] { 0x01 }));
        }

        [Fact]
        public async Task ReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            using ComTransport transport = CreateTransport(_pair.PortA);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.ReceiveAsync(new byte[16]).AsTask());
        }

        [Fact]
        public async Task SendReceiveAsync_AfterDispose_ShouldThrow()
        {
            _pair.Open();
            ComTransport transport = CreateTransport(_pair.PortA);
            await transport.ConnectAsync();
            await transport.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                transport.SendReceiveAsync(new byte[] { 0x01 }, new byte[16]).AsTask());
        }

        [Fact]
        public async Task ConnectAsync_AfterDispose_ShouldThrow()
        {
            _pair.Open();
            ComTransport transport = CreateTransport(_pair.PortA);
            await transport.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                transport.ConnectAsync());
        }

        // =====================================================================
        // 超时测试
        // =====================================================================

        /// <summary>
        ///     当没有数据发送方时，ReceiveAsync 应在超时后抛出或返回空。
        ///     RJCP 虚拟端口超时行为依赖具体实现，此处验证不会无限阻塞。
        /// </summary>
        [Fact]
        public async Task ReceiveAsync_ShouldComplete_WhenNoData()
        {
            using VirtualSerialPortPair quickPair = new VirtualSerialPortPair("QUICK_A", "QUICK_B", readTimeoutMs: 500);
            quickPair.Open();

            using ComTransport transport = CreateTransport(quickPair.PortA);
            await transport.ConnectAsync();

            // Should complete within a reasonable time (either empty or timeout)
            try
            {
                byte[] result = await ReceiveAllAsync(transport);
                // Can be empty when virtual port returns immediately
            }
            catch (TransportException)
            {
                // Timeout is also valid behavior for serial port
            }
        }

        // =====================================================================
        // ComTransportOptions 默认值测试
        // =====================================================================

        [Fact]
        public void ComTransportOptions_ShouldHaveDefaults()
        {
            ComTransportOptions options = new ComTransportOptions();

            Assert.Equal("COM1", options.PortName);
            Assert.Equal(9600, options.BaudRate);
            Assert.Equal(8, options.DataBits);
            Assert.Equal(StopBits.One, options.StopBits);
            Assert.Equal(Parity.None, options.Parity);
            Assert.Equal(3000, options.ReadTimeoutMs);
            Assert.Equal(3000, options.WriteTimeoutMs);
        }

        // =====================================================================
        // 辅助方法
        // =====================================================================

        /// <summary>
        ///     旧 <c>ReceiveAsync(ct)</c>（byte[] 返回）已删 ——
        ///     幸存 <c>ReceiveAsync(Memory)</c> 同语义（首读阻塞 + BytesToRead==0 即停）。
        /// </summary>
        private static async Task<byte[]> ReceiveAllAsync(ComTransport transport, int capacity = 1024)
        {
            byte[] buffer = new byte[capacity];
            int count = await transport.ReceiveAsync(buffer);
            return buffer.AsSpan(0, count).ToArray();
        }

        /// <summary>
        ///     按预期字节数**确定性收满**：每轮先等接收缓冲出现字节（<c>BytesToRead &gt; 0</c>），
        ///     再调 <c>ReceiveAsync(Memory)</c> 读出并累加，直到 <c>total == expectedBytes</c>，
        ///     或撞上缓冲上限 <paramref name="capacity" />（那是刻意保留的截断判别）。
        ///     每轮最多读 <c>min(缓冲余量, 还差字节数)</c> ⇒ 收满即止、不多读；
        ///     完成信号是**字节数**，不是时间窗口。
        ///     <para>
        ///         因为每次发起读之前缓冲里已经有字节，
        ///         <c>ReadIntoAsync</c> 的首段 <c>ReadTimeout</c> 窗口不再构成断言前提，
        ///         relay 线程被 CPU 争抢拖慢只会让轮询多转几圈，不会让用例误红。
        ///         <see cref="DeterministicFallbackMs" /> 只做兜底：命中即带
        ///         「已收 N/M 字节」诊断失败，绝不静默放行。
        ///     </para>
        /// </summary>
        private static async Task<byte[]> ReceiveDeterministicAsync(
            ComTransport transport, ISerialPortContext port, int expectedBytes, int capacity)
        {
            byte[] buffer = new byte[capacity];
            int total = 0;
            using CancellationTokenSource fallback = new(DeterministicFallbackMs);

            try
            {
                while (total < expectedBytes && total < capacity)
                {
                    while (port.BytesToRead == 0)
                    {
                        await Task.Delay(BufferPollIntervalMs, fallback.Token);
                    }

                    int room = Math.Min(capacity - total, expectedBytes - total);
                    int count = await transport.ReceiveAsync(buffer.AsMemory(total, room));
                    if (count == 0)
                    {
                        break; // 与 ReceiveAllAsync 同语义：流关闭给出空结果，不再空等
                    }

                    total += count;
                }
            }
            catch (OperationCanceledException)
            {
                Assert.Fail($"兜底 {DeterministicFallbackMs}ms 内只收到 {total}/{expectedBytes} 字节"
                    + $"（BytesToRead={port.BytesToRead}）—— 串口传输未完成，属真回归而非时序抖动");
            }

            return buffer.AsSpan(0, total).ToArray();
        }

        /// <summary>
        ///     静默串口必须在 <see cref="ISerialPortContext.ReadTimeout" /> 内抛
        ///     <see cref="ErrorCode.Timeout" />，而不是永久挂住。
        /// </summary>
        /// <remarks>
        ///     回归背景：Windows 上 <c>SerialPort.BaseStream</c> 的异步读是叠加 I/O，
        ///     **既不认 <c>ReadTimeout</c>（COMMTIMEOUTS 只作用于同步 Read）也不认取消令牌**；
        ///     旧实现直接 await 那个读 ⇒ 对端静默时永不返回（VSPD 回环实测：
        ///     ReadTimeout=500ms、取消令牌 4s 到期，18s 后仍未返回）。
        ///     现在超时与取消都由「BytesToRead 轮询 + 同步读」判定，本用例锁住这条契约。
        /// </remarks>
        [Fact]
        public async Task ReceiveAsync_WhenNoDataArrives_ShouldThrowTimeoutWithinReadTimeout()
        {
            _pair.Open();
            using ComTransport transport = CreateTransport(_pair.PortA);
            await transport.ConnectAsync();

            byte[] buffer = new byte[16];
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            TransportException ex = await Assert.ThrowsAsync<TransportException>(
                async () => await transport.ReceiveAsync(buffer));
            clock.Stop();

            Assert.Equal(ErrorCode.Timeout, ex.ErrorCode);
            Assert.InRange(clock.ElapsedMilliseconds, FixtureReadTimeoutMs - 200, 5000);
        }

        /// <summary>
        ///     同上，长度驱动路径：<see cref="ComTransport.ReadExactAsync" /> 在静默串口上
        ///     必须按 <c>ReadTimeout</c> 抛 Timeout（帧头永远等不齐时不无限等待）。
        /// </summary>
        [Fact]
        public async Task ReadExactAsync_WhenNoDataArrives_ShouldThrowTimeoutWithinReadTimeout()
        {
            _pair.Open();
            using ComTransport transport = CreateTransport(_pair.PortA);
            await transport.ConnectAsync();

            byte[] buffer = new byte[16];
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            TransportException ex = await Assert.ThrowsAsync<TransportException>(
                async () => await transport.ReadExactAsync(buffer, 1));
            clock.Stop();

            Assert.Equal(ErrorCode.Timeout, ex.ErrorCode);
            Assert.InRange(clock.ElapsedMilliseconds, FixtureReadTimeoutMs - 200, 5000);
        }

        private static ComTransport CreateTransport(ISerialPortContext context)
        {
            return new ComTransport(context, NullLogger<ComTransport>.Instance);
        }
    }
}
