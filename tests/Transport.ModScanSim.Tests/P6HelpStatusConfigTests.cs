using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using ModCommon.Models;
using ModCommon.Services;
using ModSimSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     P6 后半单元锁：Help/About 逐字常量（§4.4 含 `(OLE/JET Disabled, MMI Disabled)`）、
    ///     Connection Status Counters 常量与引擎计数器、Save/Restore Test Config 的
    ///     可注入文件选择器回环（只写临时目录，不碰真实用户目录）。
    /// </summary>
    [Collection("modsim-tcp")]
    public class P6HelpStatusConfigTests
    {
        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-p6-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static int FreePort()
        {
            TcpListener listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        [Fact]
        public void HelpTopics_And_About_Constants_Verbatim()
        {
            Assert.Equal("Help Topics", MenuConstants.HelpTopicsTitle);
            Assert.Equal("Help Topics", MenuConstants.HelpTopics);
            Assert.Equal("Local help topics are not included in this recreation.", MenuConstants.HelpTopicsPlaceholder);
            Assert.Equal("OK", MenuConstants.HelpTopicsOkButton);
            // 参考件实测：
            // ModSim Help ▸ Topics 在无 WinHelp 引擎的本机弹标题 ModSim32 的 `Failed to launch help.` 框。
            Assert.Equal("Failed to launch help.", MenuConstants.HelpLaunchFailedMessage);
            Assert.Equal("ModSim32", ClassicText.ModSimTitle);

            // §4.4 逐字
            Assert.Equal("ModScan...MODBUS DATA SCANNER", MenuConstants.AboutCaption);
            Assert.Equal("ModScan - (Version 8.A00-10)", MenuConstants.AboutVersion);
            Assert.Equal("Copyright © 2014", MenuConstants.AboutCopyright);
            Assert.Equal("(OLE/JET Disabled, MMI Disabled)", MenuConstants.AboutLicenseLevel);
            Assert.Contains("(OLE/JET Disabled, MMI Disabled)", MenuConstants.AboutLicenseLevel);
            Assert.Equal("Registered To:", MenuConstants.AboutRegisteredTo);
            Assert.Equal("OPTO22", MenuConstants.AboutRegisteredOem);
            Assert.Equal("APT", MenuConstants.AboutRegisteredDealer);
            Assert.Equal("Web: http://www.win-tech.com", MenuConstants.AboutWeb);
            Assert.Equal("Email: support@win-tech.com", MenuConstants.AboutEmail);
            Assert.Equal("P.O.Box 907, Lewisburg, WV 24901", MenuConstants.AboutPostalAddress);
            Assert.Equal("(304) 645-5966", MenuConstants.AboutPhone);
            Assert.Equal("OK", MenuConstants.AboutOkButton);
            Assert.Equal("About ModScan32...", MenuConstants.AboutModScan);
            Assert.Equal("About Modsim32...", MenuConstants.AboutModSim);
        }

        [Fact]
        public void ConnectionStatusCounters_Constants_Verbatim()
        {
            Assert.Equal("Connection Status Counters", MenuConstants.ConnectionStatusCountersTitle);
            Assert.Equal("modbus/TCP:", MenuConstants.ConnectionStatusTcpChannel);
            for (int i = 1; i <= 9; i++)
                Assert.Equal($"COMM {i}:", MenuConstants.ConnectionStatusSerialChannel(i));
            Assert.Equal("Valid Messages", MenuConstants.ConnectionStatusValidMessages);
            Assert.Equal("Invalid CRCs", MenuConstants.ConnectionStatusInvalidCrcs);
            Assert.Equal("Reset", MenuConstants.ConnectionStatusResetButton);
            Assert.Equal("Cancel", MenuConstants.ConnectionStatusCancelButton);
        }

        [Fact]
        public void Engine_StatusChannelForPort_MapsCom1To9Only()
        {
            Assert.Equal(1, ModSimEngine.StatusChannelForPort("COM1"));
            Assert.Equal(6, ModSimEngine.StatusChannelForPort("COM6"));
            Assert.Equal(9, ModSimEngine.StatusChannelForPort("COM9"));
            Assert.Equal(-1, ModSimEngine.StatusChannelForPort("COM10"));
            Assert.Equal(-1, ModSimEngine.StatusChannelForPort("COM110"));
            Assert.Equal(-1, ModSimEngine.StatusChannelForPort("XYZ"));
            Assert.Equal(-1, ModSimEngine.StatusChannelForPort(null));
            Assert.Equal(ModSimEngine.StatusChannelCount, 1 + 9);
        }

        [Fact]
        public async Task Engine_Counters_StartAtZero_AndResetZeroesThem()
        {
            await using ModSimEngine engine = new();
            Assert.Equal(0, engine.GetValidMessages(ModSimEngine.TcpStatusChannel));
            Assert.Equal(0, engine.GetInvalidCrcs(ModSimEngine.TcpStatusChannel));
            Assert.Equal(0, engine.TotalValidMessages);
            Assert.Equal(0, engine.TotalInvalidCrcs);

            engine.RecordInvalidCrc("COM6");
            Assert.Equal(1, engine.GetInvalidCrcs(6));
            Assert.Equal(1, engine.TotalInvalidCrcs);

            engine.ResetCounters();
            for (int channel = 0; channel < ModSimEngine.StatusChannelCount; channel++)
            {
                Assert.Equal(0, engine.GetValidMessages(channel));
                Assert.Equal(0, engine.GetInvalidCrcs(channel));
            }

            Assert.Equal(0, engine.RequestCount);
            Assert.Equal(0, engine.ResponseCount);
        }

        [Fact]
        public async Task Engine_TcpRequest_IncrementsTcpChannel_ValidMessages()
        {
            int port = FreePort();
            await using ModSimEngine engine = new();
            engine.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);
            engine.SetHoldingRegister(5, 4321);
            await engine.StartAsync(port);

            await using ModScanEngine master = new ModScanEngine();
            await master.ConnectAsync(new ModScanConnectionConfig
            {
                UseTcp = true,
                Host = "127.0.0.1",
                Port = port,
            });

            bool ok = await master.PollOnceAsync(new PollDefinition
            {
                StartAddress = 5,
                Length = 1,
                DeviceId = 1,
                PointType = PointType.HoldingRegister,
                IntervalMs = 100,
            });
            Assert.True(ok);

            Assert.True(engine.GetValidMessages(ModSimEngine.TcpStatusChannel) >= 1);
            Assert.Equal(0, engine.GetInvalidCrcs(ModSimEngine.TcpStatusChannel));
            Assert.Equal(0, engine.GetValidMessages(6)); // serial row stays zero
            Assert.True(engine.RequestCount >= 1);

            engine.ResetCounters();
            Assert.Equal(0, engine.GetValidMessages(ModSimEngine.TcpStatusChannel));
            Assert.Equal(0, engine.RequestCount);
        }

        [Fact]
        public void TestConfigFile_RoundTripsDocumentsAndConnection()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "roundtrip" + TestConfigFile.Extension);
            try
            {
                ModSimTestConfig config = new()
                {
                    Connection = new TestConfigConnection { TcpPort = 1502, SerialPortName = "COM6" },
                    Documents =
                    [
                        new TestConfigDocument
                        {
                            Name = "ModSim1",
                            State = new ScanDocumentState
                            {
                                Name = "ModSim1",
                                DeviceId = 7,
                                Address = 600,
                                Length = 5,
                                PointType = PointType.HoldingRegister,
                                ShowTraffic = true,
                            },
                        },
                        new TestConfigDocument
                        {
                            Name = "ModSim2",
                            State = new ScanDocumentState
                            {
                                Name = "ModSim2",
                                DeviceId = 9,
                                Address = 1,
                                Length = 10,
                                PointType = PointType.InputRegister,
                            },
                        },
                    ],
                };

                TestConfigFile.Save(path, config);
                Assert.True(File.Exists(path));

                ModSimTestConfig loaded = TestConfigFile.Load(path);
                Assert.Equal(1502, loaded.Connection.TcpPort);
                Assert.Equal("COM6", loaded.Connection.SerialPortName);
                Assert.Equal(2, loaded.Documents.Count);
                Assert.Equal("ModSim1", loaded.Documents[0].Name);
                Assert.Equal(7, loaded.Documents[0].State.DeviceId);
                Assert.Equal(600, loaded.Documents[0].State.Address);
                Assert.True(loaded.Documents[0].State.ShowTraffic);
                Assert.Equal("ModSim2", loaded.Documents[1].Name);
                Assert.Equal(PointType.InputRegister, loaded.Documents[1].State.PointType);

                Assert.Throws<InvalidDataException>(() => TestConfigFile.FromJson("not json"));
                Assert.Throws<InvalidDataException>(() =>
                    TestConfigFile.FromJson("{\"version\":99,\"config\":{\"documents\":[]}}"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task Shell_SaveRestoreTestConfig_RoundTripsDocsAndConnection_WithInjectedPickers()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "config" + TestConfigFile.Extension);
            try
            {
                await using ModSimShellViewModel shell = new();
                shell.Documents[0].AddressText = "0600";
                shell.Documents[0].LengthText = "5";
                shell.Documents[0].DeviceIdText = "7";
                shell.Documents[0].SelectedPointTypeIndex = 2; // 03 HOLDING REGISTER
                ModSimViewModel second = shell.NewDocumentCore();
                second.AddressText = "1000";
                second.LengthText = "8";
                shell.LastTcpPort = 1502;
                shell.LastSerialPortName = "COM6";

                shell.TestConfigSaveFilePicker = suggested =>
                {
                    Assert.Equal(MenuConstants.TestConfigDialogTitle, suggested);
                    return Task.FromResult<string?>(path);
                };
                Assert.True(await shell.SaveTestConfigAsync());
                Assert.True(File.Exists(path));
                Assert.Null(shell.LastTestConfigError);

                // Wreck the in-memory state, then restore from the saved file.
                shell.Documents[0].AddressText = "0001";
                shell.Documents[0].LengthText = "99";
                shell.Documents[0].DeviceIdText = "1";
                shell.LastTcpPort = 502;
                shell.LastSerialPortName = null;

                shell.TestConfigOpenFilePicker = () => Task.FromResult<string?>(path);
                Assert.True(await shell.RestoreTestConfigAsync());
                Assert.Null(shell.LastTestConfigError);

                Assert.Equal(2, shell.Documents.Count);
                Assert.Equal("ModSim1", shell.Documents[0].DocumentName);
                Assert.Equal("ModSim2", shell.Documents[1].DocumentName);
                Assert.Equal("0600", shell.Documents[0].AddressText);
                Assert.Equal("5", shell.Documents[0].LengthText);
                Assert.Equal("7", shell.Documents[0].DeviceIdText);
                Assert.Equal("1000", shell.Documents[1].AddressText);
                Assert.Equal("8", shell.Documents[1].LengthText);
                Assert.Equal(1502, shell.LastTcpPort);
                Assert.Equal("COM6", shell.LastSerialPortName);
                Assert.True(shell.HasDocuments);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task Shell_SaveRestoreTestConfig_CancelledPicker_ReturnsFalseWithoutWriting()
        {
            string dir = TempDir();
            try
            {
                await using ModSimShellViewModel shell = new();
                shell.TestConfigSaveFilePicker = _ => Task.FromResult<string?>(null);
                Assert.False(await shell.SaveTestConfigAsync());
                Assert.Null(shell.LastTestConfigError);

                shell.TestConfigOpenFilePicker = () => Task.FromResult<string?>(null);
                Assert.False(await shell.RestoreTestConfigAsync());
                Assert.Null(shell.LastTestConfigError);
                Assert.Single(shell.Documents);
                Assert.True(shell.HasDocuments);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task ConnectionStatusCountersViewModel_ListsTenRows_AndResetClearsTheEngine()
        {
            await using ModSimEngine engine = new();
            engine.RecordInvalidCrc("COM6");

            using ConnectionStatusCountersViewModel viewModel = new(engine);
            Assert.Equal(10, viewModel.Channels.Count);
            Assert.Equal("modbus/TCP:", viewModel.Channels[0].Label);
            for (int i = 1; i <= 9; i++)
                Assert.Equal($"COMM {i}:", viewModel.Channels[i].Label);

            Assert.Equal(1, viewModel.Channels[6].InvalidCrcs);
            Assert.Equal(0, viewModel.Channels[0].InvalidCrcs);

            viewModel.ResetCountersCommand.Execute(null);
            Assert.All(viewModel.Channels, row =>
            {
                Assert.Equal(0, row.ValidMessages);
                Assert.Equal(0, row.InvalidCrcs);
            });
            Assert.Equal(0, engine.TotalInvalidCrcs);
        }
    }
}
