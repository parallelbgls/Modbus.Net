using ModCommon.Models;
using ModCommon.Services;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     parity §A A17 —— **应答归属**：主站每轮「发一帧 → 等一帧应答」，
    ///     上一轮迟到/超阈值的那一帧如果还留在接收流里，会在下一轮被当成下一轮的应答读走
    ///     （TCP 上就是交易号不匹配；RTU 没有交易号，读到错值）。
    ///     <para>
    ///         这三条锁分别钉住：① 陈旧帧被丢弃、本轮取到自己的帧；② 全是陈旧帧时本轮判失败、不崩、下一轮正常；
    ///         ③ 串口发帧前确实清了一次驱动缓冲。
    ///     </para>
    /// </summary>
    public class ModScanStaleResponseAttributionTests
    {
        private const int ThresholdMs = 200;

        // ── ① 陈旧帧不再被误收 ──────────────────────────────────────────────

        [Fact]
        public async Task StaleFrameFromThePreviousRound_IsNotAcceptedAsThisRoundsAnswer()
        {
            ScriptedTransport transport = new ScriptedTransport()
                // 第 1 轮：应答迟到 300 ms（> 200 ms 有效性阈值）→ 判超时，但帧已进接收流。
                .Then(new Step { Value = 0x0BAD, DelayMs = 300 })
                // 第 2 轮：先吐出**上一轮**的交易号（陈旧帧），再吐本轮真正的应答。
                .Then(new Step { Value = 0x0BAD, Tid = TidMode.FirstRequest })
                .Then(new Step { Value = 0x1234 });

            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = ThresholdMs });

            List<PollResultEventArgs> results = [];
            engine.PollCompleted += (_, e) => results.Add(e);

            Assert.False(await engine.PollOnceAsync(Poll()));   // 第 1 轮：超阈值 → 超时
            Assert.Equal(0, engine.ValidResponses);

            Assert.True(await engine.PollOnceAsync(Poll()));    // 第 2 轮：陈旧帧丢弃后取到本轮帧

            Assert.Equal(2, engine.PollCount);
            Assert.Equal(1, engine.ValidResponses);             // 只有本轮那一条算有效
            Assert.Equal(2, transport.SendCount);               // 不重发、不重试
            Assert.Equal(2, transport.Requests.Count);

            byte[] data = results[^1].Data!;
            Assert.Equal(0x12, data[0]);                        // 数据来自本轮帧（0x1234），不是陈旧帧（0x0BAD）
            Assert.Equal(0x34, data[1]);

            await engine.DisposeAsync();
        }

        // ── ② 两帧都不属于本轮 → 本轮失败，下一轮恢复正常 ────────────────────

        [Fact]
        public async Task WhenNoFrameBelongsToTheRound_ItFails_AndTheNextRoundIsNormalAgain()
        {
            ScriptedTransport transport = new ScriptedTransport()
                .Then(new Step { Value = 0x0BAD, DelayMs = 300 })                        // 第 1 轮：超时
                .Then(new Step { Value = 0x0BAD, Tid = TidMode.FirstRequest })           // 第 2 轮：两帧都不属于本轮
                .Then(new Step { Value = 0x0BAD, Tid = TidMode.FirstRequest })
                .Then(new Step { TimesOut = true })                                      // 读窗口用尽（传输层超时）
                .Then(new Step { Value = 0x1234 });                                      // 第 3 轮：正常

            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true, ResponseTimeoutMs = ThresholdMs });

            List<PollResultEventArgs> results = [];
            engine.PollCompleted += (_, e) => results.Add(e);

            Assert.False(await engine.PollOnceAsync(Poll()));   // 第 1 轮超时
            Assert.False(await engine.PollOnceAsync(Poll()));   // 第 2 轮：无归属帧 → 失败，不崩

            Assert.Equal(2, engine.PollCount);
            Assert.Equal(0, engine.ValidResponses);
            Assert.NotNull(results[^1].Error);                  // 沿用既有异常/超时语义，不新造报文
            Assert.Equal(2, transport.SendCount);               // 失败也不重发

            Assert.True(await engine.PollOnceAsync(Poll()));    // 第 3 轮：状态正常
            Assert.Equal(1, engine.ValidResponses);

            await engine.DisposeAsync();
        }

        // ── ③ 串口：发帧前清输入缓冲（RTU/ASCII 没有交易号，只能清） ─────────

        [Fact]
        public async Task SerialPoll_DiscardsTheDriverInputBufferOnceBeforeSending()
        {
            SerialTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusRtuMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig
            {
                UseTcp = false,
                ComPort = "COM_TEST",
                ResponseTimeoutMs = ThresholdMs,
            });

            Assert.True(await engine.PollOnceAsync(Poll()));

            Assert.Equal(1, engine.ValidResponses);
            Assert.Equal(1, transport.SendCount);
            Assert.Equal(1, transport.DiscardCount);
            // 顺序：清缓冲必须发生在发帧之前（发送后才清会把本轮应答也清掉）。
            Assert.Equal(["discard", "send", "receive"], transport.Events);

            await engine.DisposeAsync();
        }

        private static PollDefinition Poll() => new()
        {
            StartAddress = 0,
            Length = 2,
            DeviceId = 1,
            PointType = PointType.HoldingRegister,
            IntervalMs = 1000,
        };

        private enum TidMode
        {
            /// <summary>回显本轮请求的交易号（真实从站的行为）。</summary>
            Echo,
            /// <summary>回显**第一次**请求的交易号 —— 复现「上一轮的帧还留在流里」。</summary>
            FirstRequest,
        }

        private sealed class Step
        {
            public ushort Value { get; init; }
            public TidMode Tid { get; init; } = TidMode.Echo;
            public int DelayMs { get; init; }
            public bool TimesOut { get; init; }
        }

        /// <summary>
        ///     按脚本逐次吐帧的假传输：第 N 次 <see cref="ReceiveAsync" /> 消费第 N 个 <see cref="Step" />
        ///     （脚本用尽后重复最后一步）。帧是合法的 MBAP + FC03 两寄存器应答。
        /// </summary>
        private sealed class ScriptedTransport : ITransport
        {
            private readonly List<Step> _steps = [];
            private int _readIndex;
            private byte[] _lastRequest = [];

            public List<byte[]> Requests { get; } = [];

            public int SendCount { get; private set; }

            public bool IsConnected { get; private set; }

            public string ConnectionToken => "scripted";

            public int ReceiveCapacity => 512;

            public ScriptedTransport Then(Step step)
            {
                _steps.Add(step);
                return this;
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
                SendCount++;
                _lastRequest = data;
                Requests.Add(data);
                return Task.CompletedTask;
            }

            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                Step step = _readIndex < _steps.Count ? _steps[_readIndex] : _steps[^1];
                _readIndex++;

                if (step.DelayMs > 0) await Task.Delay(step.DelayMs, ct);

                if (step.TimesOut)
                    throw new TransportException(ErrorCode.Timeout, "Serial/TCP read window expired");

                byte[] frame = BuildFrame(step);
                int count = Math.Min(frame.Length, buffer.Length);
                frame.AsMemory(0, count).CopyTo(buffer);
                return count;
            }

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }

            private byte[] BuildFrame(Step step)
            {
                ushort tid = step.Tid == TidMode.FirstRequest && Requests.Count > 0
                    ? (ushort)((Requests[0][0] << 8) | Requests[0][1])
                    : (ushort)((_lastRequest.Length > 1 ? _lastRequest[0] << 8 : 0) | (_lastRequest.Length > 1 ? _lastRequest[1] : 0));

                byte[] frame = new byte[13];
                frame[0] = (byte)(tid >> 8);
                frame[1] = (byte)(tid & 0xFF);
                frame[4] = 0x00;
                frame[5] = 0x07;         // MBAP length = unitId + 6 字节 PDU
                frame[6] = 0x01;         // unitId
                frame[7] = 0x03;         // FC03
                frame[8] = 0x04;         // 字节数 = 2 个寄存器
                frame[9] = (byte)(step.Value >> 8);
                frame[10] = (byte)(step.Value & 0xFF);
                frame[11] = 0x00;
                frame[12] = 0x00;
                return frame;
            }
        }

        /// <summary>
        ///     串口假传输：记录「清缓冲 / 发帧 / 收帧」的调用顺序，应答是一条合法的 RTU FC03 帧。
        /// </summary>
        private sealed class SerialTransport : ITransport
        {
            private byte[] _lastRequest = [];

            public List<string> Events { get; } = [];

            public int DiscardCount { get; private set; }

            public int SendCount { get; private set; }

            public bool IsConnected { get; private set; }

            public string ConnectionToken => "COM_TEST";

            public int ReceiveCapacity => 512;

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

            public ValueTask DiscardInputBufferAsync(CancellationToken ct = default)
            {
                DiscardCount++;
                Events.Add("discard");
                return ValueTask.CompletedTask;
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                SendCount++;
                Events.Add("send");
                _lastRequest = data;
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                Events.Add("receive");

                byte slave = _lastRequest.Length > 0 ? _lastRequest[0] : (byte)0x01;
                byte[] frame = new byte[9];
                frame[0] = slave;
                frame[1] = 0x03;
                frame[2] = 0x04;
                frame[3] = 0x12;
                frame[4] = 0x34;
                frame[5] = 0x00;
                frame[6] = 0x00;
                ushort crc = Crc16Helper.Calculate(frame, 0, 7);
                frame[7] = (byte)(crc & 0xFF);
                frame[8] = (byte)(crc >> 8);

                int count = Math.Min(frame.Length, buffer.Length);
                frame.AsMemory(0, count).CopyTo(buffer);
                return new ValueTask<int>(count);
            }

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
