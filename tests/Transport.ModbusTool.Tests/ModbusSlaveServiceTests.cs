using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModbusTool.Shared.Models;
using ModbusTool.Shared.Services;
using Transport.Modbus.Server;

namespace Transport.ModbusTool.Tests
{

    public class ModbusSlaveServiceTests : IAsyncLifetime
    {
        private readonly ModbusSlaveService _slave;
        private int _port;

        public ModbusSlaveServiceTests()
        {
            ILoggerFactory loggerFactory = NullLoggerFactory.Instance;
            _slave = new ModbusSlaveService(loggerFactory, NullLogger<ModbusSlaveService>.Instance);
            _port = GetFreePort();
        }

        public async Task InitializeAsync()
        {
            await _slave.StartTcpAsync(_port);
        }

        public async Task DisposeAsync()
        {
            await _slave.DisposeAsync();
        }

        [Fact]
        public void IsRunning_AfterStart_ReturnsTrue()
        {
            Assert.True(_slave.IsRunning);
        }

        [Fact]
        public void DataStore_IsAccessible()
        {
            Assert.NotNull(_slave.DataStore);
        }

        [Fact]
        public async Task StopAsync_StopsServer()
        {
            await _slave.StopAsync();
            Assert.False(_slave.IsRunning);
        }

        [Fact]
        public async Task DataStore_WriteAndRead_WorksCorrectly()
        {
            _slave.DataStore.WriteHoldingRegisters(0, [100, 200, 300]);
            ushort[] values = _slave.DataStore.ReadHoldingRegisters(0, 3);

            Assert.Equal((ushort)100, values[0]);
            Assert.Equal((ushort)200, values[1]);
            Assert.Equal((ushort)300, values[2]);
        }

        [Fact]
        public void ConnectedClients_InitiallyZero()
        {
            Assert.Equal(0, _slave.ConnectedClients);
        }

        [Fact]
        public void TotalRequests_InitiallyZero()
        {
            Assert.Equal(0, _slave.TotalRequests);
        }

        private static int GetFreePort()
        {
            using TcpListener listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
