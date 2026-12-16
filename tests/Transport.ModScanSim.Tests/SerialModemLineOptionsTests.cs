using ModCommon.Services;
using Transport.Configuration;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     `Wait for DSR from slave` / `Wait for CTS from slave` 两个勾选从
    ///     <see cref="ModScanConnectionConfig" /> 落到 <see cref="ComTransportOptions" /> 的映射。
    /// </summary>
    /// <remarks>
    ///     只锁「配置 → 传输选项」这一段：两个标志最终怎么改 Win32 DCB
    ///     （<c>fDsrSensitivity</c> / <c>fOutxCtsFlow</c>）由 Transport.Core.Tests 里的
    ///     ComTransportModemLineSensitivityTests 立证，这里不重复。
    /// </remarks>
    public class SerialModemLineOptionsTests
    {
        [Fact]
        public void BothFlags_ReachTheSerialTransportOptions()
        {
            ComTransportOptions options = ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig
            {
                UseTcp = false,
                WaitForDsr = true,
                WaitForCts = true,
            });

            Assert.True(options.WaitForDsr);
            Assert.True(options.WaitForCts);
        }

        [Fact]
        public void Flags_DefaultToOff()
        {
            ComTransportOptions options = ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig { UseTcp = false });

            Assert.False(options.WaitForDsr);
            Assert.False(options.WaitForCts);
        }

        [Fact]
        public void EachFlag_MapsIndependently()
        {
            ComTransportOptions dsrOnly = ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig
            {
                UseTcp = false,
                WaitForDsr = true,
            });
            ComTransportOptions ctsOnly = ModScanEngine.BuildSerialOptions(new ModScanConnectionConfig
            {
                UseTcp = false,
                WaitForCts = true,
            });

            Assert.True(dsrOnly.WaitForDsr);
            Assert.False(dsrOnly.WaitForCts);
            Assert.False(ctsOnly.WaitForDsr);
            Assert.True(ctsOnly.WaitForCts);
        }
    }
}
