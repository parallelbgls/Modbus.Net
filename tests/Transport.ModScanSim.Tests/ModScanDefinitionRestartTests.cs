using System.Collections.Concurrent;
using System.Diagnostics;
using ModScanSharp.ViewModels;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     P5 剩余项 1 的 VM 级锁：参考件的定义行是 EN_CHANGE 即时生效（parity §7），
    ///     所以「连接后改 Address / Length / 点类型」必须让**下一帧**就换成新窗口——
    ///     只重画网格而继续用旧定义轮询是同形不同义。
    ///     <para>
    ///         判别式用真实 MBAP 帧里的起始地址/数量（偏移 8..11），不读引擎内部状态。
    ///     </para>
    /// </summary>
    public class ModScanDefinitionRestartTests
    {
        [Fact]
        public async Task ChangingAddressWhilePolling_PutsTheNewWindowOnTheWire()
        {
            RecordingTransport transport = new();
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.AddressText = "0001";
            document.LengthText = "2";
            document.PollIntervalText = "50";

            try
            {
                await document.ConnectCommand.ExecuteAsync(null);
                Assert.True(document.IsConnected, document.LastError);

                Assert.True(await WaitAsync(() => !transport.StartAddresses.IsEmpty), "no poll frame was sent");
                Assert.Equal(0, transport.StartAddresses.Last());

                document.AddressText = "0600"; // one-based 0600 ⇒ wire 599

                Assert.True(await WaitAsync(() => transport.StartAddresses.Last() == 599),
                    "polling kept the old start address after the definition change: " +
                    string.Join(",", transport.StartAddresses.TakeLast(5)));
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task ChangingLengthWhilePolling_PutsTheNewQuantityOnTheWire()
        {
            RecordingTransport transport = new();
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.AddressText = "0001";
            document.LengthText = "2";
            document.PollIntervalText = "50";

            try
            {
                await document.ConnectCommand.ExecuteAsync(null);
                Assert.True(document.IsConnected, document.LastError);
                Assert.True(await WaitAsync(() => !transport.Quantities.IsEmpty), "no poll frame was sent");
                Assert.Equal(2, transport.Quantities.Last());

                document.LengthText = "5";

                Assert.True(await WaitAsync(() => transport.Quantities.Last() == 5),
                    "polling kept the old quantity after the definition change: " +
                    string.Join(",", transport.Quantities.TakeLast(5)));
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task ChangingThePointTypeWhilePolling_ChangesTheFunctionCode()
        {
            RecordingTransport transport = new();
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.AddressText = "0001";
            document.LengthText = "2";
            document.PollIntervalText = "50";

            try
            {
                await document.ConnectCommand.ExecuteAsync(null);
                Assert.True(document.IsConnected, document.LastError);
                Assert.True(await WaitAsync(() => !transport.Functions.IsEmpty), "no poll frame was sent");
                Assert.Equal(0x03, transport.Functions.Last()); // 03 HOLDING REGISTER

                document.SelectedPointTypeIndex = 0; // 01 COIL STATUS

                Assert.True(await WaitAsync(() => transport.Functions.Last() == 0x01),
                    "polling kept the old function code after the point-type change: " +
                    string.Join(",", transport.Functions.TakeLast(5)));
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        private static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs = 5_000)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < timeoutMs)
            {
                if (condition()) return true;
                await Task.Delay(20);
            }

            return condition();
        }

        /// <summary>Captures the MBAP fields that identify the polled window.</summary>
        private sealed class RecordingTransport : ITransport
        {
            public ConcurrentQueue<int> StartAddresses { get; } = new();

            public ConcurrentQueue<int> Quantities { get; } = new();

            public ConcurrentQueue<int> Functions { get; } = new();

            public string ConnectionToken => "recording";

            public bool IsConnected { get; private set; }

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

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                // MBAP: [0..1] tx, [2..3] proto, [4..5] len, [6] unit, [7] fc, [8..9] start, [10..11] qty
                if (data.Length >= 12)
                {
                    Functions.Enqueue(data[7]);
                    StartAddresses.Enqueue((data[8] << 8) | data[9]);
                    Quantities.Enqueue((data[10] << 8) | data[11]);
                }

                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) => new(0);

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
