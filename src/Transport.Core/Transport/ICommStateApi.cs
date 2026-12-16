using Microsoft.Win32.SafeHandles;

namespace Transport
{

    /// <summary>
    ///     Win32 串口 DCB 读写能力的抽象：生产实现是 <see cref="Win32CommStateApi" />，
    ///     测试注入假实现即可断言「改哪几位、调用几次」，不需要真实串口。
    /// </summary>
    internal interface ICommStateApi
    {
        /// <summary>当前平台是否支持 DCB 读写（Windows 之外一律 <c>false</c>）。</summary>
        bool IsSupported { get; }

        /// <summary>读取串口当前 DCB。</summary>
        /// <param name="handle">串口原生句柄。</param>
        /// <param name="dcb">读到的 DCB；失败时为 <c>default</c>。</param>
        /// <returns>是否读取成功。</returns>
        bool TryGetDcb(SafeFileHandle handle, out CommStateDcb dcb);

        /// <summary>把修改后的 DCB 写回串口。</summary>
        /// <param name="handle">串口原生句柄。</param>
        /// <param name="dcb">要写回的 DCB（调用方已按需改位）。</param>
        /// <returns>是否写入成功。</returns>
        bool TrySetDcb(SafeFileHandle handle, CommStateDcb dcb);
    }
}
