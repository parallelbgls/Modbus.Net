using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Transport.Configuration;
using Transport.Tests;

namespace Transport.Core.Tests
{

    public class ConnectionPoolTests
    {
        private class MockTransportFactory : ITransportFactory
        {
            private readonly Queue<ITransport> _transports = new();

            public void EnqueueTransport(ITransport transport) => _transports.Enqueue(transport);

            public ITransport Create(string connectionKey)
            {
                if (_transports.Count > 0)
                {
                    return _transports.Dequeue();
                }
                throw new InvalidOperationException("No more mock transports");
            }

            public ITransport CreateTcpTransport(TcpTransportOptions options) => Create("tcp");
            public ITransport CreateUdpTransport(UdpTransportOptions options) => Create("udp");
            public ITransport CreateComTransport(ComTransportOptions options) => Create("com");
        }

        [Fact]
        public async Task AcquireAsync_ShouldCreateNewConnection()
        {
            MockTransport mockTransport = new MockTransport();
            await mockTransport.ConnectAsync();

            MockTransportFactory factory = new MockTransportFactory();
            factory.EnqueueTransport(mockTransport);

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 4 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease = await pool.AcquireAsync("test-key");

            Assert.NotNull(lease);
            Assert.NotNull(lease.Transport);
            await lease.DisposeAsync();
            await pool.DisposeAsync();
        }

        [Fact]
        public async Task AcquireAsync_WhenPoolExhausted_ShouldThrow()
        {
            MockTransportFactory factory = new MockTransportFactory();
            for (int i = 0; i < 3; i++)
            {
                MockTransport transport = new MockTransport();
                await transport.ConnectAsync();
                factory.EnqueueTransport(transport);
            }

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 2 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1 = await pool.AcquireAsync("test-key");
            IConnectionLease lease2 = await pool.AcquireAsync("test-key");

            await Assert.ThrowsAsync<TransportException>(() => pool.AcquireAsync("test-key"));

            await lease1.DisposeAsync();
            await lease2.DisposeAsync();
            await pool.DisposeAsync();
        }

        [Fact]
        public async Task AcquireAsync_AfterReturn_ShouldReuseConnection()
        {
            MockTransport mockTransport = new MockTransport();
            await mockTransport.ConnectAsync();

            MockTransportFactory factory = new MockTransportFactory();
            factory.EnqueueTransport(mockTransport);

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 4 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1 = await pool.AcquireAsync("test-key");
            ITransport transport1 = lease1.Transport;
            await lease1.DisposeAsync();

            IConnectionLease lease2 = await pool.AcquireAsync("test-key");
            ITransport transport2 = lease2.Transport;

            Assert.Same(transport1, transport2);

            await lease2.DisposeAsync();
            await pool.DisposeAsync();
        }

        [Fact]
        public async Task AcquireAsync_WithUnhealthyConnection_ShouldCreateNew()
        {
            MockTransport mockTransport1 = new MockTransport();
            await mockTransport1.ConnectAsync();

            MockTransport mockTransport2 = new MockTransport();
            await mockTransport2.ConnectAsync();

            MockTransportFactory factory = new MockTransportFactory();
            factory.EnqueueTransport(mockTransport1);
            factory.EnqueueTransport(mockTransport2);

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 4 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1 = await pool.AcquireAsync("test-key");
            lease1.IsHealthy = false;
            await lease1.DisposeAsync();

            IConnectionLease lease2 = await pool.AcquireAsync("test-key");

            Assert.NotSame(lease1.Transport, lease2.Transport);

            await lease2.DisposeAsync();
            await pool.DisposeAsync();
        }

        [Fact]
        public async Task GetStatus_ShouldReturnCorrectCounts()
        {
            MockTransportFactory factory = new MockTransportFactory();
            for (int i = 0; i < 3; i++)
            {
                MockTransport transport = new MockTransport();
                await transport.ConnectAsync();
                factory.EnqueueTransport(transport);
            }

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 4 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1 = await pool.AcquireAsync("test-key");
            IConnectionLease lease2 = await pool.AcquireAsync("test-key");
            IConnectionLease lease3 = await pool.AcquireAsync("test-key");

            ConnectionPoolStatus status1 = pool.GetStatus();
            Assert.Equal(3, status1.ActiveConnections);
            Assert.Equal(0, status1.IdleConnections);

            await lease1.DisposeAsync();
            await lease2.DisposeAsync();

            ConnectionPoolStatus status2 = pool.GetStatus();
            Assert.Equal(1, status2.ActiveConnections);
            Assert.Equal(2, status2.IdleConnections);

            await lease3.DisposeAsync();
            await pool.DisposeAsync();
        }

        [Fact]
        public async Task DisposeAsync_ShouldCleanUpAllConnections()
        {
            MockTransportFactory factory = new MockTransportFactory();
            for (int i = 0; i < 2; i++)
            {
                MockTransport transport = new MockTransport();
                await transport.ConnectAsync();
                factory.EnqueueTransport(transport);
            }

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 4 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1 = await pool.AcquireAsync("test-key");
            IConnectionLease lease2 = await pool.AcquireAsync("test-key");
            await lease1.DisposeAsync();
            await lease2.DisposeAsync();

            await pool.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => pool.AcquireAsync("test-key"));
        }

        [Fact]
        public async Task AcquireAsync_WithDifferentKeys_ShouldIsolate()
        {
            MockTransportFactory factory = new MockTransportFactory();
            for (int i = 0; i < 4; i++)
            {
                MockTransport transport = new MockTransport();
                await transport.ConnectAsync();
                factory.EnqueueTransport(transport);
            }

            IOptions<ConnectionPoolOptions> options = Options.Create(new ConnectionPoolOptions { MaxConnectionsPerKey = 2 });
            NullLogger<ConnectionPool> logger = NullLogger<ConnectionPool>.Instance;
            ConnectionPool pool = new ConnectionPool(factory, options, logger);

            IConnectionLease lease1a = await pool.AcquireAsync("key1");
            IConnectionLease lease1b = await pool.AcquireAsync("key1");
            IConnectionLease lease2a = await pool.AcquireAsync("key2");

            ConnectionPoolStatus status = pool.GetStatus();
            Assert.Equal(3, status.ActiveConnections);

            await lease1a.DisposeAsync();
            await lease1b.DisposeAsync();
            await lease2a.DisposeAsync();
            await pool.DisposeAsync();
        }
    }
}
