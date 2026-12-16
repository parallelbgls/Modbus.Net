using System.Linq;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Connection Details 结构锁（docs/modscansim-parity.md §4.1，P4 验收项
    ///     「连接对话框结构锁（34 项文案逐条）」）。
    ///     <para>
    ///         参考件是一个 34 项的 <c>Connect Using:</c> 级联（2 个 remote + COM1..COM32），
    ///         选中 COM 项才启用 Configuration / Hardware Flow Control 两组。复刻件此前只有
    ///         2 项（`Remote modbusTCP Server` / 自造的 `RTU on Serial Port`），
    ///         Word Length / Stop Bits 还写死成 `8` / `1`。
    ///     </para>
    /// </summary>
    public class ConnectionDetailsStructureTests
    {
        [Fact]
        public void ConnectUsingCascade_HasThirtyFourEntriesInReferenceOrder()
        {
            ModScanViewModel vm = new();

            Assert.Equal(34, vm.ConnectUsingOptions.Count);
            Assert.Equal(MenuConstants.RemoteModbusTcpServer, vm.ConnectUsingOptions[0]);
            Assert.Equal(MenuConstants.RemoteTelnetServer, vm.ConnectUsingOptions[1]);

            // COM1 … COM32, one-based and verbatim.
            for (int i = 0; i < MenuConstants.DirectComPortCount; i++)
            {
                Assert.Equal($"Direct Connection to COM{i + 1}", vm.ConnectUsingOptions[2 + i]);
            }
        }

        [Fact]
        public void SelectingASerialEntry_DrivesPortAndBranch()
        {
            ModScanViewModel vm = new();
            Assert.True(vm.UseTcp);
            Assert.False(vm.IsSerialConnection);

            vm.SelectedConnectUsing = 5; // 2 → COM1, so 5 → COM4

            Assert.False(vm.UseTcp);
            Assert.True(vm.IsSerialConnection);
            Assert.False(vm.IsTelnet);
            Assert.Equal("COM4", vm.ComPort);
        }

        [Fact]
        public void SelectingTelnet_IsRemoteButNotSerial()
        {
            ModScanViewModel vm = new();

            vm.SelectedConnectUsing = 1;

            Assert.True(vm.UseTcp);            // TELNET is still a network connection
            Assert.True(vm.IsTelnet);
            Assert.False(vm.IsSerialConnection);
        }

        /// <summary>
        ///     老入口 <see cref="ModScanViewModel.UseTcp"/> 仍被 QuickConnect 与调用方使用，
        ///     它必须与级联选择保持一致（否则对话框显示 COM1 而实际连 TCP）。
        /// </summary>
        [Fact]
        public void LegacyUseTcpSwitch_StaysConsistentWithTheCascade()
        {
            ModScanViewModel vm = new();

            vm.UseTcp = false;
            Assert.Equal(2, vm.SelectedConnectUsing);
            Assert.Equal("COM1", vm.ComPort);
            Assert.True(vm.IsSerialConnection);

            vm.UseTcp = true;
            Assert.Equal(0, vm.SelectedConnectUsing);
            Assert.False(vm.IsSerialConnection);
        }

        [Fact]
        public void OptionLists_MatchTheReferenceVerbatim()
        {
            ModScanViewModel vm = new();

            Assert.Equal(
                ["110", "300", "600", "1200", "2400", "4800", "9600", "14400",
                 "19200", "38400", "56000", "57600", "115200", "128000", "256000"],
                vm.BaudRates.ToArray());
            Assert.Equal(["7", "8"], vm.WordLengthOptions.ToArray());
            Assert.Equal(["ODD", "EVEN", "NONE"], vm.Parities.ToArray());
            Assert.Equal(["1", "2"], vm.StopBitOptions.ToArray());
            Assert.Equal(["Disable", "Enable", "Handshake"], vm.DtrControlOptions.ToArray());
            Assert.Equal(["Disable", "Enable", "Handshake", "Toggle", "Manual"], vm.RtsControlOptions.ToArray());
        }

        [Fact]
        public void Defaults_MatchTheReferenceDialog()
        {
            ModScanViewModel vm = new();

            Assert.Equal(0, vm.SelectedConnectUsing);   // Remote modbusTCP Server
            Assert.Equal("9600", vm.BaudRate);          // 参考对话框默认 9600
            Assert.Equal("8", vm.WordLength);
            Assert.Equal("NONE", vm.Parity);
            Assert.Equal("1", vm.StopBitsValue);
            Assert.False(vm.WaitForDsr);
            Assert.False(vm.WaitForCts);
            Assert.Equal("Disable", vm.DtrControl);
            Assert.Equal("Disable", vm.RtsControl);
            Assert.Equal("0", vm.RtsBeforeDelayText);
            Assert.Equal("0", vm.RtsAfterDelayText);
        }

        /// <summary>34 项文案必须来自 MenuConstants 这一个来源（不许在别处再抄一份）。</summary>
        [Fact]
        public void Cascade_ComesFromTheSingleConstantSource()
        {
            string[] fromConstants = MenuConstants.ConnectUsingCascade();
            ModScanViewModel vm = new();

            Assert.Equal(fromConstants, vm.ConnectUsingOptions.ToArray());
            Assert.Equal(2 + MenuConstants.DirectComPortCount, fromConstants.Length);
        }
    }
}
