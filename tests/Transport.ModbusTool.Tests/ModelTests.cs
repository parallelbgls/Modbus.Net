using ModbusTool.Shared.Models;
using ModbusTool.Shared.Services;

namespace Transport.ModbusTool.Tests
{

    public class ModelTests
    {
        [Fact]
        public void ConnectionConfig_DefaultValues()
        {
            ConnectionConfig config = new();

            Assert.Equal(CommunicationMode.Tcp, config.Mode);
            Assert.Equal("127.0.0.1", config.Host);
            Assert.Equal(502, config.Port);
            Assert.Equal(5000, config.ConnectTimeoutMs);
            Assert.Equal(3000, config.ReadTimeoutMs);
            Assert.Equal(8, config.DataBits);
            Assert.Equal("None", config.Parity);
            Assert.Equal(1, config.StopBits);
            Assert.Equal(9600, config.BaudRate);
        }

        [Fact]
        public void MasterConfig_DefaultHasEmptyDocuments()
        {
            MasterConfig config = new();
            Assert.Empty(config.Documents);
            Assert.NotNull(config.Connection);
        }

        [Fact]
        public void SlaveConfig_DefaultValues()
        {
            SlaveConfig config = new();

            Assert.Equal(502, config.ServerPort);
            Assert.Equal("TCP", config.ServerMode);
            Assert.Equal(1, config.UnitId);
            Assert.Empty(config.Registers);
        }

        [Fact]
        public void DocumentConfig_DefaultValues()
        {
            DocumentConfig config = new();

            Assert.Equal(1, config.SlaveId);
            Assert.Equal(PointType.HoldingRegister, config.PointType);
            Assert.Equal(0, config.StartAddress);
            Assert.Equal(10, config.Length);
        }

        [Fact]
        public void MessageEventArgs_StoresAllProperties()
        {
            byte[] data = [0x01, 0x03, 0x04];
            MessageEventArgs args = new(data, MessageDirection.Sent, "FC03 Read");

            Assert.Equal(data, args.RawBytes);
            Assert.Equal(MessageDirection.Sent, args.Direction);
            Assert.Equal("FC03 Read", args.Description);
            Assert.True(args.Timestamp <= DateTimeOffset.Now);
        }

        [Fact]
        public void CommunicationMode_HasAllModes()
        {
            Assert.True(Enum.IsDefined(typeof(CommunicationMode), CommunicationMode.Tcp));
            Assert.True(Enum.IsDefined(typeof(CommunicationMode), CommunicationMode.Ascii));
            Assert.True(Enum.IsDefined(typeof(CommunicationMode), CommunicationMode.Rtu));
        }

        [Fact]
        public void SimulationConfig_DefaultValues()
        {
            SimulationConfig config = new();

            Assert.Equal(SimulationMode.Fixed, config.Mode);
            Assert.Equal(1, config.Count);
            Assert.Equal(1, config.Step);
            Assert.Equal(100, config.Amplitude);
            Assert.Equal(5000, config.PeriodMs);
            Assert.Equal(1000, config.IntervalMs);
        }
    }
}
