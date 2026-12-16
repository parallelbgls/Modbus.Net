using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     所有会起真实 TCP 监听（`FreePort()` + `StartAsync`）的用例共享一个 xUnit collection。
    ///     <para>
    ///         xUnit 默认按 class 并行，`FreePort()` 先绑后放的探测与随后真正的 bind 之间是竞态：
    ///         两个套件可能拿到同一个端口，输的一方 socket 交换直接失败。实测（全量
    ///         并发跑）表现为 `ReadExactlyAsync` 在 5 s 内抛错，而**单独跑同一批用例 6/6 全绿** ——
    ///         典型的并发假红，不是被测行为。
    ///     </para>
    /// </summary>
    [CollectionDefinition("modsim-tcp")]
    public sealed class ModSimTcpCollection
    {
    }
}
