using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     `Connection Details ▸ Protocol Selections...` 二级对话框（`Modbus Protocol Selections`）
    ///     的模型接线（docs/modscansim-parity.md §4.6b，一手取证）：
    ///     默认值照参考件、Connection Details / 文档两条持久化路径都要带上这五项。
    /// </summary>
    public class ProtocolSelectionsTests
    {
        [Fact]
        public void Defaults_MatchTheReferenceDialog()
        {
            ProtocolSelections selections = new();

            Assert.Equal(ModbusTransmissionMode.Rtu, selections.Mode);              // STANDARD ▸ RTU 默认选中
            Assert.Equal(ModbusProtocolDialect.Standard, selections.Dialect);       // DANIEL/ENRON/OMNI 组默认未选中
            Assert.Equal(2000, selections.ResponseTimeoutMs);                       // Slave Response Timeout
            Assert.Equal(250, selections.DelayBetweenPollsMs);                      // Delay Between Polls
            Assert.False(selections.ForceMultipleWrite);                            // 复选框默认未勾
        }

        [Fact]
        public void Clone_IsAValueCopy()
        {
            ProtocolSelections source = new()
            {
                Mode = ModbusTransmissionMode.Ascii,
                Dialect = ModbusProtocolDialect.DanielEnronOmni,
                ResponseTimeoutMs = 3200,
                DelayBetweenPollsMs = 40,
                ForceMultipleWrite = true,
            };

            ProtocolSelections copy = source.Clone();

            Assert.NotSame(source, copy);
            Assert.Equal(ModbusTransmissionMode.Ascii, copy.Mode);
            Assert.Equal(ModbusProtocolDialect.DanielEnronOmni, copy.Dialect);
            Assert.Equal(3200, copy.ResponseTimeoutMs);
            Assert.Equal(40, copy.DelayBetweenPollsMs);
            Assert.True(copy.ForceMultipleWrite);

            copy.ResponseTimeoutMs = 1;
            Assert.Equal(3200, source.ResponseTimeoutMs);
        }

        [Fact]
        public void ConnectionSettings_RoundTrip_DoesNotShareTheInstance()
        {
            ModScanViewModel document = new();
            ConnectionSettings settings = new()
            {
                Protocol = new ProtocolSelections
                {
                    Mode = ModbusTransmissionMode.Ascii,
                    Dialect = ModbusProtocolDialect.DanielEnronOmni,
                    ResponseTimeoutMs = 4500,
                    DelayBetweenPollsMs = 75,
                    ForceMultipleWrite = true,
                },
            };

            document.ApplyConnection(settings);

            Assert.Equal(ModbusTransmissionMode.Ascii, document.Protocol.Mode);
            Assert.Equal(ModbusProtocolDialect.DanielEnronOmni, document.Protocol.Dialect);
            Assert.Equal(4500, document.Protocol.ResponseTimeoutMs);
            Assert.Equal(75, document.Protocol.DelayBetweenPollsMs);
            Assert.True(document.Protocol.ForceMultipleWrite);

            ConnectionSettings captured = document.CaptureConnection();
            Assert.Equal(ModbusTransmissionMode.Ascii, captured.Protocol.Mode);
            Assert.Equal(ModbusProtocolDialect.DanielEnronOmni, captured.Protocol.Dialect);
            Assert.Equal(4500, captured.Protocol.ResponseTimeoutMs);
            Assert.Equal(75, captured.Protocol.DelayBetweenPollsMs);
            Assert.True(captured.Protocol.ForceMultipleWrite);

            // 深拷贝语义：改快照不能反噬文档，反之亦然。
            Assert.NotSame(document.Protocol, captured.Protocol);
            captured.Protocol.ResponseTimeoutMs = 1;
            Assert.Equal(4500, document.Protocol.ResponseTimeoutMs);
        }

        [Fact]
        public void ApplyConnection_WithoutTheField_UsesTheReferenceDefaults()
        {
            ModScanViewModel document = new();
            document.ApplyProtocolSelections(new ProtocolSelections { ResponseTimeoutMs = 999, Mode = ModbusTransmissionMode.Ascii });

            // 旧版 settings.json / Auto-Start 配置里没有 protocol 段。
            document.ApplyConnection(new ConnectionSettings { Protocol = null! });

            Assert.Equal(2000, document.Protocol.ResponseTimeoutMs);
            Assert.Equal(250, document.Protocol.DelayBetweenPollsMs);
            Assert.Equal(ModbusTransmissionMode.Rtu, document.Protocol.Mode);
            Assert.Equal(ModbusProtocolDialect.Standard, document.Protocol.Dialect);
            Assert.False(document.Protocol.ForceMultipleWrite);
        }

        [Fact]
        public async Task ConnectCommand_HandsEverySelectionToTheTransportConfig()
        {
            ModScanConnectionConfig? captured = null;
            StubTransport transport = new();
            ModScanViewModel document = new(config =>
            {
                captured = config;
                return (transport, new StubCodec());
            });

            document.ApplyProtocolSelections(new ProtocolSelections
            {
                Mode = ModbusTransmissionMode.Ascii,
                ResponseTimeoutMs = 2500,
                DelayBetweenPollsMs = 90,
                ForceMultipleWrite = true,
            });

            await document.ConnectCommand.ExecuteAsync(null);

            Assert.NotNull(captured);
            Assert.Equal(ModbusTransmissionMode.Ascii, captured!.TransferMode);
            Assert.Equal(2500, captured.ResponseTimeoutMs);
            Assert.Equal(90, captured.DelayBetweenPollsMs);
            Assert.True(captured.ForceMultipleWrite);
            // 强制 FC15/16 是引擎上的可设置属性，连接时以配置为准。
            Assert.True(document.Engine.ForceMultipleWrite);

            await document.DisconnectCommand.ExecuteAsync(null);
            await document.Engine.DisposeAsync();
        }

        [Fact]
        public async Task PollDefinition_CarriesTheDelayBetweenPolls()
        {
            StubTransport transport = new();
            ModScanViewModel document = new(_ => (transport, new StubCodec()));
            document.ApplyProtocolSelections(new ProtocolSelections { DelayBetweenPollsMs = 90 });

            await document.ConnectCommand.ExecuteAsync(null);

            PollDefinition? poll = document.BuildPollDefinition();
            Assert.NotNull(poll);
            Assert.Equal(90, poll!.DelayBetweenPollsMs);

            await document.DisconnectCommand.ExecuteAsync(null);
            await document.Engine.DisposeAsync();
        }

        [Fact]
        public void DocumentState_RoundTripsThroughTheViewModel()
        {
            ModScanViewModel saved = new();
            saved.ApplyProtocolSelections(new ProtocolSelections
            {
                Mode = ModbusTransmissionMode.Ascii,
                Dialect = ModbusProtocolDialect.DanielEnronOmni,
                ResponseTimeoutMs = 4500,
                DelayBetweenPollsMs = 60,
                ForceMultipleWrite = true,
            });

            string json = DocumentFile.ToJson(saved.ToDocumentState());
            ModScanViewModel restored = new();
            restored.ApplyDocumentState(DocumentFile.FromJson(json));

            Assert.Equal(ModbusTransmissionMode.Ascii, restored.Protocol.Mode);
            Assert.Equal(ModbusProtocolDialect.DanielEnronOmni, restored.Protocol.Dialect);
            Assert.Equal(4500, restored.Protocol.ResponseTimeoutMs);
            Assert.Equal(60, restored.Protocol.DelayBetweenPollsMs);
            Assert.True(restored.Protocol.ForceMultipleWrite);
        }

        [Fact]
        public void DocumentFile_WithoutTheField_YieldsTheReferenceDefaults()
        {
            // 旧版保存的 .modscan：没有 protocol 段，读出来必须是参考件默认值。
            const string json = """
            {"version":1,"document":{"name":"ModSca1","deviceId":1,"address":1,"length":100}}
            """;

            ModScanViewModel document = new();
            document.ApplyDocumentState(DocumentFile.FromJson(json));

            Assert.Equal(2000, document.Protocol.ResponseTimeoutMs);
            Assert.Equal(250, document.Protocol.DelayBetweenPollsMs);
            Assert.Equal(ModbusTransmissionMode.Rtu, document.Protocol.Mode);
            Assert.Equal(ModbusProtocolDialect.Standard, document.Protocol.Dialect);
            Assert.False(document.Protocol.ForceMultipleWrite);
        }

        [Fact]
        public void DocumentFile_WithAnExplicitNullProtocol_YieldsTheReferenceDefaults()
        {
            const string json = """
            {"version":1,"document":{"name":"ModSca1","protocol":null}}
            """;

            ModScanViewModel document = new();
            document.ApplyDocumentState(DocumentFile.FromJson(json));

            Assert.NotNull(document.Protocol);
            Assert.Equal(2000, document.Protocol.ResponseTimeoutMs);
        }

        [Fact]
        public void SettingsFiles_CarryTheSelectionsThroughJson()
        {
            string directory = Path.Combine(Path.GetTempPath(), "modscan-protocol-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            ProtocolSelections selections = new()
            {
                Mode = ModbusTransmissionMode.Ascii,
                Dialect = ModbusProtocolDialect.DanielEnronOmni,
                ResponseTimeoutMs = 4500,
                DelayBetweenPollsMs = 60,
                ForceMultipleWrite = true,
            };

            // settings.json（AppSettingsStore）
            string settingsPath = Path.Combine(directory, "settings.json");
            AppSettingsStore.Save(settingsPath, new ModScanAppSettings
            {
                LastConnection = new ConnectionSettings { Protocol = selections.Clone() },
            });
            ProtocolSelections fromSettings = AppSettingsStore.Load(settingsPath).LastConnection.Protocol;
            AssertSelections(fromSettings, selections);

            // Auto-Start 配置文件（AutoStartConfigFile）
            string configPath = Path.Combine(directory, "auto.modscanauto");
            AutoStartConfigFile.Save(configPath, new AutoStartConfig
            {
                Connection = new ConnectionSettings { Protocol = selections.Clone() },
            });
            ProtocolSelections fromConfig = AutoStartConfigFile.Load(configPath).Connection.Protocol;
            AssertSelections(fromConfig, selections);
        }

        private static void AssertSelections(ProtocolSelections actual, ProtocolSelections expected)
        {
            Assert.Equal(expected.Mode, actual.Mode);
            Assert.Equal(expected.Dialect, actual.Dialect);
            Assert.Equal(expected.ResponseTimeoutMs, actual.ResponseTimeoutMs);
            Assert.Equal(expected.DelayBetweenPollsMs, actual.DelayBetweenPollsMs);
            Assert.Equal(expected.ForceMultipleWrite, actual.ForceMultipleWrite);
        }

        /// <summary>最小传输替身：连接成功、回固定帧，足以让 Connect/Poll 路径跑通。</summary>
        private sealed class StubTransport : ITransport
        {
            public bool IsConnected { get; private set; }
            public string ConnectionToken => "stub";

            public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
            public Task DisconnectAsync(CancellationToken ct = default) { IsConnected = false; return Task.CompletedTask; }
            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] response = [0x03, 0x02, 0x00, 0x01];
                response.AsMemory().CopyTo(buffer);
                return ValueTask.FromResult(response.Length);
            }

            public ValueTask DisposeAsync() { IsConnected = false; return ValueTask.CompletedTask; }
        }

        private sealed class StubCodec : IProtocolCodec
        {
            public string ProtocolName => "stub";

            public byte[] Encode(ProtocolRequest request) => [request.FunctionCode, request.SlaveAddress];

            public ProtocolResponse Decode(byte[] response) =>
                new() { IsSuccess = true, Data = response };

            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) => FrameCheckResult.Complete;
        }
    }
}
