using System;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ModCommon.Models;
using ModCommon.Services;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     串口从站的真端到端：真窗口的 VM 起 RTU 从站（COM110），产品主站引擎连对端
    ///     COM111 读回采样值。串口对由 com0com 提供；端口不存在时跳过。
    /// </summary>
    /// <remarks>
    ///     参考件的 Connection ▸ Connect 只列 Port 1…9，而本机的虚拟对是 COM110/COM111，
    ///     所以这里从命令层选端口（<c>ConnectSerialCommand("110")</c>）—— 菜单绑定本身由
    ///     <c>WindowSmokeTests.ModSim_SerialPortMenuItemCarriesStringParameterAndReports</c> 锁住。
    /// </remarks>
    public class ModSimSerialEndToEndTests
    {
        private const string SlavePort = "COM6";
        private const string MasterPort = "COM5";

        private static bool HasPair
        {
            get
            {
                string[] names = SerialPort.GetPortNames();
                return names.Contains(SlavePort) && names.Contains(MasterPort);
            }
        }

        [AvaloniaFact]
        public async Task DisconnectSerial_OnlyStopsTheLivePort()
        {
            if (!HasPair) return;

            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            ModSimShellViewModel shell = Assert.IsType<ModSimShellViewModel>(window.DataContext);
            try
            {
                shell.ConnectSerialCommand.Execute("6");
                Assert.True(SmokeUi.PumpUntil(() => shell.IsRunning),
                    $"slave did not start; status = '{shell.StatusText}'");

                // Disconnecting a port that is NOT the live one must leave the live link alone
                // (the reference lists all nine ports regardless of which is up).
                // 参考件断开后只有数据区闪烁 banner，**没有**逐端口句子，
                // 所以这里是纯空操作——状态行必须原样不动（旧断言要求出现 "COM7" 已废弃）。
                string statusBefore = shell.StatusText;
                shell.DisconnectSerialCommand.Execute("7");
                SmokeUi.Pump(2);
                Assert.Equal(statusBefore, shell.StatusText);
                Assert.True(shell.IsRunning);

                // Disconnecting the live port tears it down.
                shell.DisconnectSerialCommand.Execute("6");
                Assert.True(SmokeUi.PumpUntil(() => !shell.IsRunning),
                    $"slave still running; status = '{shell.StatusText}'");
                Assert.Null(shell.Engine.SerialPortName);
            }
            finally
            {
                await shell.StopServerAsync();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public async Task ShellSerialSlave_ServesRealMasterOnTheOtherPort()
        {
            if (!HasPair) return;

            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            ModSimShellViewModel shell = Assert.IsType<ModSimShellViewModel>(window.DataContext);
            try
            {
                shell.Engine.SetHoldingRegister(0, 4321);

                shell.ConnectSerialCommand.Execute("6");

                bool listening = SmokeUi.PumpUntil(() => shell.IsRunning);
                Assert.True(listening, $"slave did not start; status = '{shell.StatusText}'");
                Assert.Contains(SlavePort, shell.StatusText, StringComparison.Ordinal);

                await using ModScanEngine master = new();
                await master.ConnectAsync(new ModScanConnectionConfig
                {
                    UseTcp = false,
                    ComPort = MasterPort,
                    BaudRate = 9600,
                    DataBits = 8,
                    Parity = "NONE",
                    StopBits = 1,
                });

                byte[]? payload = null;
                string? pollError = null;
                master.PollCompleted += (_, e) =>
                {
                    payload = e.Data;
                    pollError = e.Error;
                };

                bool ok = await master.PollOnceAsync(new PollDefinition
                {
                    StartAddress = 0,
                    Length = 1,
                    DeviceId = 1,
                    PointType = PointType.HoldingRegister,
                });

                Assert.True(ok, pollError ?? "poll failed without an error message");
                Assert.NotNull(payload);
                Assert.Equal(4321, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(payload!.AsSpan(0, 2)));

                await master.DisconnectAsync();
            }
            finally
            {
                await shell.StopServerAsync();
                SmokeUi.CloseModSim(window);
            }
        }
    }
}
