using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     `Slave Response Timeout` 的有效性阈值语义在界面上的那一半：迟到应答 ⇒ 数据区顶部一行
    ///     红色 `** MODBUS Message TIME-OUT **`（参考件 T2500 / T4000 的实拍），
    ///     下一轮应答回到阈值内 ⇒ 横幅消失。
    ///     <para>
    ///         断言的是渲染出来的文本可见性，不是 ViewModel 内部字段。
    ///     </para>
    /// </summary>
    public class ModScanTimeoutBannerUiTests
    {
        private const string TimeoutText = "** MODBUS Message TIME-OUT **";

        [AvaloniaFact]
        public void LateResponse_ShowsTheRedTimeoutLine_AndTheNextGoodPollClearsIt()
        {
            DelayedTransport transport = new() { ResponseDelayMs = 300 };
            ModScanViewModel viewModel = new(_ => (transport, new ModbusTcpMSpecCodec()));
            // 阈值 150 ms < 应答延迟 300 ms ⇒ 第一轮就判超时；Scan Rate 500 ms
            // 让迟到应答在下一帧之前到达，不制造「存量帧被下一轮读走」的干扰。
            viewModel.ApplyProtocolSelections(new ProtocolSelections { ResponseTimeoutMs = 150 });
            viewModel.PollIntervalText = "500";

            Window window = UiWindow.Show(new Window
            {
                Width = 760,
                Height = 420,
                Content = new ModScanDocumentView { DataContext = viewModel },
            });

            try
            {
                Task connect = viewModel.ConnectCommand.ExecuteAsync(null);
                Assert.True(SmokeUi.PumpUntil(() => connect.IsCompleted, 10_000), "connect never completed");
                Assert.True(viewModel.IsConnected, viewModel.LastError);

                Assert.True(
                    SmokeUi.PumpUntil(() => FindTimeoutLine(window) is { } line && line.IsEffectivelyVisible, 10_000),
                    "the classic red ** MODBUS Message TIME-OUT ** line never appeared");
                // 红字：参考件的横幅是纯红（与 "** Device NOT CONNECTED! **" 同一套红）。
                Assert.Equal(Colors.Red, (FindTimeoutLine(window)!.Foreground as ISolidColorBrush)?.Color);
                Assert.Equal(0, viewModel.ValidResponses);   // 迟到应答不计入有效应答

                // 阈值内应答 ⇒ 正常计数、横幅消失。
                transport.ResponseDelayMs = 20;
                Assert.True(
                    SmokeUi.PumpUntil(() => viewModel.ValidResponses >= 1, 10_000),
                    $"no valid response after the slave recovered (polls={viewModel.PollCount})");
                Assert.True(
                    SmokeUi.PumpUntil(() => FindTimeoutLine(window) is not { IsEffectivelyVisible: true }, 10_000),
                    "the timeout line stayed on screen after a good poll");
            }
            finally
            {
                viewModel.DisconnectCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>在可视树里找那行固定文案（找不到返回 null）。</summary>
        private static TextBlock? FindTimeoutLine(Window window) =>
            PixelAssert.Flatten(window)
                .OfType<TextBlock>()
                .FirstOrDefault(tb => tb.Text == TimeoutText);

        /// <summary>可配应答延迟的假传输：回一条合法 FC03 应答（事务号回显，2 个寄存器）。</summary>
        private sealed class DelayedTransport : ITransport
        {
            private byte[]? _lastRequest;

            public int ResponseDelayMs { get; set; }

            public bool IsConnected { get; private set; }

            public string ConnectionToken => "delayed-ui";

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
                _lastRequest = data;
                return Task.CompletedTask;
            }

            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                int delay = ResponseDelayMs;
                if (delay > 0) await Task.Delay(delay, ct);

                byte[] request = _lastRequest ?? [];
                byte[] response = new byte[13];
                if (request.Length >= 2)
                {
                    response[0] = request[0];
                    response[1] = request[1];
                    response[5] = 0x07;
                    response[6] = 0x01;
                    response[7] = 0x03;
                    response[8] = 0x04;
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
    }
}
