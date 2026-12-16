using Microsoft.Extensions.DependencyInjection;
using Transport.Configuration;

namespace Transport.Core.Tests
{

    public class TransportFactoryTests
    {
        private readonly TransportFactory _factory;

        public TransportFactoryTests()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            ServiceProvider provider = services.BuildServiceProvider();
            _factory = new TransportFactory(provider);
        }

        [Fact]
        public void Create_WithTcpScheme_ShouldCreateTcpTransport()
        {
            ITransport transport = _factory.Create("tcp://192.168.1.100:502");

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithUdpScheme_ShouldCreateUdpTransport()
        {
            ITransport transport = _factory.Create("udp://192.168.1.100:502");

            Assert.IsType<UdpTransport>(transport);
            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithComScheme_ShouldCreateComTransport()
        {
            ITransport transport = _factory.Create("com://COM3");

            Assert.IsType<ComTransport>(transport);
        }

        [Fact]
        public void Create_WithHostPortOnly_ShouldCreateTcpTransport()
        {
            ITransport transport = _factory.Create("192.168.1.100:502");

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithHostOnly_ShouldUseDefaultPort()
        {
            ITransport transport = _factory.Create("192.168.1.100");

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithIPv6Address_ShouldParse()
        {
            ITransport transport = _factory.Create("tcp://[::1]:502");

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("::1:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithIPv6AddressNoPort_ShouldUseDefaultPort()
        {
            ITransport transport = _factory.Create("tcp://[::1]");

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("::1:502", transport.ConnectionToken);
        }

        [Fact]
        public void Create_WithInvalidPort_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => _factory.Create("tcp://192.168.1.100:99999"));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
        }

        [Fact]
        public void Create_WithNegativePort_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => _factory.Create("tcp://192.168.1.100:-1"));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
        }

        [Fact]
        public void Create_WithEmptyHost_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => _factory.Create("tcp://:502"));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
        }

        [Fact]
        public void Create_WithUnsupportedScheme_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => _factory.Create("http://192.168.1.100:502"));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
        }

        [Fact]
        public void Create_WithEmptyConnectionKey_ShouldThrow()
        {
            Assert.Throws<ArgumentException>(() => _factory.Create(""));
        }

        [Fact]
        public void Create_WithWhitespaceConnectionKey_ShouldThrow()
        {
            Assert.Throws<ArgumentException>(() => _factory.Create("   "));
        }

        [Fact]
        public void Create_WithComEmptyPort_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => _factory.Create("com://"));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
        }

        [Fact]
        public void CreateTcpTransport_ShouldCreateWithDefaults()
        {
            TcpTransportOptions options = new TcpTransportOptions { Host = "10.0.0.1", Port = 1502 };
            ITransport transport = _factory.CreateTcpTransport(options);

            Assert.IsType<TcpTransport>(transport);
            Assert.Equal("10.0.0.1:1502", transport.ConnectionToken);
        }

        [Fact]
        public void CreateUdpTransport_ShouldCreateWithDefaults()
        {
            UdpTransportOptions options = new UdpTransportOptions { Host = "10.0.0.1", Port = 1502 };
            ITransport transport = _factory.CreateUdpTransport(options);

            Assert.IsType<UdpTransport>(transport);
            Assert.Equal("10.0.0.1:1502", transport.ConnectionToken);
        }

        [Fact]
        public void CreateComTransport_ShouldCreateWithDefaults()
        {
            ComTransportOptions options = new ComTransportOptions { PortName = "COM5" };
            ITransport transport = _factory.CreateComTransport(options);

            Assert.IsType<ComTransport>(transport);
        }
    }
}
