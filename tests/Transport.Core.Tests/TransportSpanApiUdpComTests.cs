using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;

namespace Transport.Core.Tests
{
    /// <summary>
    ///     UdpTransport / ComTransport 原生 Span/Memory 路径
    ///     （此前仅 TcpTransport 实现；此处把剩余两个补齐到同构）。
    ///     UDP loopback 用 UdpClient 对打；COM 用 VirtualSerialPortPair 全双工。
    /// </summary>
    public class TransportSpanApiUdpComTests
    {
        // ============================ UDP ============================

        private static async Task<(UdpTransport Client, UdpClient Peer)> CreateUdpPairAsync()
        {
            UdpClient peer = new(new IPEndPoint(IPAddress.Loopback, 0));
            int peerPort = ((IPEndPoint)peer.Client.LocalEndPoint!).Port;

            UdpTransport client = new(
                new UdpTransportOptions { Host = "127.0.0.1", Port = peerPort, ReadTimeoutMs = 2000, WriteTimeoutMs = 2000 },
                NullLogger<UdpTransport>.Instance);
            await client.ConnectAsync();
            return (client, peer);
        }

        [Fact]
        public async Task Udp_SendAsync_Span_Native_PeerReceivesBytes()
        {
            (UdpTransport client, UdpClient peer) = await CreateUdpPairAsync();
            await using (client)
            using (peer)
            {
                byte[] payload = [0x11, 0x22, 0x33];
                await client.SendAsync(payload.AsSpan());

                UdpReceiveResult result = await peer.ReceiveAsync();
                Assert.Equal(payload, result.Buffer);
            }
        }

        [Fact]
        public async Task Udp_ReceiveAsync_Memory_Native_FillsCallerBuffer()
        {
            (UdpTransport client, UdpClient peer) = await CreateUdpPairAsync();
            await using (client)
            using (peer)
            {
                // UdpTransport.ConnectAsync 内部 _client.Connect(peerEp)，client 的
                // local 端点由系统分配且不可见——用探测包让 peer 学到它，再回发。
                await client.SendAsync(new byte[] { 0x00 }.AsSpan());
                UdpReceiveResult probe = await peer.ReceiveAsync(); // learns client endpoint

                byte[] datagram = [0xAA, 0xBB, 0xCC, 0xDD];
                await peer.SendAsync(datagram, datagram.Length, probe.RemoteEndPoint);

                byte[] buffer = new byte[64];
                int count = await client.ReceiveAsync(buffer);

                Assert.Equal(4, count);
                Assert.Equal(datagram, buffer[..4]);
                Assert.Equal(0, buffer[4]); // 尾部未触碰
            }
        }

        [Fact]
        public async Task Udp_SendReceiveAsync_Memory_Native_RoundTrips()
        {
            (UdpTransport client, UdpClient peer) = await CreateUdpPairAsync();
            await using (client)
            using (peer)
            {
                Task echo = Task.Run(async () =>
                {
                    UdpReceiveResult req = await peer.ReceiveAsync();
                    await peer.SendAsync(req.Buffer, req.Buffer.Length, req.RemoteEndPoint);
                });

                byte[] request = [0x01, 0x02, 0x03];
                byte[] buffer = new byte[32];
                int count = await client.SendReceiveAsync(request, buffer);
                await echo;

                Assert.Equal(3, count);
                Assert.Equal(request, buffer[..3]);
            }
        }

        [Fact]
        public async Task Udp_SendAsync_Span_AfterDispose_Throws()
        {
            UdpTransport transport = new(new UdpTransportOptions(), NullLogger<UdpTransport>.Instance);
            await transport.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => transport.SendAsync(new byte[] { 1 }.AsSpan()).AsTask());
        }

        // ============================ COM ============================

        [Fact]
        public async Task Com_SendAsync_Span_Native_PeerReceivesBytes()
        {
            using VirtualSerialPortPair pair = new(readTimeoutMs: 1000);
            pair.Open();
            await using ComTransport a = new(pair.PortA);
            await using ComTransport b = new(pair.PortB);
            await a.ConnectAsync();
            await b.ConnectAsync();

            byte[] payload = [0x68, 0x04, 0x07, 0x00, 0x16];
            await a.SendAsync(payload.AsSpan());

            byte[] buffer = new byte[32];
            int count = await b.ReceiveAsync(buffer);

            Assert.Equal(payload.Length, count);
            Assert.Equal(payload, buffer[..count]);
        }

        [Fact]
        public async Task Com_SendReceiveAsync_Memory_Native_RoundTrips()
        {
            using VirtualSerialPortPair pair = new(readTimeoutMs: 1000);
            pair.Open();
            await using ComTransport a = new(pair.PortA);
            await using ComTransport b = new(pair.PortB);
            await a.ConnectAsync();
            await b.ConnectAsync();

            Task echo = Task.Run(async () =>
            {
                byte[] buf = new byte[64];
                int n = await b.ReceiveAsync(buf);
                await b.SendAsync(buf.AsSpan(0, n));
            });

            byte[] request = [0x01, 0x03, 0x00, 0x00, 0x00, 0x0A];
            byte[] buffer = new byte[64];
            int count = await a.SendReceiveAsync(request, buffer);
            await echo;

            Assert.Equal(request.Length, count);
            Assert.Equal(request, buffer[..count]);
        }

        [Fact]
        public async Task Com_SendAsync_Span_BeforeConnect_Throws()
        {
            using VirtualSerialPortPair pair = new(readTimeoutMs: 1000);
            await using ComTransport transport = new(pair.PortA); // not opened

            await Assert.ThrowsAsync<TransportException>(
                () => transport.SendAsync(new byte[] { 1 }.AsSpan()).AsTask());
        }
    }
}
