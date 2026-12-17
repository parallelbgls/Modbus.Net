using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;

namespace Transport.Core.Tests
{

    public class TcpTransportTests
    {
        [Fact]
        public void Constructor_ShouldSetOptions()
        {
            TcpTransportOptions options = new TcpTransportOptions
            {
                Host = "192.168.1.100",
                Port = 502
            };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;

            TcpTransport transport = new TcpTransport(options, logger);

            Assert.Equal("192.168.1.100:502", transport.ConnectionToken);
            Assert.False(transport.IsConnected);
        }

        [Fact]
        public async Task ConnectAsync_ToValidServer_ShouldConnect()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = port };
                NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
                TcpTransport transport = new TcpTransport(options, logger);

                Task connectTask = transport.ConnectAsync();
                using TcpClient client = await listener.AcceptTcpClientAsync();

                await connectTask;

                Assert.True(transport.IsConnected);
                await transport.DisposeAsync();
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task ConnectAsync_WithInfiniteTimeouts_ShouldConnect()
        {
            // Timeout.Infinite (-1) 直接赋给 Socket 超时在 Linux 上抛 EINVAL（Windows 允许），
            // 传输层须跳过非正值——新建 socket 的默认就是无限等待。
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                TcpTransportOptions options = new TcpTransportOptions
                {
                    Host = "127.0.0.1",
                    Port = port,
                    ReadTimeoutMs = Timeout.Infinite,
                    WriteTimeoutMs = Timeout.Infinite,
                };
                NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
                TcpTransport transport = new TcpTransport(options, logger);

                Task connectTask = transport.ConnectAsync();
                using TcpClient client = await listener.AcceptTcpClientAsync();
                await connectTask;

                Assert.True(transport.IsConnected);
                await transport.DisposeAsync();
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task ConnectAsync_ToInvalidHost_ShouldThrow()
        {
            TcpTransportOptions options = new TcpTransportOptions
            {
                Host = "192.0.2.1",
                Port = 9999,
                ConnectTimeoutMs = 500
            };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new TcpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() => transport.ConnectAsync());
        }

        [Fact]
        public async Task DisconnectAsync_WhenConnected_ShouldDisconnect()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = port };
                NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
                TcpTransport transport = new TcpTransport(options, logger);

                Task connectTask = transport.ConnectAsync();
                using TcpClient client = await listener.AcceptTcpClientAsync();
                await connectTask;

                await transport.DisconnectAsync();

                Assert.False(transport.IsConnected);
                await transport.DisposeAsync();
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task DisconnectAsync_AfterDispose_ShouldThrow()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = port };
                NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
                TcpTransport transport = new TcpTransport(options, logger);

                Task connectTask = transport.ConnectAsync();
                using TcpClient client = await listener.AcceptTcpClientAsync();
                await connectTask;

                await transport.DisposeAsync();

                await Assert.ThrowsAsync<ObjectDisposedException>(() => transport.DisconnectAsync());
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task SendReceiveAsync_WithResponse_ShouldReturnData()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = port };
                NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
                TcpTransport transport = new TcpTransport(options, logger);

                Task connectTask = transport.ConnectAsync();
                using TcpClient serverClient = await listener.AcceptTcpClientAsync();
                await connectTask;

                NetworkStream serverStream = serverClient.GetStream();
                byte[] sendData = new byte[] { 0x01, 0x02, 0x03 };
                byte[] responseData = new byte[] { 0x04, 0x05, 0x06 };

                // byte[] 重载已删 → 幸存 Memory 重载（同原生实现路径）
                byte[] responseBuffer = new byte[64];
                ValueTask<int> sendTask = transport.SendReceiveAsync(sendData, responseBuffer);
                byte[] received = new byte[3];
                int totalRead = 0;
                while (totalRead < received.Length)
                {
                    int bytesRead = await serverStream.ReadAsync(received.AsMemory(totalRead, received.Length - totalRead));
                    if (bytesRead == 0) break;
                    totalRead += bytesRead;
                }
                await serverStream.WriteAsync(responseData);
                await serverStream.FlushAsync();

                int count = await sendTask;

                Assert.Equal(sendData, received);
                Assert.Equal(responseData, responseBuffer.AsSpan(0, count).ToArray());

                await transport.DisposeAsync();
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task SendReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new TcpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendReceiveAsync(new byte[] { 0x01 }, new byte[16]).AsTask());
        }

        [Fact]
        public async Task SendAsync_WhenNotConnected_ShouldThrow()
        {
            TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new TcpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.SendAsync(new byte[] { 0x01 }));
        }

        [Fact]
        public async Task ReceiveAsync_WhenNotConnected_ShouldThrow()
        {
            TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new TcpTransport(options, logger);

            await Assert.ThrowsAsync<TransportException>(() =>
                transport.ReceiveAsync(new byte[16]).AsTask());
        }

        [Fact]
        public async Task SendReceiveAsync_AfterDispose_ShouldThrow()
        {
            TcpTransportOptions options = new TcpTransportOptions { Host = "127.0.0.1", Port = 502 };
            NullLogger<TcpTransport> logger = NullLogger<TcpTransport>.Instance;
            TcpTransport transport = new TcpTransport(options, logger);

            await transport.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                transport.SendReceiveAsync(new byte[] { 0x01 }, new byte[16]).AsTask());
        }

        [Fact]
        public void TcpTransportOptions_ShouldHaveDefaults()
        {
            TcpTransportOptions options = new TcpTransportOptions();

            Assert.Equal("127.0.0.1", options.Host);
            Assert.Equal(502, options.Port);
            Assert.Equal(5000, options.ConnectTimeoutMs);
            Assert.Equal(3000, options.ReadTimeoutMs);
            Assert.Equal(3000, options.WriteTimeoutMs);
            Assert.True(options.KeepAlive);
        }
    }
}
