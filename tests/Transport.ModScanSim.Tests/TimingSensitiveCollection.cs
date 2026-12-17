using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     钉墙钟的时序用例（扫描网格 / 响应阈值）独占一个禁用并行的 collection：
    ///     与其它测试类并行时线程池争用会把 40 ms 的应答延迟放大到数百 ms，
    ///     fixed-rate 网格按 misfire 跳格后断言假红（CI Linux 实测 span 820 ms）。
    /// </summary>
    [CollectionDefinition("timing-sensitive", DisableParallelization = true)]
    public sealed class TimingSensitiveCollection
    {
    }
}
