using ModCommon.Models;
using ModCommon.Services;
using Transport;
using Transport.Configuration;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     串口/网口工厂按 `Protocol Selections` 的传输模式与 `Slave Response Timeout` 落地
    ///     （parity §4.6b）：`Mode=Ascii` 选 ASCII codec，其余 RTU；超时映射成传输层读超时。
    /// </summary>
    /// <remarks>
    ///     🔴 方言（STANDARD / DANIEL·ENRON·OMNI）只随文档持久化，两组的帧差异**未取证**，
    ///     这里刻意不断言任何方言差异（见 ModScanEngine.CreateSerialCodec 的注释）。
    /// </remarks>
    public class ModScanTransportFactoryTests
    {
        [Fact]
        public void SerialBranch_PicksTheCodecFromTheTransmissionMode()
        {
            (ITransport _, IProtocolCodec ascii) = ModScanEngine.CreateDefaultTransport(
                new ModScanConnectionConfig { UseTcp = false, TransferMode = ModbusTransmissionMode.Ascii });
            (ITransport _, IProtocolCodec rtu) = ModScanEngine.CreateDefaultTransport(
                new ModScanConnectionConfig { UseTcp = false, TransferMode = ModbusTransmissionMode.Rtu });

            Assert.IsType<ModbusAsciiMSpecCodec>(ascii);
            Assert.IsType<ModbusRtuMSpecCodec>(rtu);
        }

        [Fact]
        public void TransmissionMode_DoesNotChangeTheTcpCodec()
        {
            (ITransport _, IProtocolCodec ascii) = ModScanEngine.CreateDefaultTransport(
                new ModScanConnectionConfig { UseTcp = true, TransferMode = ModbusTransmissionMode.Ascii });

            // ModbusTcpMSpecCodec 继承 RTU codec，这里用精确类型断言，避免继承链误判。
            Assert.IsType<ModbusTcpMSpecCodec>(ascii);
        }

        [Fact]
        public void TransportReadTimeout_IsIndependentOfTheSlaveResponseTimeout()
        {
            // 取证：`Slave Response Timeout`
            // 是有效性阈值（应答算不算数），不是传输层中止计时器 —— 读超时改用独立的 ReadTimeoutMs。
            // 二次取证：
            // 参考件没有读上界（延迟 8000 ms 仍继续等），默认值改为 Timeout.Infinite（无上界）。
            Assert.Equal(Timeout.Infinite, ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig { UseTcp = false }).ReadTimeoutMs);
            Assert.Equal(4500, ModScanEngine.BuildSerialOptions(
                new ModScanConnectionConfig { UseTcp = false, ReadTimeoutMs = 4500 }).ReadTimeoutMs);
            // 阈值变化不再牵动读超时。
            Assert.Equal(Timeout.Infinite, ModScanEngine.BuildSerialOptions(
                new ModScanConnectionConfig { UseTcp = false, ResponseTimeoutMs = 900 }).ReadTimeoutMs);

            // TCP 分支同口径。
            Assert.Equal(Timeout.Infinite, ModScanEngine.BuildTcpOptions(new ModScanConnectionConfig { UseTcp = true }).ReadTimeoutMs);
            Assert.Equal(4500, ModScanEngine.BuildTcpOptions(
                new ModScanConnectionConfig { UseTcp = true, ReadTimeoutMs = 4500 }).ReadTimeoutMs);
            Assert.Equal(Timeout.Infinite, ModScanEngine.BuildTcpOptions(
                new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = 900 }).ReadTimeoutMs);
        }

        [Fact]
        public void SerialOptions_StillCarryEveryConnectionDetailsField()
        {
            ComTransportOptions options = ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig
            {
                UseTcp = false,
                ComPort = "COM4",
                BaudRate = 19200,
                DataBits = 7,
                Parity = "EVEN",
                StopBits = 2,
                RtsControl = "Manual",
                RtsDelayBeforeMs = 15,
                RtsDelayAfterMs = 25,
            });

            Assert.Equal("COM4", options.PortName);
            Assert.Equal(19200, options.BaudRate);
            Assert.Equal(7, options.DataBits);
            Assert.Equal(System.IO.Ports.Parity.Even, options.Parity);
            Assert.Equal(System.IO.Ports.StopBits.Two, options.StopBits);
            Assert.Equal(SerialRtsControl.Manual, options.RtsControl);
            Assert.Equal(15, options.RtsDelayBeforeSendMs);
            Assert.Equal(25, options.RtsDelayAfterSendMs);
        }
    }

    /// <summary>
    ///     `Force modbus command 15 and 16 for single-point writes.`（复选框 1102）：
    ///     勾上时单点写改走 FC15/FC16，帧用真实 MBAP 逐字节断言；不勾时仍是 FC05/FC06。
    /// </summary>
    public class ForceMultipleWriteTests
    {
        [Fact]
        public async Task CoilOn_SendsFC15_WithAOneByteBitPattern()
        {
            CaptureTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ForceMultipleWrite = true });

            await engine.WriteSingleCoilAsync(1, 0x0010, true);

            // MBAP(7) + FC15(1) + 起始地址(2) + 数量(2) + 字节数(1) + 位值(1)
            AssertFrame(transport.LastSent, [
                0x00, 0x01,             // 事务号（新 codec 从 1 起）
                0x00, 0x00,             // 协议号 = MODBUS
                0x00, 0x08,             // 长度 = unitId + PDU = 1 + 7
                0x01,                   // unitId
                0x0F,                   // FC15 Force Multiple Coils
                0x00, 0x10,             // 起始地址 16
                0x00, 0x01,             // 数量 1（单点写）
                0x01,                   // 字节数 = COUNT(value)
                0x01,                   // 线圈 ON
            ]);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task CoilOff_SendsFC15_WithAZeroBitPattern()
        {
            CaptureTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ForceMultipleWrite = true });

            await engine.WriteSingleCoilAsync(1, 0x0010, false);

            Assert.Equal(0x0F, transport.LastSent![7]);
            Assert.Equal(0x01, transport.LastSent[12]);   // 字节数仍是 1
            Assert.Equal(0x00, transport.LastSent[13]);   // 线圈 OFF

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task Register_SendsFC16_WithATwoByteValue()
        {
            CaptureTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ForceMultipleWrite = true });

            await engine.WriteSingleRegisterAsync(1, 0x0064, 0x1234);

            AssertFrame(transport.LastSent, [
                0x00, 0x01,
                0x00, 0x00,
                0x00, 0x09,             // 长度 = 1 + PDU(8)
                0x01,                   // unitId
                0x10,                   // FC16 Write Multiple Registers
                0x00, 0x64,             // 起始地址 100
                0x00, 0x01,             // 数量 1
                0x02,                   // 字节数 = COUNT(value)
                0x12, 0x34,             // 寄存器值
            ]);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task Unchecked_KeepsTheSinglePointFunctions()
        {
            CaptureTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ForceMultipleWrite = false });

            await engine.WriteSingleCoilAsync(1, 0x0010, true);
            AssertFrame(transport.LastSent, [
                0x00, 0x01,
                0x00, 0x00,
                0x00, 0x06,             // 长度 = 1 + PDU(5)
                0x01,
                0x05,                   // FC05 Write Single Coil
                0x00, 0x10,
                0xFF, 0x00,             // 线圈 ON = 0xFF00
            ]);

            await engine.WriteSingleRegisterAsync(1, 0x0064, 0x1234);
            AssertFrame(transport.LastSent, [
                0x00, 0x02,             // 事务号递增
                0x00, 0x00,
                0x00, 0x06,
                0x01,
                0x06,                   // FC06 Write Single Register
                0x00, 0x64,
                0x12, 0x34,
            ]);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task Property_CanBeFlippedAfterConnecting()
        {
            CaptureTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            Assert.False(engine.ForceMultipleWrite);
            engine.ForceMultipleWrite = true;

            await engine.WriteSingleCoilAsync(1, 1, true);
            Assert.Equal(0x0F, transport.LastSent![7]);

            await engine.DisposeAsync();
        }

        /// <summary>逐字节比对 MBAP 帧，失败时打印两条十六进制，便于定位偏移。</summary>
        private static void AssertFrame(byte[]? actual, byte[] expected)
        {
            Assert.NotNull(actual);
            Assert.Equal(
                Convert.ToHexString(expected),
                Convert.ToHexString(actual!));
        }

        /// <summary>
        ///     记录发出的帧，并按「功能码 + 地址 + 数量/值」回应答 —— 写单点/写多点四种响应
        ///     的 PDU 都是这 5 个字节，故同一套回帧逻辑对 FC05/06/15/16 都成立。
        /// </summary>
        private sealed class CaptureTransport : ITransport
        {
            private byte[]? _lastRequest;

            public bool IsConnected { get; private set; }
            public string ConnectionToken => "capture";
            public byte[]? LastSent { get; private set; }

            public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
            public Task DisconnectAsync(CancellationToken ct = default) { IsConnected = false; return Task.CompletedTask; }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _lastRequest = data;
                LastSent = data;
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] request = _lastRequest ?? [];
                byte[] response = new byte[12];
                if (request.Length >= 12)
                {
                    response[0] = request[0];               // 事务号回显
                    response[1] = request[1];
                    response[5] = 0x06;                     // 长度 = unitId + 5 字节 PDU
                    response[6] = request[6];
                    response[7] = request[7];
                    response[8] = request[8];
                    response[9] = request[9];
                    response[10] = request[10];
                    response[11] = request[11];
                }

                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return ValueTask.FromResult(count);
            }

            public ValueTask DisposeAsync() { IsConnected = false; return ValueTask.CompletedTask; }
        }
    }

    /// <summary>
    ///     `Delay Between Polls` **不改变轮询节拍**——参考件真机时序取证
    ///     显示周期恒等于 Scan Rate，
    ///     与该项无关（相加会被判红：间期 100 + delay 500 会变成 ~600 ms）。
    /// </summary>
    public class DelayBetweenPollsTests
    {
        private const int DelayMs = 500;

        [Fact]
        public async Task PollCycle_IgnoresTheConfiguredDelay_AndFollowsTheScanRate()
        {
            GapTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            PollDefinition poll = new()
            {
                StartAddress = 0,
                Length = 2,
                DeviceId = 1,
                PointType = PointType.HoldingRegister,
                IntervalMs = 50,                    // 调度器 clamp 下限
                DelayBetweenPollsMs = DelayMs,
            };

            engine.StartPolling(poll);
            try
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(15);
                while (transport.Stamps.Count < 3 && DateTime.UtcNow < deadline)
                    await Task.Delay(20);
            }
            finally
            {
                engine.StopPolling();
            }

            List<DateTime> stamps = transport.Stamps.ToList();
            Assert.True(stamps.Count >= 3, $"expected >=3 frames, got {stamps.Count}");

            for (int i = 1; i < stamps.Count; i++)
            {
                TimeSpan gap = stamps[i] - stamps[i - 1];
                // 判别上式：把 Delay 加进周期会得到 ~550 ms；参考件实测周期 == ScanRate（50 ms）。
                // 上界取 400 ms，既不依赖机器精度又足以判红「相加」实现。
                Assert.True(gap < TimeSpan.FromMilliseconds(400),
                    $"poll cycle {i} came after {gap.TotalMilliseconds:0} ms — the configured " +
                    $"Delay Between Polls ({DelayMs} ms) must NOT stretch the cycle");
            }

            await engine.DisposeAsync();
        }

        /// <summary>记录每帧发出时刻（线程安全），并回一个合法的 FC03 应答。</summary>
        private sealed class GapTransport : ITransport
        {
            private readonly object _gate = new();
            private readonly List<DateTime> _stamps = [];
            private byte[]? _lastRequest;

            public bool IsConnected { get; private set; }
            public string ConnectionToken => "gap";

            public List<DateTime> Stamps
            {
                get { lock (_gate) { return [.. _stamps]; } }
            }

            public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
            public Task DisconnectAsync(CancellationToken ct = default) { IsConnected = false; return Task.CompletedTask; }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                lock (_gate)
                {
                    _stamps.Add(DateTime.UtcNow);
                }

                _lastRequest = data;
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] request = _lastRequest ?? [];
                byte[] response = new byte[13];
                if (request.Length >= 2)
                {
                    response[0] = request[0];
                    response[1] = request[1];
                    response[5] = 0x07;   // 长度 = unitId + 6 字节 PDU
                    response[6] = 0x01;
                    response[7] = 0x03;   // FC03 Read Holding Registers
                    response[8] = 0x04;   // 字节数 = 2 个寄存器
                    response[9] = 0x00;
                    response[10] = 0x01;
                    response[11] = 0x00;
                    response[12] = 0x02;
                }

                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return ValueTask.FromResult(count);
            }

            public ValueTask DisposeAsync() { IsConnected = false; return ValueTask.CompletedTask; }
        }
    }
}
