using Microsoft.Extensions.DependencyInjection;

namespace Transport.Modbus.Server.Tests
{

    public class ModbusServerServiceCollectionExtensionsTests
    {
        [Fact]
        public void AddModbusServer_RegistersDataStoreAsSingleton()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusServer();
            ServiceProvider provider = services.BuildServiceProvider();

            DataStore store1 = provider.GetRequiredService<DataStore>();
            DataStore store2 = provider.GetRequiredService<DataStore>();

            Assert.NotNull(store1);
            Assert.Same(store1, store2);
        }

        [Fact]
        public void AddModbusTcpServer_RegistersAllServices()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusTcpServer(options =>
            {
                options.Port = 5020;
                options.UnitId = 2;
            });
            ServiceProvider provider = services.BuildServiceProvider();

            DataStore dataStore = provider.GetRequiredService<DataStore>();
            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(dataStore);
            Assert.NotNull(server);
            Assert.IsType<ModbusTcpServer>(server);
            Assert.Same(dataStore, server.DataStore);
            Assert.False(server.IsRunning);
        }

        [Fact]
        public void AddModbusTcpServer_WithoutConfiguration_UsesDefaults()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusTcpServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(server);
            Assert.IsType<ModbusTcpServer>(server);
        }

        [Fact]
        public void AddModbusRtuServer_RegistersAllServices()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusRtuServer(options =>
            {
                options.PortName = "COM2";
                options.BaudRate = 19200;
                options.UnitId = 5;
            });
            ServiceProvider provider = services.BuildServiceProvider();

            DataStore dataStore = provider.GetRequiredService<DataStore>();
            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(dataStore);
            Assert.NotNull(server);
            Assert.IsType<ModbusRtuServer>(server);
            Assert.Same(dataStore, server.DataStore);
            Assert.False(server.IsRunning);
        }

        [Fact]
        public void AddModbusRtuServer_WithoutConfiguration_UsesDefaults()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusRtuServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(server);
            Assert.IsType<ModbusRtuServer>(server);
        }

        [Fact]
        public void AddModbusServer_MultipleCalls_DataStoreStillSingleton()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusServer();
            services.AddModbusServer();
            services.AddModbusTcpServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IEnumerable<DataStore> stores = provider.GetServices<DataStore>();

            Assert.Single(stores);
        }

        [Fact]
        public void AddModbusTcpServer_DataStoreSharedBetweenRegistrations()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusTcpServer();
            services.AddModbusRtuServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IModbusServer[] servers = provider.GetServices<IModbusServer>().ToArray();

            Assert.Single(servers);
            Assert.IsType<ModbusTcpServer>(servers[0]);

            DataStore store = provider.GetRequiredService<DataStore>();
            Assert.Same(store, servers[0].DataStore);
        }

        [Fact]
        public void AddModbusRtuServerThenTcpServer_LaterWinsByOrder()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusRtuServer();
            services.AddModbusTcpServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.IsType<ModbusRtuServer>(server);
        }

        [Fact]
        public void AddModbusAsciiServer_RegistersAllServices()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusAsciiServer(options =>
            {
                options.PortName = "COM3";
                options.BaudRate = 19200;
                options.DataBits = 7;
                options.Parity = System.IO.Ports.Parity.Even;
                options.UnitId = 3;
            });
            ServiceProvider provider = services.BuildServiceProvider();

            DataStore dataStore = provider.GetRequiredService<DataStore>();
            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(dataStore);
            Assert.NotNull(server);
            Assert.IsType<ModbusAsciiServer>(server);
            Assert.Same(dataStore, server.DataStore);
            Assert.False(server.IsRunning);
        }

        [Fact]
        public void AddModbusAsciiServer_WithoutConfiguration_UsesDefaults()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddModbusAsciiServer();
            ServiceProvider provider = services.BuildServiceProvider();

            IModbusServer server = provider.GetRequiredService<IModbusServer>();

            Assert.NotNull(server);
            Assert.IsType<ModbusAsciiServer>(server);
        }
    }
}
