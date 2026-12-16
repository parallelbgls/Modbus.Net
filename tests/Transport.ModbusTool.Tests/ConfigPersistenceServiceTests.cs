using ModbusTool.Shared.Models;
using ModbusTool.Shared.Services;

namespace Transport.ModbusTool.Tests
{

    public class ConfigPersistenceServiceTests : IDisposable
    {
        private readonly string _tempDir;

        public ConfigPersistenceServiceTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"modbus_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        [Fact]
        public async Task SaveAndLoad_MasterConfig_Roundtrip()
        {
            MasterConfig config = new()
            {
                Connection = new ConnectionConfig
                {
                    Mode = CommunicationMode.Tcp,
                    Host = "192.168.1.100",
                    Port = 5020,
                    SlaveId = 2
                },
                Documents =
                [
                    new DocumentConfig
                    {
                        SlaveId = 1,
                        PointType = PointType.HoldingRegister,
                        StartAddress = 100,
                        Length = 10
                    },
                    new DocumentConfig
                    {
                        SlaveId = 1,
                        PointType = PointType.CoilStatus,
                        StartAddress = 0,
                        Length = 16
                    }
                ]
            };

            await ConfigPersistenceService.SaveMasterConfigAsync(config, _tempDir);
            MasterConfig? loaded = await ConfigPersistenceService.LoadMasterConfigAsync(_tempDir);

            Assert.NotNull(loaded);
            Assert.Equal(CommunicationMode.Tcp, loaded!.Connection.Mode);
            Assert.Equal("192.168.1.100", loaded.Connection.Host);
            Assert.Equal(5020, loaded.Connection.Port);
            Assert.Equal(2, loaded.Documents.Count);
            Assert.Equal(PointType.HoldingRegister, loaded.Documents[0].PointType);
            Assert.Equal(100, loaded.Documents[0].StartAddress);
        }

        [Fact]
        public async Task SaveAndLoad_SlaveConfig_Roundtrip()
        {
            SlaveConfig config = new()
            {
                ServerPort = 5020,
                ServerMode = "TCP",
                UnitId = 3,
                Registers =
                [
                    new RegisterConfig
                    {
                        Address = 0,
                        PointType = PointType.HoldingRegister,
                        Value = 100
                    },
                    new RegisterConfig
                    {
                        Address = 1,
                        PointType = PointType.HoldingRegister,
                        Value = 200
                    }
                ]
            };

            await ConfigPersistenceService.SaveSlaveConfigAsync(config, _tempDir);
            SlaveConfig? loaded = await ConfigPersistenceService.LoadSlaveConfigAsync(_tempDir);

            Assert.NotNull(loaded);
            Assert.Equal(5020, loaded!.ServerPort);
            Assert.Equal("TCP", loaded.ServerMode);
            Assert.Equal(3, loaded.UnitId);
            Assert.Equal(2, loaded.Registers.Count);
            Assert.Equal((ushort)100, loaded.Registers[0].Value);
        }

        [Fact]
        public async Task LoadMasterConfig_FileNotFound_ReturnsNull()
        {
            MasterConfig? result = await ConfigPersistenceService.LoadMasterConfigAsync(_tempDir);
            Assert.Null(result);
        }

        [Fact]
        public async Task LoadSlaveConfig_FileNotFound_ReturnsNull()
        {
            SlaveConfig? result = await ConfigPersistenceService.LoadSlaveConfigAsync(_tempDir);
            Assert.Null(result);
        }
    }
}
