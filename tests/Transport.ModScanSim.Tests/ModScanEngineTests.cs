using ModCommon.Models;
using ModCommon.Services;
using Transport;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Poll-engine tests driving <see cref="ModScanEngine"/> through a fake transport,
    ///     covering poll counting, valid-response counting, counter reset, interval clamping
    ///     and single-point writes (coil FC05 / holding register FC06).
    /// </summary>
    public class ModScanEngineTests
    {
        private sealed class FakeTransport : ITransport
        {
            public Func<byte[], byte[]> Responder { get; set; } = _ => [];
            public int SendCount { get; private set; }
            public bool IsConnected { get; private set; }
            public string ConnectionToken => "fake";

            public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
            public Task DisconnectAsync(CancellationToken ct = default) { IsConnected = false; return Task.CompletedTask; }

            // 机械平移：旧 SendReceiveAsync(byte[]) = SendCount++ + Responder(data) 整帧返回。
            // 引擎迁移为 SendAsync + ReceiveAsync(Memory) 池化对后，请求在 SendAsync 捕获，
            // Responder 在 ReceiveAsync(Memory) 求值 —— 调用次数/内容/计数语义逐项不变。
            private byte[]? _lastRequest;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                SendCount++;
                _lastRequest = data;
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] response = Responder(_lastRequest ?? Array.Empty<byte>());
                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return ValueTask.FromResult(count);
            }

            public ValueTask DisposeAsync() { IsConnected = false; return ValueTask.CompletedTask; }
        }

        private sealed class FakeCodec : IProtocolCodec
        {
            public string ProtocolName => "fake";

            public byte[] Encode(ProtocolRequest request)
            {
                // FC | Slave | StartAddr(hi,lo) | WriteData — enough to assert writes.
                List<byte> list = new List<byte>
                {
                    request.FunctionCode,
                    request.SlaveAddress,
                    (byte)((request.StartAddress >> 8) & 0xFF),
                    (byte)(request.StartAddress & 0xFF),
                };
                if (request.WriteData is not null) list.AddRange(request.WriteData);
                return list.ToArray();
            }

            public ProtocolResponse Decode(byte[] response)
            {
                // Treat an empty response as an error, non-empty as data.
                return response.Length == 0
                    ? new ProtocolResponse { IsSuccess = false, ErrorCode = 0x02 }
                    : new ProtocolResponse { IsSuccess = true, Data = response };
            }

            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) => FrameCheckResult.Complete;
        }

        private static (ModScanEngine engine, FakeTransport transport) Create(byte[] respondWith)
        {
            FakeTransport transport = new FakeTransport { Responder = _ => respondWith };
            ModScanEngine engine = new ModScanEngine(
                transportFactory: _ => (transport, new FakeCodec()));
            return (engine, transport);
        }

        private static PollDefinition Poll(int intervalMs = 60) => new()
        {
            StartAddress = 0,
            Length = 10,
            DeviceId = 1,
            PointType = PointType.HoldingRegister,
            IntervalMs = intervalMs,
        };

        [Fact]
        public async Task PollOnce_LogsTxAndRxFramesForShowTraffic()
        {
            byte[] response = [0x03, 0x04, 0x00, 0x01];
            (ModScanEngine? engine, FakeTransport _) = Create(response);
            await engine.ConnectAsync(new ModScanConnectionConfig());

            List<TrafficEventArgs> frames = [];
            engine.FrameLogged += (_, e) => frames.Add(e);

            Assert.True(await engine.PollOnceAsync(Poll()));

            Assert.Equal(2, frames.Count);
            Assert.True(frames[0].IsTransmit);
            Assert.False(frames[1].IsTransmit);
            Assert.Equal(4, frames[0].Frame.Length);           // FC | slave | addr hi | addr lo
            Assert.Equal(response, frames[1].Frame);           // the received frame verbatim

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task PollOnce_CountsPollAndValidResponse()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([0x03, 0x04, 0x00, 0x01]);
            await engine.ConnectAsync(new ModScanConnectionConfig());

            Assert.True(await engine.PollOnceAsync(Poll()));
            Assert.Equal(1, engine.PollCount);
            Assert.Equal(1, engine.ValidResponses);
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task PollOnce_ErrorResponse_CountsPollOnly()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([]); // empty → FakeCodec reports error
            await engine.ConnectAsync(new ModScanConnectionConfig());

            Assert.False(await engine.PollOnceAsync(Poll()));
            Assert.Equal(1, engine.PollCount);
            Assert.Equal(0, engine.ValidResponses);
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task ResetCounters_ZeroesPollsAndResponses()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([0x03, 0x04, 0x00, 0x01]);
            await engine.ConnectAsync(new ModScanConnectionConfig());

            await engine.PollOnceAsync(Poll());
            await engine.PollOnceAsync(Poll());
            engine.ResetCounters();

            Assert.Equal(0, engine.PollCount);
            Assert.Equal(0, engine.ValidResponses);
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task StartPolling_RunsUntilStopped_AndPollsRecur()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([0x03, 0x04, 0x00, 0x01]);
            await engine.ConnectAsync(new ModScanConnectionConfig());

            engine.StartPolling(Poll(intervalMs: 50));
            Assert.True(engine.IsPolling);

            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (engine.PollCount < 3 && DateTime.UtcNow < deadline)
                await Task.Delay(20);

            engine.StopPolling();
            Assert.False(engine.IsPolling);
            Assert.True(engine.PollCount >= 3, $"expected >=3 polls, got {engine.PollCount}");
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task WriteSingleCoil_SendsFC05_WithOnOffPattern()
        {
            byte[]? captured = null;
            FakeTransport transport = new FakeTransport { Responder = req => { captured = req; return [0x05, 0x00, 0x00, 0xFF, 0x00]; } };
            ModScanEngine engine = new ModScanEngine(transportFactory: _ => (transport, new FakeCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig());

            await engine.WriteSingleCoilAsync(1, 5, true);
            Assert.NotNull(captured);
            Assert.Equal(0x05, captured![0]);        // FC 05
            Assert.Equal(1, captured[1]);            // slave id
            Assert.Equal(0, captured[2]);            // address hi
            Assert.Equal(5, captured[3]);            // address lo
            Assert.Equal(0xFF, captured[4]);         // coil ON = 0xFF00
            Assert.Equal(0x00, captured[5]);

            await engine.WriteSingleRegisterAsync(1, 7, 0x1234);
            Assert.Equal(0x06, captured[0]);         // FC 06
            Assert.Equal(7, captured[3]);            // address lo
            Assert.Equal(0x12, captured[4]);         // value hi
            Assert.Equal(0x34, captured[5]);         // value lo
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task TxRxCounters_IncrementPerFrame_AndReset()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([0x03, 0x04, 0x00, 0x01]);
            await engine.ConnectAsync(new ModScanConnectionConfig());

            await engine.PollOnceAsync(Poll());
            await engine.PollOnceAsync(Poll());
            await engine.WriteSingleRegisterAsync(1, 0, 5);

            Assert.Equal(3, engine.TxCount); // 2 polls + 1 write
            Assert.Equal(3, engine.RxCount);

            engine.ResetCounters();
            Assert.Equal(0, engine.TxCount);
            Assert.Equal(0, engine.RxCount);
            Assert.Equal(0, engine.PollCount);
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task PollOnce_WithoutConnect_Throws()
        {
            (ModScanEngine? engine, FakeTransport _) = Create([0x03, 0x04]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.PollOnceAsync(Poll()));
            await engine.DisposeAsync();
        }
    }
}
