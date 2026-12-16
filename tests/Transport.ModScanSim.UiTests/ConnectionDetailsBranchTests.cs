using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Connection Details 的分支可见性（docs/modscansim-parity.md §4.1）：选 remote 项只显示
    ///     IP/Port；选 Direct Connection 项才显示 Configuration 与 Hardware Flow Control 两组。
    /// </summary>
    public class ConnectionDetailsBranchTests
    {
        [AvaloniaFact]
        public void RemoteEntry_ShowsNetworkFieldsOnly()
        {
            ModScanViewModel vm = new();
            ConnectionDetailsWindow dialog = new() { DataContext = vm };
            UiWindow.Show(dialog);
            try
            {
                Dispatcher.UIThread.RunJobs();

                Assert.True(TextVisible(dialog, MenuConstants.IpAddress));
                Assert.True(TextVisible(dialog, MenuConstants.ServicePort));
                Assert.False(TextVisible(dialog, MenuConstants.Configuration));
                Assert.False(TextVisible(dialog, MenuConstants.HardwareFlowControl));
            }
            finally
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        [AvaloniaFact]
        public void SerialEntry_ShowsConfigurationAndFlowControlGroups()
        {
            ModScanViewModel vm = new();
            ConnectionDetailsWindow dialog = new() { DataContext = vm };
            UiWindow.Show(dialog);
            try
            {
                vm.SelectedConnectUsing = 2; // Direct Connection to COM1
                Dispatcher.UIThread.RunJobs();

                Assert.True(TextVisible(dialog, MenuConstants.Configuration));
                Assert.True(TextVisible(dialog, MenuConstants.HardwareFlowControl));
                Assert.True(TextVisible(dialog, MenuConstants.WaitForDsr));
                Assert.True(TextVisible(dialog, MenuConstants.WaitForCts));
                Assert.True(TextVisible(dialog, MenuConstants.DtrControlLabel));
                Assert.True(TextVisible(dialog, MenuConstants.RtsControlLabel));
                Assert.True(TextVisible(dialog, MenuConstants.DelayBeforeFirstChar));
                Assert.True(TextVisible(dialog, MenuConstants.DelayAfterLastChar));

                // The reference keeps the network fields alive for both remote entries only.
                Assert.False(TextVisible(dialog, MenuConstants.IpAddress));
            }
            finally
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        private static bool TextVisible(Window dialog, string text) =>
            PixelAssert.Flatten(dialog)
                .OfType<TextBlock>()
                .Any(t => t.Text == text && t.IsEffectivelyVisible);
    }
}
