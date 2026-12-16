using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Transport.Tests;

namespace Transport.Core.Tests
{
    /// <summary>
    ///     ITransport Span/Memory expand（接口扩展，零破坏）。
    ///     DIM 桥接测试必须经接口引用调用（默认接口成员对具体类引用不可见——C# DIM 语义），
    ///     TcpTransport 原生路径直接测具体类。
    /// </summary>
    public class TransportSpanApiTests
    {
        // ========== DIM 桥接（MockTransport 不实现新成员，走接口默认实现） ==========

        [Fact]
        public async Task SendAsync_Span_Bridge_CapturesBytes()
        {
            MockTransport mock = new();
            ITransport transport = mock;

            byte[] payload = [1, 2, 3];
            await transport.SendAsync(payload.AsSpan());

            Assert.Equal(payload, mock.GetSentData()[0]);
        }

        [Fact]
        public async Task ReceiveAsync_Memory_Bridge_FillsCallerBuffer_ReturnsCount()
        {
            MockTransport mock = new();
            mock.EnqueueResponse([9, 8, 7]);
            ITransport transport = mock;

            byte[] buffer = new byte[8];
            int count = await transport.ReceiveAsync(buffer);

            Assert.Equal(3, count);
            Assert.Equal([9, 8, 7], buffer[..3]);
            Assert.Equal(0, buffer[3]); // 尾部未被触碰
        }

        [Fact]
        public async Task ReceiveAsync_Memory_Bridge_SmallBuffer_Truncates()
        {
            MockTransport mock = new();
            mock.EnqueueResponse([1, 2, 3, 4, 5]);
            ITransport transport = mock;

            byte[] buffer = new byte[3];
            int count = await transport.ReceiveAsync(buffer);

            Assert.Equal(3, count); // 截断语义：返回写入数 = 缓冲长度
            Assert.Equal([1, 2, 3], buffer);
        }

        [Fact]
        public async Task SendReceiveAsync_Memory_Bridge_RoundTrips()
        {
            MockTransport mock = new();
            mock.EnqueueResponse([0xAA, 0xBB]);
            ITransport transport = mock;

            byte[] request = [0x01, 0x02];
            byte[] buffer = new byte[16];
            int count = await transport.SendReceiveAsync(request, buffer);

            Assert.Equal(2, count);
            Assert.Equal([0xAA, 0xBB], buffer[..2]);
            Assert.Equal(request, mock.GetSentData()[0]);
        }

        // ========== TcpTransport 原生路径（非桥接） ==========

        [Fact]
        public async Task SendAsync_Span_Native_ServerReceivesBytes()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                await using TcpTransport transport = await ConnectAsync(port);

                Task<byte[]> serverRead = ReadFromServerAsync(listener);
                byte[] payload = [0x10, 0x20, 0x30, 0x40];
                await transport.SendAsync(payload.AsSpan());
                byte[] received = await serverRead;

                Assert.Equal(payload, received);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task ReceiveAsync_Memory_Native_FillsFromServer()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                await using TcpTransport transport = await ConnectAsync(port);

                Task serverWrite = WriteFromServerAsync(listener, [0xDE, 0xAD, 0xBE, 0xEF]);
                byte[] buffer = new byte[32];
                int count = await transport.ReceiveAsync(buffer);
                await serverWrite;

                Assert.Equal(4, count);
                Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], buffer[..4]);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task SendReceiveAsync_Memory_Native_EchoRoundTrip()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                await using TcpTransport transport = await ConnectAsync(port);

                Task echo = EchoServerAsync(listener);
                byte[] request = [0x01, 0x02, 0x03];
                byte[] buffer = new byte[64];
                int count = await transport.SendReceiveAsync(request, buffer);
                await transport.DisposeAsync();
                await echo;

                Assert.Equal(3, count);
                Assert.Equal(request, buffer[..3]);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task SendReceiveAsync_Memory_Native_SmallBuffer_TruncatesToBufferLength()
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                await using TcpTransport transport = await ConnectAsync(port);

                Task echo = EchoServerAsync(listener);
                byte[] request = [1, 2, 3, 4, 5, 6, 7, 8];
                byte[] buffer = new byte[4];
                int count = await transport.SendReceiveAsync(request, buffer);
                await transport.DisposeAsync();
                await echo;

                Assert.Equal(4, count); // 缓冲满即停，返回写入数
                Assert.Equal([1, 2, 3, 4], buffer);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task SendAsync_Span_Native_AfterDispose_Throws()
        {
            TcpTransport transport = new(new TcpTransportOptions(), NullLogger<TcpTransport>.Instance);
            await transport.DisposeAsync();

            byte[] payload = [1];
            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => transport.SendAsync(payload.AsSpan()).AsTask());
        }

        [Fact]
        public async Task SendReceiveAsync_Memory_NativeStillWorks()
        {
            // byte[] 重载已删（expand 期并存契约收口）→ 锚点迁到幸存 Memory 重载，断言语义不变
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                await using TcpTransport transport = await ConnectAsync(port);

                Task echo = EchoServerAsync(listener);
                byte[] responseBuffer = new byte[16];
                int count = await transport.SendReceiveAsync(new byte[] { 0x42 }, responseBuffer);
                await transport.DisposeAsync();
                await echo;

                Assert.Equal([0x42], responseBuffer.AsSpan(0, count).ToArray());
            }
            finally
            {
                listener.Stop();
            }
        }

        // ========== 辅助 ==========

        private static async Task<TcpTransport> ConnectAsync(int port)
        {
            TcpTransport transport = new(
                new TcpTransportOptions { Host = "127.0.0.1", Port = port },
                NullLogger<TcpTransport>.Instance);
            await transport.ConnectAsync();
            return transport;
        }

        private static async Task<byte[]> ReadFromServerAsync(TcpListener listener)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            NetworkStream stream = client.GetStream();
            byte[] buffer = new byte[1024];
            int n = await stream.ReadAsync(buffer);
            return buffer[..n];
        }

        private static async Task WriteFromServerAsync(TcpListener listener, byte[] data)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            NetworkStream stream = client.GetStream();
            await stream.WriteAsync(data);
            await stream.FlushAsync();
        }

        private static async Task EchoServerAsync(TcpListener listener)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            NetworkStream stream = client.GetStream();
            byte[] buffer = new byte[4096];
            try
            {
                int n = await stream.ReadAsync(buffer);
                if (n > 0)
                {
                    await stream.WriteAsync(buffer.AsMemory(0, n));
                    await stream.FlushAsync();
                }
            }
            catch (IOException)
            {
                // 客户端 Dispose 后连接被重置——echo 完成即预期
            }
        }
    }
}
