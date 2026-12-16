using System.IO.Ports;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport;
using Transport.Configuration;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     P5: Connection Details values are persisted (settings.json) and mapped onto the
    ///     serial transport options; the Connection ▸ Auto-Start cascade is wired end to end.
    ///     Everything here is headless — file pickers are injected delegates and the
    ///     document transport is a stub, so no real port / socket is touched.
    /// </summary>
    public class ConnectionSettingsTests
    {
        [Fact]
        public void Mapper_FallsBackToDialogDefaults_ForUnknownText()
        {
            Assert.Equal(9600, ConnectionSettingsMapper.ParseBaudRate("nonsense"));
            Assert.Equal(8, ConnectionSettingsMapper.ParseDataBits(null));
            Assert.Equal(1, ConnectionSettingsMapper.ParseStopBits("3"));
            Assert.Equal(Parity.None, ConnectionSettingsMapper.ParseParity("MARK"));
            Assert.Equal(0, ConnectionSettingsMapper.ParseDelayMs("-5"));
            Assert.Equal(SerialDtrControl.Unspecified, ConnectionSettingsMapper.ParseDtrControl("Bogus"));
            Assert.Equal(SerialRtsControl.Unspecified, ConnectionSettingsMapper.ParseRtsControl(null));
        }

        [Fact]
        public void Mapper_MapsEveryRtsModeVerbatim()
        {
            Assert.Equal(SerialRtsControl.Disable, ConnectionSettingsMapper.ParseRtsControl("Disable"));
            Assert.Equal(SerialRtsControl.Enable, ConnectionSettingsMapper.ParseRtsControl("Enable"));
            Assert.Equal(SerialRtsControl.Handshake, ConnectionSettingsMapper.ParseRtsControl("Handshake"));
            Assert.Equal(SerialRtsControl.Toggle, ConnectionSettingsMapper.ParseRtsControl("Toggle"));
            Assert.Equal(SerialRtsControl.Manual, ConnectionSettingsMapper.ParseRtsControl("Manual"));
        }

        [Fact]
        public void CascadeSelection_ImpliesTheComPort_ForSerialEntries()
        {
            Assert.True(new ConnectionSettings { ConnectUsingIndex = 2 }.IsSerial);
            Assert.Equal("COM1", new ConnectionSettings { ConnectUsingIndex = 2 }.ComPortFromCascade);
            Assert.Equal("COM32", new ConnectionSettings { ConnectUsingIndex = 33 }.ComPortFromCascade);
            Assert.False(new ConnectionSettings { ConnectUsingIndex = 1 }.IsSerial);
        }

        [Fact]
        public void ViewModel_RoundTripsEveryDialogField()
        {
            ModScanViewModel document = new();
            ConnectionSettings settings = new()
            {
                ConnectUsingIndex = 5,
                Host = "10.0.0.9",
                PortText = "1502",
                ComPort = "COM4",
                BaudRate = "19200",
                WordLength = "7",
                Parity = "EVEN",
                StopBits = "2",
                WaitForDsr = true,
                WaitForCts = true,
                DtrControl = "Enable",
                RtsControl = "Manual",
                RtsBeforeDelayText = "15",
                RtsAfterDelayText = "25",
            };

            document.ApplyConnection(settings);
            ConnectionSettings captured = document.CaptureConnection();

            Assert.Equal(5, captured.ConnectUsingIndex);
            Assert.Equal("10.0.0.9", captured.Host);
            Assert.Equal("1502", captured.PortText);
            Assert.Equal("COM4", captured.ComPort);
            Assert.Equal("19200", captured.BaudRate);
            Assert.Equal("7", captured.WordLength);
            Assert.Equal("EVEN", captured.Parity);
            Assert.Equal("2", captured.StopBits);
            Assert.True(captured.WaitForDsr);
            Assert.True(captured.WaitForCts);
            Assert.Equal("Enable", captured.DtrControl);
            Assert.Equal("Manual", captured.RtsControl);
            Assert.Equal("15", captured.RtsBeforeDelayText);
            Assert.Equal("25", captured.RtsAfterDelayText);
            Assert.False(document.UseTcp);
        }
    }

    public class AppSettingsStoreTests
    {
        [Fact]
        public void RoundTrips_LastConnectionAndAutoStartState()
        {
            string path = TempPath("settings.json");
            ModScanAppSettings settings = new()
            {
                LastConnection = new ConnectionSettings { Host = "192.168.1.9", BaudRate = "115200", RtsControl = "Manual" },
                AutoStartEnabled = true,
                AutoStartConfigFile = @"C:\cfg\auto.modscanauto",
            };

            AppSettingsStore.Save(path, settings);
            ModScanAppSettings loaded = AppSettingsStore.Load(path);

            Assert.Equal("192.168.1.9", loaded.LastConnection.Host);
            Assert.Equal("115200", loaded.LastConnection.BaudRate);
            Assert.Equal("Manual", loaded.LastConnection.RtsControl);
            Assert.True(loaded.AutoStartEnabled);
            Assert.Equal(@"C:\cfg\auto.modscanauto", loaded.AutoStartConfigFile);
        }

        [Fact]
        public void DamagedFile_YieldsDefaults_InsteadOfThrowing()
        {
            string path = TempPath("settings.json");
            File.WriteAllText(path, "{ not json");

            ModScanAppSettings loaded = AppSettingsStore.Load(path);

            Assert.False(loaded.AutoStartEnabled);
            Assert.Equal("502", loaded.LastConnection.PortText);
        }

        [Fact]
        public void NewerSchemaVersion_YieldsDefaults()
        {
            string json = "{\"version\":99,\"settings\":{\"autoStartEnabled\":true}}";
            Assert.False(AppSettingsStore.FromJson(json).AutoStartEnabled);
        }

        [Fact]
        public void MissingFile_YieldsDefaults()
        {
            ModScanAppSettings loaded = AppSettingsStore.Load(TempPath("absent.json"));
            Assert.False(loaded.AutoStartEnabled);
            Assert.Null(loaded.AutoStartConfigFile);
        }

        private static string TempPath(string name)
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-p5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, name);
        }
    }

    public class AutoStartConfigFileTests
    {
        [Fact]
        public void RoundTrips_DocumentsAndConnection()
        {
            string path = TempPath("auto.modscanauto");
            AutoStartConfig config = new()
            {
                Connection = new ConnectionSettings { ConnectUsingIndex = 3, BaudRate = "38400", DtrControl = "Handshake" },
                Documents =
                [
                    new AutoStartDocumentEntry { File = @"C:\doc\a.modscan", Left = 10, Top = 20, Width = 700, Height = 460 },
                    new AutoStartDocumentEntry { File = @"C:\doc\b.modscan", Left = 34, Top = 38, Width = 700, Height = 460 },
                ],
            };

            AutoStartConfigFile.Save(path, config);
            AutoStartConfig loaded = AutoStartConfigFile.Load(path);

            Assert.Equal(2, loaded.Documents.Count);
            Assert.Equal(@"C:\doc\b.modscan", loaded.Documents[1].File);
            Assert.Equal(34, loaded.Documents[1].Left);
            Assert.Equal(3, loaded.Connection.ConnectUsingIndex);
            Assert.Equal("38400", loaded.Connection.BaudRate);
            Assert.Equal("Handshake", loaded.Connection.DtrControl);
        }

        [Fact]
        public void MalformedJson_Throws()
        {
            Assert.Throws<InvalidDataException>(() => AutoStartConfigFile.FromJson("nope"));
        }

        [Fact]
        public void NewerVersion_Throws()
        {
            Assert.Throws<InvalidDataException>(() => AutoStartConfigFile.FromJson("{\"version\":7,\"config\":{}}"));
        }

        private static string TempPath(string name)
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-p5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, name);
        }
    }

    public class AutoStartFlowTests
    {
        [Fact]
        public async Task SaveConfig_WritesEveryUnsavedDocument_ThenTheConfigurationFile()
        {
            Harness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.NewDocumentCore();
            Assert.Equal(2, shell.Documents.Count);

            string docA = harness.PathOf("docA.modscan");
            string docB = harness.PathOf("docB.modscan");
            string configPath = harness.PathOf("auto.modscanauto");
            Queue<string> documentAnswers = new([docA, docB]);
            shell.AutoStartDocumentSaveFilePicker = _ => Task.FromResult<string?>(documentAnswers.Dequeue());
            shell.AutoStartConfigSaveFilePicker = _ => Task.FromResult<string?>(configPath);

            await shell.SaveAutoStartConfigCommand.ExecuteAsync(null);

            Assert.True(File.Exists(docA));
            Assert.True(File.Exists(docB));
            Assert.True(File.Exists(configPath));
            Assert.Equal(docA, shell.Documents[0].FilePath);
            Assert.Equal(docB, shell.Documents[1].FilePath);

            AutoStartConfig config = AutoStartConfigFile.Load(configPath);
            Assert.Equal(2, config.Documents.Count);
            Assert.Equal(docA, config.Documents[0].File);
            Assert.Equal(configPath, shell.Settings.AutoStartConfigFile);
            Assert.Contains("saved", shell.AutoStartStatus, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task SaveConfig_CancelledDocumentPicker_LeavesNoConfigurationFile()
        {
            Harness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            string configPath = harness.PathOf("auto.modscanauto");
            shell.AutoStartDocumentSaveFilePicker = _ => Task.FromResult<string?>(null);
            shell.AutoStartConfigSaveFilePicker = _ => Task.FromResult<string?>(configPath);

            await shell.SaveAutoStartConfigCommand.ExecuteAsync(null);

            Assert.False(File.Exists(configPath));
            Assert.Null(shell.Documents[0].FilePath);
            Assert.Contains("cancelled", shell.AutoStartStatus, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task RestoreNow_ClosesOpenDocuments_ReopensSavedOnes_AppliesConnectionAndConnects()
        {
            Harness harness = new();
            ModScanShellViewModel writer = harness.CreateShell();
            writer.NewDocumentCore();
            string docA = harness.PathOf("a.modscan");
            string docB = harness.PathOf("b.modscan");
            Queue<string> documentAnswers = new([docA, docB]);
            writer.AutoStartDocumentSaveFilePicker = _ => Task.FromResult<string?>(documentAnswers.Dequeue());
            string configPath = harness.PathOf("auto.modscanauto");
            writer.AutoStartConfigSaveFilePicker = _ => Task.FromResult<string?>(configPath);

            // Give the two documents distinct definitions and a slow scan rate, then
            // record the connection parameters Save Config must carry.
            writer.Documents[0].AddressText = "0001";
            writer.Documents[0].PollIntervalText = "60000";
            writer.Documents[1].AddressText = "0300";
            writer.Documents[1].PollIntervalText = "60000";
            writer.ActiveDocument!.Host = "10.1.2.3";
            writer.ActiveDocument.PortText = "1502";
            await writer.SaveAutoStartConfigCommand.ExecuteAsync(null);

            // A fresh shell (as if the app restarted) restores the same file.
            ModScanShellViewModel reader = harness.CreateShell();
            reader.NewDocumentCore(); // an unrelated document that Restore Now must close
            reader.Settings.AutoStartConfigFile = configPath;
            reader.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

            await reader.RestoreNowCommand.ExecuteAsync(null);

            Assert.Equal(2, reader.Documents.Count);
            Assert.All(reader.Documents, d => Assert.True(d.IsConnected));
            Assert.Equal("10.1.2.3", reader.Documents[0].Host);
            Assert.Equal("1502", reader.Documents[0].PortText);
            Assert.Equal(2, harness.ConnectedDocuments);
        }

        [Fact]
        public async Task Enable_StoresThePath_DisableClearsTheFlag_TryAutoStartHonoursIt()
        {
            Harness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            string configPath = harness.PathOf("auto.modscanauto");
            AutoStartConfigFile.Save(configPath, new AutoStartConfig());
            shell.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

            await shell.EnableAutoStartCommand.ExecuteAsync(null);
            Assert.True(shell.AutoStartEnabled);
            Assert.Equal(configPath, ModCommon.Services.AppSettingsStore.Load(harness.SettingsPath).AutoStartConfigFile);
            Assert.True(ModCommon.Services.AppSettingsStore.Load(harness.SettingsPath).AutoStartEnabled);

            Assert.True(await shell.TryAutoStartAsync());

            shell.DisableAutoStartCommand.Execute(null);
            Assert.False(shell.AutoStartEnabled);
            Assert.False(await shell.TryAutoStartAsync());
            Assert.False(ModCommon.Services.AppSettingsStore.Load(harness.SettingsPath).AutoStartEnabled);
        }

        [Fact]
        public void NewDocument_IsPrefilledFromThePersistedLastConnection()
        {
            Harness harness = new();
            ModCommon.Services.AppSettingsStore.Save(harness.SettingsPath, new ModScanAppSettings
            {
                LastConnection = new ConnectionSettings
                {
                    ConnectUsingIndex = 4,
                    BaudRate = "57600",
                    RtsControl = "Manual",
                    RtsBeforeDelayText = "7",
                },
            });

            ModScanShellViewModel shell = harness.CreateShell();

            Assert.Equal(4, shell.Documents[0].SelectedConnectUsing);
            Assert.Equal("COM3", shell.Documents[0].ComPort);
            Assert.Equal("57600", shell.Documents[0].BaudRate);
            Assert.Equal("Manual", shell.Documents[0].RtsControl);
            Assert.Equal("7", shell.Documents[0].RtsBeforeDelayText);
        }

        [Fact]
        public async Task RememberConnection_PersistsTheDialogValues()
        {
            Harness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.Documents[0].Host = "172.16.0.5";
            shell.Documents[0].PortText = "1502";

            shell.RememberConnection(shell.Documents[0]);

            ModScanAppSettings saved = ModCommon.Services.AppSettingsStore.Load(harness.SettingsPath);
            Assert.Equal("172.16.0.5", saved.LastConnection.Host);
            Assert.Equal("1502", saved.LastConnection.PortText);
        }

        /// <summary>Per-test temp folder + stub transport factory used by every document.</summary>
        private sealed class Harness
        {
            private readonly string _root = Path.Combine(
                Path.GetTempPath(), "modscan-p5-" + Guid.NewGuid().ToString("N"));

            public Harness()
            {
                Directory.CreateDirectory(_root);
            }

            public string SettingsPath => Path.Combine(_root, "settings.json");

            public int ConnectedDocuments { get; private set; }

            public string PathOf(string name) => Path.Combine(_root, name);

            public ModScanShellViewModel CreateShell()
            {
                ModScanShellViewModel shell = new(
                    recentFilePath: Path.Combine(_root, "recent.json"),
                    settingsPath: SettingsPath);

                shell.DocumentTransportFactory = _ =>
                {
                    ConnectedDocuments++;
                    return (new StubTransport(), new ModbusTcpMSpecCodec());
                };

                return shell;
            }
        }

        /// <summary>
        ///     Minimal transport that only supports connect/disconnect: a restored document
        ///     connects successfully, and its (slow) poll fails quietly on the empty receive.
        /// </summary>
        private sealed class StubTransport : ITransport
        {
            public string ConnectionToken => "stub";

            public bool IsConnected { get; private set; }

            public int ReceiveCapacity => 256;

            public Task ConnectAsync(CancellationToken ct = default)
            {
                IsConnected = true;
                return Task.CompletedTask;
            }

            public Task DisconnectAsync(CancellationToken ct = default)
            {
                IsConnected = false;
                return Task.CompletedTask;
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) =>
                new(0);

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
