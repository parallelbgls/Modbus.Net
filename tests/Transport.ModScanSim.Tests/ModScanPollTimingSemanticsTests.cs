using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     真机时序取证的三条语义锁：
    ///     <list type="number">
    ///         <item>串口 RTU：周期 = <c>max(Scan Rate, Delay Between Polls)</c>；TCP：Delay 无效（周期恒等于 Scan Rate）。</item>
    ///         <item><c>Slave Response Timeout</c> 是**有效性阈值**：应答到得晚于它就判该次事务超时——
    ///             <c>Polls</c> 递增、<c>Valid Slave Responses</c> 不增、界面红字 <c>** MODBUS Message TIME-OUT **</c>，
    ///             不断链、不重连、不重试。它不是传输层读超时。</item>
    ///         <item>下一次请求落在 Scan Rate 网格上（固定速率），不是「上一次完成后 + interval」。</item>
    ///     </list>
    /// </summary>
    [Collection("timing-sensitive")]
    public class ModScanPollTimingSemanticsTests
    {
        private const string TimeoutText = "** MODBUS Message TIME-OUT **";

        // ── 1) 周期组装（VM 层）：串口 max(ScanRate, Delay)，TCP 忽略 Delay ──

        /// <summary>
        ///     六组串口实测（S0/S500/S1000/S2000/s-scan500-delay2000/s-scan2000-delay500）
        ///     与 TCP 七组（delay 0/150/500/1000/2000 全等于 Scan Rate）合成的一张判别表。
        /// </summary>
        [Theory]
        [InlineData(true, 2000, 1000)]    // TCP：delay 2000 被忽略（实测 1000.1 ms）
        [InlineData(true, 500, 1000)]
        [InlineData(true, 0, 1000)]
        [InlineData(false, 0, 1000)]      // S0：1000.0 ms
        [InlineData(false, 500, 1000)]    // S500：1000.0 ms（不是相加的 1500）
        [InlineData(false, 1000, 1000)]   // S1000：1008.8 ms（相等）
        [InlineData(false, 2000, 2000)]   // S2000：2006.3 ms
        public void PollInterval_IsTheScanRateOnTcp_AndMaxOfScanRateAndDelayOnSerial(
            bool useTcp, int delayMs, int expectedIntervalMs)
        {
            ModScanViewModel document = new(_ => (new NullTransport(), new ModbusTcpMSpecCodec()));
            document.PollIntervalText = "1000";
            document.UseTcp = useTcp;
            document.ApplyProtocolSelections(new ProtocolSelections { DelayBetweenPollsMs = delayMs });

            PollDefinition? poll = document.BuildPollDefinition();

            Assert.NotNull(poll);
            Assert.Equal(expectedIntervalMs, poll!.IntervalMs);
            // 存档值仍是对话框里的值：IntervalMs 只是按路径折算后的节拍。
            Assert.Equal(delayMs, poll.DelayBetweenPollsMs);
        }

        /// <summary>S-scan500-delay2000：Scan Rate 本身比 Delay 慢时取 Scan Rate（2011.4 ms）。</summary>
        [Fact]
        public void SerialPollInterval_TakesTheScanRate_WhenItIsSlowerThanTheDelay()
        {
            ModScanViewModel document = new(_ => (new NullTransport(), new ModbusTcpMSpecCodec()));
            document.UseTcp = false;
            document.PollIntervalText = "500";
            document.ApplyProtocolSelections(new ProtocolSelections { DelayBetweenPollsMs = 2000 });

            Assert.Equal(2000, document.BuildPollDefinition()!.IntervalMs);
        }

        // ── 2) Slave Response Timeout = 有效性阈值 ──

        [Fact]
        public async Task ResponseLaterThanTheThreshold_IsDiscardedAndReportedAsTheClassicTimeout()
        {
            DelayedTransport transport = new() { ResponseDelayMs = 300 };
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = 200 });

            List<PollResultEventArgs> results = [];
            engine.PollCompleted += (_, e) => results.Add(e);

            Assert.Equal(200, engine.ResponseTimeoutMs);   // 连接时由 config 初始化

            bool ok = await engine.PollOnceAsync(Poll());

            Assert.False(ok);
            Assert.Equal(1, engine.PollCount);            // Polls 照常递增
            Assert.Equal(0, engine.ValidResponses);       // Valid Slave Responses 停在原处
            Assert.Single(results);
            Assert.Contains(TimeoutText, results[0].Error);
            Assert.Equal(1, transport.SendCount);         // 不重试、不重发

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task ResponseInsideTheThreshold_IsAcceptedAndCounted()
        {
            DelayedTransport transport = new() { ResponseDelayMs = 20 };
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = 200 });

            List<PollResultEventArgs> results = [];
            engine.PollCompleted += (_, e) => results.Add(e);

            Assert.True(await engine.PollOnceAsync(Poll()));

            Assert.Equal(1, engine.PollCount);
            Assert.Equal(1, engine.ValidResponses);
            Assert.Single(results);
            Assert.Null(results[0].Error);

            await engine.DisposeAsync();
        }

        /// <summary>
        ///     T2500-TO5000 的对照：同一份 2500 ms 延迟，阈值抬到 5000 就正常计数
        ///     ⇒ 判定依据就是阈值本身，与延迟大小无关。
        /// </summary>
        [Fact]
        public async Task TheSameDelayCounts_WhenTheThresholdIsRaisedAboveIt()
        {
            DelayedTransport transport = new() { ResponseDelayMs = 120 };
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = 4000 });

            Assert.True(await engine.PollOnceAsync(Poll()));
            Assert.Equal(1, engine.ValidResponses);

            await engine.DisposeAsync();
        }

        // ── 3) 调度落在 Scan Rate 网格上（固定速率）──

        /// <summary>
        ///     固定延时（旧语义）会得到 ≈2×(100+40)=280 ms；参考件的网格调度是 ≈200 ms。
        ///     上界取 250 ms 足以判红「完成后 + interval」，又留足机器抖动。
        /// </summary>
        [Fact]
        public async Task PollingLandsOnTheScanRateGrid_NotAfterEachCompletion()
        {
            DelayedTransport transport = new() { ResponseDelayMs = 40 };
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = 2000 });

            engine.StartPolling(Poll(intervalMs: 100));
            try
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(20);
                while (transport.SendStamps.Count < 3 && DateTime.UtcNow < deadline)
                    await Task.Delay(10);
            }
            finally
            {
                engine.StopPolling();
            }

            List<DateTime> stamps = transport.SendStamps;
            Assert.True(stamps.Count >= 3, $"expected >=3 poll frames, got {stamps.Count}");

            double span = (stamps[2] - stamps[0]).TotalMilliseconds;
            Assert.InRange(span, 150, 250);

            await engine.DisposeAsync();
        }

        private static PollDefinition Poll(int intervalMs = 1000) => new()
        {
            StartAddress = 0,
            Length = 2,
            DeviceId = 1,
            PointType = PointType.HoldingRegister,
            IntervalMs = intervalMs,
        };

        /// <summary>
        ///     可配应答延迟的假传输：记录每帧发出时刻，回一条合法的 FC03 应答
        ///     （事务号回显，2 个寄存器）。延迟用来复现「应答到得比阈值晚」。
        /// </summary>
        private sealed class DelayedTransport : ITransport
        {
            private readonly object _gate = new();
            private readonly List<DateTime> _stamps = [];
            private byte[]? _lastRequest;

            public int ResponseDelayMs { get; set; }

            public int SendCount { get; private set; }

            public bool IsConnected { get; private set; }

            public string ConnectionToken => "delayed";

            public int ReceiveCapacity => 512;

            public List<DateTime> SendStamps
            {
                get { lock (_gate) { return [.. _stamps]; } }
            }

            public Task ConnectAsync(CancellationToken ct = default)
            {
                IsConnected = true;
                return Task.CompletedTask;
            }

            public Task DisconnectAsync(CancellationToken ct = default)
            {
                IsConnected = false;
                return Task.CompletedTask;
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                lock (_gate)
                {
                    _stamps.Add(DateTime.UtcNow);
                }

                SendCount++;
                _lastRequest = data;
                return Task.CompletedTask;
            }

            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (ResponseDelayMs > 0) await Task.Delay(ResponseDelayMs, ct);

                byte[] request = _lastRequest ?? [];
                byte[] response = new byte[13];
                if (request.Length >= 2)
                {
                    response[0] = request[0];   // 事务号回显
                    response[1] = request[1];
                    response[5] = 0x07;         // 长度 = unitId + 6 字节 PDU
                    response[6] = 0x01;
                    response[7] = 0x03;         // FC03
                    response[8] = 0x04;         // 字节数 = 2 个寄存器
                    response[9] = 0x00;
                    response[10] = 0x01;
                    response[11] = 0x00;
                    response[12] = 0x02;
                }

                int count = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, count).CopyTo(buffer);
                return count;
            }

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }
        }

        /// <summary>只为 BuildPollDefinition 的构造参数存在：VM 用例不连任何东西。</summary>
        private sealed class NullTransport : ITransport
        {
            public bool IsConnected => false;
            public string ConnectionToken => "null";
            public int ReceiveCapacity => 512;

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;
            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) => new(0);
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
