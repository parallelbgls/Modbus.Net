using Microsoft.Extensions.Logging.Abstractions;

namespace Transport.Core.Tests
{

    public class UdpTransportTests
    {
        [Fact]
        public void Constructor_ShouldSetOptions()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "192.168.1.100",
                Port = 502
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;

            UdpTransport transport = new UdpTransport(options, logger);

            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
            Assert.False(transport.IsConnected);
        }

        [Fact]
        public async Task ConnectAsync_ShouldSetIsConnected()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1502
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await transport.ConnectAsync();

            Assert.True(transport.IsConnected);

            await transport.DisposeAsync();
        }

        [Fact]
        public async Task DisconnectAsync_ShouldClearIsConnected()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1503
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await transport.ConnectAsync();
            Assert.True(transport.IsConnected);

            await transport.DisconnectAsync();
            Assert.False(transport.IsConnected);

            await transport.DisposeAsync();
        }

        [Fact]
        public async Task DisposeAsync_ShouldClearIsConnected()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1504
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await transport.ConnectAsync();
            await transport.DisposeAsync();

            Assert.False(transport.IsConnected);
        }

        [Fact]
        public async Task SendReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1505
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendReceiveAsync(new byte[] { 0x01 }, new byte[16]).AsTask());
        }

        [Fact]
        public async Task SendAsync_WhenNotConnected_ShouldThrow()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1506
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendAsync(new byte[] { 0x01 }));
        }

        [Fact]
        public async Task ReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            UdpTransportOptions options = new UdpTransportOptions
            {
                Host = "127.0.0.1",
                Port = 1507
            };
            NullLogger<UdpTransport> logger = NullLogger<UdpTransport>.Instance;
            UdpTransport transport = new UdpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.ReceiveAsync(new byte[16]).AsTask());
        }

        [Fact]
        public void UdpTransportOptions_ShouldHaveDefaults()
        {
            UdpTransportOptions options = new UdpTransportOptions();

            Assert.Equal("127.0.0.1", options.Host);
            Assert.Equal(502, options.Port);
            Assert.Equal(0, options.LocalPort);
            Assert.Equal(3000, options.ReadTimeoutMs);
            Assert.Equal(3000, options.WriteTimeoutMs);
        }
    }
}
