using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Transport.Server;
using Xunit;

namespace Transport.Core.Tests.Server
{
    /// <summary>
    /// EchoTcpServer base behavior lock. Ten protocol servers were
    /// byte-for-byte identical before consolidation; this test locks the
    /// shared behavior (frame decode → store → echo) through the base class.
    /// </summary>
    public class EchoTcpServerTests
    {
        private sealed class TestCodec : IProtocolCodec
        {
            public bool DecodeSucceeds { get; set; } = true;

            public string ProtocolName => "Test";

            public byte[] Encode(ProtocolRequest request) => [];

            public ProtocolResponse Decode(byte[] data)
                => DecodeSucceeds
                    ? new ProtocolResponse { IsSuccess = true, Data = data }
                    : new ProtocolResponse { IsSuccess = false };

            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length)
                => FrameCheckResult.Complete;
        }

        private sealed class TestEchoServer : EchoTcpServer
        {
            protected override string DisplayName => "Test";

            public TestEchoServer(IProtocolCodec codec, EchoDataStore store, int port = 0)
                : base(codec, store, NullLogger<TestEchoServer>.Instance, port)
            {
            }
        }

        [Fact]
        public async Task ValidFrame_IsStoredAndEchoed()
        {
            TestCodec codec = new TestCodec();
            EchoDataStore store = new EchoDataStore();
            TestEchoServer server = new TestEchoServer(codec, store);
            await server.StartAsync();
            try
            {
                int port = GetActualPort(server);
                using TcpClient client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", port);
                NetworkStream stream = client.GetStream();

                byte[] frame = [0x01, 0x02, 0x03];
                await stream.WriteAsync(frame);

                byte[] buf = new byte[16];
                int read = await ReadWithTimeout(stream, buf, TimeSpan.FromSeconds(3));
                Assert.Equal(3, read);
                Assert.Equal(frame, buf.Take(3).ToArray());

                Assert.Equal(frame, store.Read("last"));
            }
            finally
            {
                server.Stop();
                server.Dispose();
            }
        }

        [Fact]
        public async Task DecodeFailure_IsNotEchoedNorStored()
        {
            TestCodec codec = new TestCodec { DecodeSucceeds = false };
            EchoDataStore store = new EchoDataStore();
            TestEchoServer server = new TestEchoServer(codec, store);
            await server.StartAsync();
            try
            {
                int port = GetActualPort(server);
                using TcpClient client = new TcpClient();
                client.ReceiveTimeout = 1500;
                await client.ConnectAsync("127.0.0.1", port);
                NetworkStream stream = client.GetStream();

                await stream.WriteAsync(new byte[] { 0xAA });

                byte[] buf = new byte[16];
                int read;
                try
                {
                    read = stream.Read(buf, 0, buf.Length);
                }
                catch (IOException)
                {
                    read = -1; // timeout = no echo
                }
                Assert.True(read <= 0, "failed frame must not be echoed");
                Assert.Null(store.Read("last"));
            }
            finally
            {
                server.Stop();
                server.Dispose();
            }
        }

        private static int GetActualPort(EchoTcpServer server) => server.ActualPort;

        private static async Task<int> ReadWithTimeout(NetworkStream stream, byte[] buffer, TimeSpan timeout)
        {
            Task<int> readTask = stream.ReadAsync(buffer.AsMemory()).AsTask();
            Task completed = await Task.WhenAny(readTask, Task.Delay(timeout));
            if (completed != readTask) throw new TimeoutException("no echo within timeout");
            return await readTask;
        }
    }
}
