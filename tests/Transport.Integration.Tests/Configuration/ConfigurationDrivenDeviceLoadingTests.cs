using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Modbus.Configuration;

namespace Transport.Integration.Tests
{

    /// <summary>
    ///     配置驱动设备加载的端到端锁
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         锁的是**整条链**：<c>appsettings.json</c> 文件 → <see cref="IConfiguration" /> →
    ///         <c>LoadDevicesFromConfigurationAsync</c> → <see cref="IDeviceFactory.CreateDeviceAsync" /> →
    ///         <see cref="IDevice" /> 实例。只测 <c>JsonSerializer.Deserialize&lt;T&gt;</c> 会漏掉
    ///         binder 不填 <see cref="DeviceConfigurationEntry.Parameters" />（<c>JsonElement</c>）这一层，
    ///         那正是「配置驱动加载整体不可用」的根因。
    ///     </para>
    ///     <para>
    ///         参数逐字段断言靠一个**假注册器**：它最后注册、覆盖各协议的创建器，从而拿到
    ///         <c>LoadDevicesFromConfigurationAsync</c> 真正交给工厂的 <see cref="IDeviceParameters" />。
    ///         真实创建器另有一条用例（<see cref="SampleAppSettings_LoadsAllDevices_ThroughRealCreators" />）。
    ///     </para>
    /// </remarks>
    public class ConfigurationDrivenDeviceLoadingTests
    {
        private const string SampleAppSettingsRelativePath = "samples/BasicRead/appsettings.json";

        // --------------------------------------------------------- A. 样例原样加载

        [Fact]
        public async Task SampleAppSettings_LoadsAllDevices_ThroughRealCreators()
        {
            IConfiguration configuration = BuildSampleConfiguration();
            await using ServiceProvider provider = BuildProvider(configuration);

            await provider.LoadDevicesFromConfigurationAsync();

            IDeviceRegistry registry = provider.GetRequiredService<IDeviceRegistry>();
            string[] deviceIds = registry.GetAllDeviceIds().OrderBy(id => id, StringComparer.Ordinal).ToArray();

            // 样例里只有一台 Modbus 设备：它必须建出来（此前一台都建不出）。
            Assert.Equal(["plc-01"], deviceIds);

            IDevice modbus = registry.Get("plc-01");
            Assert.Equal("1号 PLC", modbus.Name);

            // 地址面：字符串枚举 DataType 由 binder 按名字绑定
            Assert.True(registry.TryGetAddresses("plc-01", out IReadOnlyList<AddressDescriptor>? modbusAddresses));
            Assert.Equal(4, modbusAddresses!.Count);
            Assert.Equal(DataType.UInt16, modbusAddresses[0].DataType);
            Assert.Equal(DataType.Int16, modbusAddresses[2].DataType);
            Assert.Equal(0.1, modbusAddresses[2].Scale);
        }

        [Fact]
        public async Task SampleAppSettings_BindsTypedParameters_FieldByField()
        {
            IConfiguration configuration = BuildSampleConfiguration();
            CapturingDeviceProtocolRegistrar capture = new("Modbus");
            await using ServiceProvider provider = BuildProvider(configuration, capture);

            await provider.LoadDevicesFromConfigurationAsync();

            ModbusDeviceParameters modbus = Assert.IsType<ModbusDeviceParameters>(capture.Parameters["Modbus"]);
            Assert.Equal("Modbus", modbus.ProtocolName);
            Assert.Equal("plc-01", modbus.DeviceId);
            Assert.Equal("1号 PLC", modbus.Name);
            Assert.Equal((byte)1, modbus.SlaveAddress);
            Assert.Equal((byte)0, modbus.MasterAddress);
            Assert.Equal(ModbusConnectionType.Tcp, modbus.ConnectionType);
            Assert.Equal(Endian.BigEndianLsb, modbus.Endian);
            Assert.Equal(100, modbus.AddressCombinerMaxCount);
            Assert.NotNull(modbus.TcpOptions);
            Assert.Equal("192.168.1.100", modbus.TcpOptions!.Host);
            Assert.Equal(502, modbus.TcpOptions.Port);
            Assert.Equal(5000, modbus.TcpOptions.ConnectTimeoutMs);
            Assert.Equal(3000, modbus.TcpOptions.ReadTimeoutMs);
        }

        // --------------------------------------------------------- B. 两种枚举写法

        [Theory]
        [InlineData("\"Tcp\"", "\"LittleEndianMsb\"")]
        [InlineData(null, null)]   // null = 走数字枚举写法（由 (int) 枚举值拼 JSON）
        public async Task EnumParameters_StringAndNumericWritings_BothBind(string? connectionType, string? endian)
        {
            string connectionTypeJson = connectionType ?? ((int)ModbusConnectionType.Tcp).ToString();
            string endianJson = endian ?? ((int)Endian.LittleEndianMsb).ToString();

            string json = $$"""
            {
              "Transport": {
                "Devices": {
                  "enum-probe": {
                    "Protocol": "Modbus",
                    "Parameters": {
                      "DeviceId": "enum-probe",
                      "Name": "枚举探针",
                      "SlaveAddress": 7,
                      "ConnectionType": {{connectionTypeJson}},
                      "Endian": {{endianJson}}
                    }
                  }
                }
              }
            }
            """;

            CapturingDeviceProtocolRegistrar capture = new("Modbus");
            await using ServiceProvider provider = BuildProvider(BuildConfigurationFromJson(json), capture);

            await provider.LoadDevicesFromConfigurationAsync();

            ModbusDeviceParameters parameters = Assert.IsType<ModbusDeviceParameters>(capture.Parameters["Modbus"]);
            Assert.Equal(ModbusConnectionType.Tcp, parameters.ConnectionType);
            Assert.Equal(Endian.LittleEndianMsb, parameters.Endian);
            Assert.Equal((byte)7, parameters.SlaveAddress);
        }

        /// <summary>
        ///     <c>JsonElement</c> 通道（<see cref="DeviceConfigurationEntry.Parameters" />，代码内构造配置走这条路）
        ///     同样两种写法都收 —— 共享 options 里注册了 <c>JsonStringEnumConverter</c>。
        /// </summary>
        [Fact]
        public async Task ParseParameters_JsonElementChannel_AcceptsStringAndNumericEnums()
        {
            await using ServiceProvider provider = BuildProvider(BuildSampleConfiguration());
            await provider.LoadDevicesFromConfigurationAsync();
            IDeviceFactory factory = provider.GetRequiredService<IDeviceFactory>();

            using JsonDocument byName = JsonDocument.Parse(
                """{"DeviceId":"j","Name":"j","ConnectionType":"Tcp","Endian":"LittleEndianMsb"}""");
            ModbusDeviceParameters fromNames =
                Assert.IsType<ModbusDeviceParameters>(factory.ParseParameters("Modbus", byName.RootElement));

            string numericJson = $$"""
            {"DeviceId":"j","Name":"j","ConnectionType":{{(int)ModbusConnectionType.Tcp}},"Endian":{{(int)Endian.LittleEndianMsb}}}
            """;
            using JsonDocument byNumber = JsonDocument.Parse(numericJson);
            ModbusDeviceParameters fromNumbers =
                Assert.IsType<ModbusDeviceParameters>(factory.ParseParameters("Modbus", byNumber.RootElement));

            Assert.Equal(ModbusConnectionType.Tcp, fromNames.ConnectionType);
            Assert.Equal(Endian.LittleEndianMsb, fromNames.Endian);
            Assert.Equal(ModbusConnectionType.Tcp, fromNumbers.ConnectionType);
            Assert.Equal(Endian.LittleEndianMsb, fromNumbers.Endian);
        }

        // --------------------------------------------------------- C/D. 现有校验不得被打松

        [Fact]
        public async Task DeviceWithoutParameters_StillFailsWithParametersRequired()
        {
            const string json = """
            {
              "Transport": {
                "Devices": {
                  "no-parameters": { "Protocol": "Modbus" }
                }
              }
            }
            """;

            await using ServiceProvider provider = BuildProvider(BuildConfigurationFromJson(json));

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.LoadDevicesFromConfigurationAsync());

            Assert.Contains("Parameters are required", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task UnknownProtocol_StillFailsFast()
        {
            const string json = """
            {
              "Transport": {
                "Devices": {
                  "unknown": {
                    "Protocol": "NoSuchProtocol",
                    "Parameters": { "DeviceId": "unknown", "Name": "未知协议" }
                  }
                }
              }
            }
            """;

            await using ServiceProvider provider = BuildProvider(BuildConfigurationFromJson(json));

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.LoadDevicesFromConfigurationAsync());

            Assert.Contains("Unsupported protocol", ex.Message, StringComparison.Ordinal);
        }

        // --------------------------------------------------------- helpers

        private static IConfiguration BuildSampleConfiguration() =>
            new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile(SampleAppSettingsRelativePath, optional: false)
                .Build();

        private static IConfiguration BuildConfigurationFromJson(string json) =>
            new ConfigurationBuilder()
                .AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                .Build();

        /// <summary>
        ///     与 <c>samples/BasicRead/Program.cs</c> 同形的容器：配置 + 传输 + 配置系统 + Modbus 协议。
        ///     额外的注册器**最后**加入，于是它的 <c>Register</c> 最后执行，可以覆盖创建器抓参数。
        /// </summary>
        private static ServiceProvider BuildProvider(
            IConfiguration configuration,
            IDeviceProtocolRegistrar? lastRegistrar = null)
        {
            ServiceCollection services = new();
            services.AddSingleton(configuration);
            services.AddLogging();
            services.AddTransport();
            services.AddTransportConfiguration(configuration);
            services.AddModbus();

            if (lastRegistrar is not null)
            {
                services.AddSingleton(lastRegistrar);
            }

            return services.BuildServiceProvider();
        }

        /// <summary>
        ///     抓参数的假注册器：为指定协议登记「记录参数 + 返回哑设备」的创建器。
        /// </summary>
        private sealed class CapturingDeviceProtocolRegistrar : IDeviceProtocolRegistrar
        {
            private readonly string[] _protocols;

            public CapturingDeviceProtocolRegistrar(params string[] protocols)
            {
                _protocols = protocols;
            }

            public Dictionary<string, IDeviceParameters> Parameters { get; } = new(StringComparer.Ordinal);

            public void Register(IDeviceFactory factory)
            {
                foreach (string protocol in _protocols)
                {
                    factory.RegisterCreator(protocol, (parameters, _) =>
                    {
                        Parameters[protocol] = parameters;
                        return Task.FromResult<IDevice>(
                            new CapturedDevice(parameters.DeviceId, parameters.Name, protocol));
                    });
                }
            }
        }

        /// <summary>哑设备：只回放 DeviceId/Name/ProtocolName，通信面一律不支持（本文件不通信）。</summary>
        private sealed class CapturedDevice : IDevice
        {
            public CapturedDevice(string deviceId, string name, string protocolName)
            {
                DeviceId = deviceId;
                Name = name;
                ProtocolName = protocolName;
            }

            public string DeviceId { get; }

            public string Name { get; }

            public string ProtocolName { get; }

            public bool IsConnected => false;

            public Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default) =>
                throw new NotSupportedException("captured device does not communicate");

            public Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default) =>
                throw new NotSupportedException("captured device does not communicate");

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
