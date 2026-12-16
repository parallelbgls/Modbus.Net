using Microsoft.Win32.SafeHandles;

namespace Transport
{

    /// <summary>
    ///     串口上下文的 DCB 能力面：只有能把原生句柄交出来的上下文（生产环境即
    ///     <see cref="SystemSerialPortContext" />）才实现它。
    /// </summary>
    /// <remarks>
    ///     与 <see cref="ISerialPortContext" /> 分开，理由同 <see cref="ISerialFlowControl" />：
    ///     给公开接口加能力不破坏既有实现——测试替身只用实现它关心的面。
    /// </remarks>
    internal interface ISerialCommStateSource
    {
        /// <summary>DCB 读写抽象（生产为 <see cref="Win32CommStateApi" />，测试可注入假实现）。</summary>
        ICommStateApi CommStateApi { get; }

        /// <summary>串口设备的原生句柄；宿主拿不到时为 <c>null</c>（此时跳过 DCB 设置）。</summary>
        SafeFileHandle? Handle { get; }

        /// <summary>把已经落到驱动上的 <paramref name="flags" /> 同步回宿主自己缓存的 DCB。</summary>
        /// <remarks>
        ///     <see cref="System.IO.Ports.SerialPort" /> 在打开端口时缓存了一份 DCB，之后每次
        ///     <c>DtrEnable</c> / <c>RtsEnable</c> / <c>Handshake</c> 赋值都**用那份缓存**整体
        ///     调 <c>SetCommState</c>。不同步的话，下一次改线就会把本库刚置的位擦掉。
        ///     拿不到缓存（非 SerialPort 宿主、私有字段改名）时静默返回。
        /// </remarks>
        void SynchronizeCachedDcbFlags(uint flags);
    }
}
