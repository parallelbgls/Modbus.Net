using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Transport
{

    /// <summary>
    ///     把 DSR/CTS 敏感性两个选项落到 Win32 DCB：<c>fDsrSensitivity</c> 与
    ///     <c>fOutxCtsFlow</c>——<see cref="System.IO.Ports.SerialPort" /> 没有对应的公开开关。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         一律「先 <c>GetCommState</c> 读出、只改目标位、再 <c>SetCommState</c> 写回」，
    ///         其余位（DTR/RTS 控制位、XON/XOFF 位、校验位）保持驱动原值，避开「整体重写 DCB
    ///         把别处配置抹掉」的老坑。
    ///     </para>
    ///     <para>
    ///         四种跳过都不抛：两个选项都没开（零行为变更）、平台不支持、拿不到原生句柄、
    ///         <c>GetCommState</c> 失败。串口此时已经打开了，为一个可选线态把连接打断不值得；
    ///         每种跳过都留日志。
    ///     </para>
    /// </remarks>
    internal static class SerialDcbConfigurator
    {
        /// <summary>按选项改写串口 DCB。</summary>
        /// <param name="source">提供原生句柄与 DCB 抽象的串口上下文。</param>
        /// <param name="waitForDsr">置 <c>fDsrSensitivity</c>（接收仅在 DSR 有效时发生）。</param>
        /// <param name="waitForCts">置 <c>fOutxCtsFlow</c>（发送等 CTS 有效）。</param>
        /// <param name="portName">仅用于日志的串口名。</param>
        /// <param name="logger">可空；跳过与失败都会记录。</param>
        public static void Apply(
            ISerialCommStateSource source,
            bool waitForDsr,
            bool waitForCts,
            string portName,
            ILogger? logger)
        {
            if (!waitForDsr && !waitForCts)
            {
                return;
            }

            ICommStateApi api = source.CommStateApi;
            if (!api.IsSupported)
            {
                logger?.LogDebug(
                    "WaitForDsr/WaitForCts ignored on {Port}: DCB access is Windows-only", portName);
                return;
            }

            SafeFileHandle? handle = source.Handle;
            if (handle is null || handle.IsInvalid)
            {
                logger?.LogDebug(
                    "WaitForDsr/WaitForCts ignored on {Port}: the port host exposes no native handle", portName);
                return;
            }

            if (!api.TryGetDcb(handle, out CommStateDcb dcb))
            {
                logger?.LogWarning(
                    "WaitForDsr/WaitForCts could not be applied on {Port}: GetCommState failed", portName);
                return;
            }

            uint desired = dcb.Flags;
            if (waitForDsr)
            {
                desired |= CommStateDcb.DsrSensitivityMask;
            }

            if (waitForCts)
            {
                desired |= CommStateDcb.OutxCtsFlowMask;
            }

            if (desired == dcb.Flags)
            {
                // 驱动里已是期望值：不重写 DCB，省掉一次 SetCommState 与随之而来的线路抖动。
                source.SynchronizeCachedDcbFlags(dcb.Flags);
                return;
            }

            dcb.Flags = desired;
            if (!api.TrySetDcb(handle, dcb))
            {
                logger?.LogWarning(
                    "WaitForDsr/WaitForCts could not be applied on {Port}: SetCommState failed", portName);
                return;
            }

            // SerialPort 自己缓存了一份 DCB，属性 setter 拿缓存整体重写设备状态；不同步的话，
            // 之后任何一次 DtrEnable / RtsEnable / Handshake 赋值都会擦掉刚置的位。
            source.SynchronizeCachedDcbFlags(desired);

            logger?.LogDebug(
                "Applied modem line sensitivity on {Port}: WaitForDsr={WaitForDsr}, WaitForCts={WaitForCts}, DCB flags 0x{Flags:X8}",
                portName,
                waitForDsr,
                waitForCts,
                desired);
        }
    }
}
