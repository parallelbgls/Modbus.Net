using Microsoft.Extensions.DependencyInjection;
using Transport.Configuration;
using Transport.Modbus.Codec;
using Transport.Modbus.Configuration;

namespace Transport.Modbus.Tests
{

    /// <summary>
    ///     DI 入口的「codec 形态 ↔ ConnectionType」一致性校验，以及
    ///     <c>AddModbusRtu()</c> / <c>AddModbusAscii()</c> 的端到端覆盖。
    /// </summary>
    /// <remarks>
    ///     与 codec 单测的分工：这里不直接调 <c>Encode</c>，而是走真实 DI 图
    ///     （<c>AddTransport</c> + <c>AddModbus[变体]</c> + <see cref="IDeviceProtocolRegistrar" />）
    ///     创建设备，由设备层的首次读事务产出帧，再对 stub 传输收到的**首帧字节**断言形态。
    ///     这正是审计 M-01/M-02 的现场：默认注册 + <c>ConnectionType=Rtu</c> 时，
    ///     codec 仍是 MBAP（TCP）形态，串口上会发出带 MBAP 头的帧。
    /// </remarks>
    public class ModbusDiTransportVariantTests
    {
        // 一次 FC03 读单个保持寄存器（slave=1, start=0, qty=1）在各形态下的期望首帧 —
        // 全部由 stub 传输实测捕获，断言的是设备层真实发出的字节。
        private const string RtuReadHoldingFrameHex = "01 03 00 00 00 01 84 0A";
        private const string TcpReadHoldingFrameHex = "00 01 00 00 00 06 01 03 00 00 00 01";

        [Fact]
        public async Task DefaultRegistration_WithRtuConnectionType_ThrowsInsteadOfSendingMbapFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbus());

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateDeviceAsync(provider, ModbusConnectionType.Rtu));

            Assert.Contains("ModbusTcpMSpecCodec", ex.Message, StringComparison.Ordinal);
            Assert.Contains("ConnectionType=Rtu", ex.Message, StringComparison.Ordinal);
            Assert.Contains("AddModbusRtu", ex.Message, StringComparison.Ordinal);

            // fail-fast 必须发生在发送之前：不得静默在串口上发出 MBAP 帧。
            Assert.Empty(factory.SentFrames);
            Assert.Empty(factory.CreatedTransportKinds);
        }

        [Fact]
        public async Task DefaultRegistration_WithAsciiConnectionType_ThrowsInsteadOfSendingMbapFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbus());

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateDeviceAsync(provider, ModbusConnectionType.Ascii));

            Assert.Contains("ConnectionType=Ascii", ex.Message, StringComparison.Ordinal);
            Assert.Contains("AddModbusAscii", ex.Message, StringComparison.Ordinal);
            Assert.Empty(factory.SentFrames);
            Assert.Empty(factory.CreatedTransportKinds);
        }

        [Fact]
        public async Task AddModbusThenAddModbusRtu_ExplicitVariantReplacesDefaultCodec_AndSendsRtuFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services =>
            {
                services.AddModbus();
                services.AddModbusRtu();
            });

            // 显式变体必须压过 AddModbus() 的默认 TCP 注册（TryAdd 先到先得的缺陷）。
            Assert.IsType<ModbusRtuMSpecCodec>(provider.GetRequiredService<IProtocolCodec>());

            IDevice device = await CreateDeviceAsync(provider, ModbusConnectionType.Rtu);
            await TriggerFirstReadAsync(device);

            byte[] frame = Assert.Single(factory.SentFrames);
            Assert.Equal(Hex(RtuReadHoldingFrameHex), frame);
            Assert.Equal(new[] { "com" }, factory.CreatedTransportKinds);
            AssertNoMbapPrefix(frame);
        }

        [Fact]
        public async Task AddModbusRtu_Standalone_RegistersDevicePipeline_AndSendsRtuFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbusRtu());

            Assert.IsType<ModbusRtuMSpecCodec>(provider.GetRequiredService<IProtocolCodec>());

            IDevice device = await CreateDeviceAsync(provider, ModbusConnectionType.Rtu);
            await TriggerFirstReadAsync(device);

            byte[] frame = Assert.Single(factory.SentFrames);
            Assert.Equal(Hex(RtuReadHoldingFrameHex), frame);
            AssertNoMbapPrefix(frame);
        }

        [Fact]
        public async Task AddModbusAscii_Standalone_RegistersDevicePipeline_AndSendsAsciiFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbusAscii());

            Assert.IsType<ModbusAsciiMSpecCodec>(provider.GetRequiredService<IProtocolCodec>());

            IDevice device = await CreateDeviceAsync(provider, ModbusConnectionType.Ascii);
            await TriggerFirstReadAsync(device);

            byte[] frame = Assert.Single(factory.SentFrames);

            // ASCII 形态：':' + 十六进制正文 + LRC + CRLF，且正文是 01 03 00 00 00 01 的 LRC 帧。
            Assert.Equal((byte)':', frame[0]);
            Assert.Equal((byte)0x0D, frame[frame.Length - 2]);
            Assert.Equal((byte)0x0A, frame[frame.Length - 1]);

            string payload = System.Text.Encoding.ASCII.GetString(frame, 1, frame.Length - 3);
            Assert.Equal(14, payload.Length);
            Assert.All(payload, c => Assert.True(Uri.IsHexDigit(c), $"非十六进制字符: '{c}'"));

            // ASCII 二进制 ADU = 从站地址(1) + PDU(5) + LRC(1) = 7 字节（RTU 是 8：CRC 占 2 字节）。
            byte[] binaryAdu = Convert.FromHexString(payload);
            Assert.Equal(7, binaryAdu.Length);
            Assert.Equal(new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 }, binaryAdu[..6]);

            // LRC = 前 6 字节和的二进制补码。
            byte sum = 0;
            for (int i = 0; i < 6; i++)
            {
                sum += binaryAdu[i];
            }

            Assert.Equal((byte)(-sum), binaryAdu[6]);
            AssertNoMbapPrefix(frame);
        }

        [Fact]
        public async Task AddModbusTcp_WithTcpConnectionType_FrameBytesUnchanged()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbusTcp());

            Assert.IsType<ModbusTcpMSpecCodec>(provider.GetRequiredService<IProtocolCodec>());

            IDevice device = await CreateDeviceAsync(provider, ModbusConnectionType.Tcp);
            await TriggerFirstReadAsync(device);

            // 反向护栏：修 A（形态校验/变体注册）不得静默改 B（TCP 逐字节行为）。
            byte[] frame = Assert.Single(factory.SentFrames);
            Assert.Equal(Hex(TcpReadHoldingFrameHex), frame);
            Assert.Equal(new[] { "tcp" }, factory.CreatedTransportKinds);
        }

        [Fact]
        public async Task DefaultRegistration_WithUdpConnectionType_StaysAllowed_AndSendsMbapFrame()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbus());

            // UDP 与 TCP 同走 MBAP（审计已裁定「UDP 走 MBAP」不是缺陷）→ 不得被形态校验误伤。
            IDevice device = await CreateDeviceAsync(provider, ModbusConnectionType.Udp);
            await TriggerFirstReadAsync(device);

            byte[] frame = Assert.Single(factory.SentFrames);
            Assert.Equal(Hex(TcpReadHoldingFrameHex), frame);
            Assert.Equal(new[] { "udp" }, factory.CreatedTransportKinds);
        }

        [Fact]
        public async Task RtuCodec_WithTcpConnectionType_ThrowsConfigurationError()
        {
            RecordingTransportFactory factory = new();
            using ServiceProvider provider = BuildProvider(factory, services => services.AddModbusRtu());

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateDeviceAsync(provider, ModbusConnectionType.Tcp));

            Assert.Contains("ModbusRtuMSpecCodec", ex.Message, StringComparison.Ordinal);
            Assert.Contains("ConnectionType=Tcp", ex.Message, StringComparison.Ordinal);
            Assert.Empty(factory.SentFrames);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        ///     构建与真实宿主同形的容器：stub <see cref="ITransportFactory" />（先注册，
        ///     <c>AddTransport</c> 的 TryAdd 不会覆盖）→ <c>AddTransport</c> → 设备工厂 →
        ///     协议注册（<c>AddModbus...</c>），最后按 <c>LoadDevicesFromConfigurationAsync</c>
        ///     的做法让各注册器向设备工厂登记创建器。
        /// </summary>
        private static ServiceProvider BuildProvider(RecordingTransportFactory factory, Action<IServiceCollection> addProtocol)
        {
            ServiceCollection services = new();
            services.AddSingleton<ITransportFactory>(factory);
            services.AddTransport();
            services.AddSingleton<DeviceFactory>();
            services.AddSingleton<IDeviceFactory>(sp => sp.GetRequiredService<DeviceFactory>());

            addProtocol(services);

            ServiceProvider provider = services.BuildServiceProvider();
            IDeviceFactory deviceFactory = provider.GetRequiredService<IDeviceFactory>();
            foreach (IDeviceProtocolRegistrar registrar in provider.GetServices<IDeviceProtocolRegistrar>())
            {
                registrar.Register(deviceFactory);
            }

            return provider;
        }

        private static Task<IDevice> CreateDeviceAsync(IServiceProvider provider, ModbusConnectionType connectionType)
        {
            ModbusDeviceParameters parameters = new()
            {
                DeviceId = "di-modbus",
                Name = "DI Modbus",
                SlaveAddress = 1,
                ConnectionType = connectionType,
                TcpOptions = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 },
                UdpOptions = new UdpTransportOptions { Host = "127.0.0.1", Port = 502 },
                ComOptions = new ComTransportOptions { PortName = "COM9" }
            };

            return provider.GetRequiredService<IDeviceFactory>().CreateDeviceAsync(parameters);
        }

        /// <summary>
        ///     触发一次 FC03 读事务。stub 传输在 <c>SendAsync</c> 里捕获首帧后立即抛错，
        ///     设备层把异常收敛为失败结果 —— 这里不关心结果，只关心**发出了哪一帧**。
        /// </summary>
        private static async Task TriggerFirstReadAsync(IDevice device)
        {
            AddressDescriptor address = new()
            {
                Id = "holding-0",
                Name = "保持寄存器 0",
                Area = "4X",
                Address = 0,
                Count = 1,
                DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);
            Assert.False(result.IsSuccess);
        }

        private static void AssertNoMbapPrefix(byte[] frame)
        {
            // MBAP 头 = transactionId(2) + protocolId(2)=0x0000 + length(2) + unitId(1)；
            // RTU/ASCII 帧不可能以 MBAP 头开始 —— 帧首即从站地址（RTU）或 ':'（ASCII）。
            bool looksLikeMbap = frame.Length >= 7
                && frame[2] == 0x00
                && frame[3] == 0x00
                && frame[4] == 0x00
                && frame[5] == (byte)(frame.Length - 6);

            Assert.False(looksLikeMbap, $"帧带 MBAP 头: {Convert.ToHexString(frame)}");
        }

        private static byte[] Hex(string spacedHex) => Convert.FromHexString(spacedHex.Replace(" ", string.Empty));

        /// <summary>捕获发送帧的传输替身：首帧即抛错，避免测试等待一个永不到来的响应。</summary>
        private sealed class RecordingTransport : ITransport
        {
            private readonly RecordingTransportFactory _owner;

            public RecordingTransport(RecordingTransportFactory owner)
            {
                _owner = owner;
            }

            public string ConnectionToken => "stub://modbus";

            public bool IsConnected => true;

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _owner.SentFrames.Add((byte[])data.Clone());
                throw new TransportException(ErrorCode.ConnectionLost, "stub transport stopped after capturing the frame");
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) =>
                throw new TransportException(ErrorCode.ConnectionLost, "stub transport has no response");

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        /// <summary>按 <see cref="ModbusConnectionType" /> 分发到对应传输工厂方法，并记录调用种类。</summary>
        private sealed class RecordingTransportFactory : ITransportFactory
        {
            public List<byte[]> SentFrames { get; } = [];

            public List<string> CreatedTransportKinds { get; } = [];

            public ITransport Create(string connectionKey) => throw new NotSupportedException("stub: Use Create*Transport");

            public ITransport CreateTcpTransport(TcpTransportOptions options)
            {
                CreatedTransportKinds.Add("tcp");
                return new RecordingTransport(this);
            }

            public ITransport CreateUdpTransport(UdpTransportOptions options)
            {
                CreatedTransportKinds.Add("udp");
                return new RecordingTransport(this);
            }

            public ITransport CreateComTransport(ComTransportOptions options)
            {
                CreatedTransportKinds.Add("com");
                return new RecordingTransport(this);
            }
        }
    }
}
