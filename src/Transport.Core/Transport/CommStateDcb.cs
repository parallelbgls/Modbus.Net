using System.Runtime.InteropServices;

namespace Transport
{

    /// <summary>
    ///     Win32 <c>DCB</c>（设备控制块）的托管镜像，只服务于 <c>GetCommState</c> /
    ///     <c>SetCommState</c> 的「读—改—写」通道：本库从不整体另写 DCB，只翻转 modem 线敏感性相关的两位。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         布局与 <c>winbase.h</c> 一致，共 28 字节：<c>DCBlength</c>(0) / <c>BaudRate</c>(4) /
    ///         <c>Flags</c>(8) / <c>wReserved</c>(12) / <c>XonLim</c>(14) / <c>XoffLim</c>(16) /
    ///         <c>ByteSize</c>(18) / <c>Parity</c>(19) / <c>StopBits</c>(20) / <c>XonChar</c>(21) /
    ///         <c>XoffChar</c>(22) / <c>ErrorChar</c>(23) / <c>EofChar</c>(24) / <c>EvtChar</c>(25) /
    ///         <c>wReserved1</c>(26)。字段全部自然对齐，故不需要显式 <c>Pack</c>。
    ///     </para>
    ///     <para>
    ///         头文件里 <c>fBinary</c>..<c>fDummy2</c> 是同一个 DWORD 的位域；托管侧不能按位域做
    ///         P/Invoke（C 的 <c>DWORD x:1</c> 既不是 <c>bool</c> 也不对应可移植的 <c>byte</c>），
    ///         因此合成单字段 <see cref="Flags" />，位号取 .NET 自身
    ///         <c>Interop.Kernel32.DCBFlags</c> 的偏移：fOutxCtsFlow = 2、fDtrControl = 4..5、
    ///         fDsrSensitivity = 6、fRtsControl = 12..13。
    ///     </para>
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CommStateDcb
    {
        /// <summary><c>fOutxCtsFlow</c>（bit 2）：置位后发送等 CTS 有效。</summary>
        public const uint OutxCtsFlowMask = 1u << 2;

        /// <summary><c>fDsrSensitivity</c>（bit 6）：置位后接收仅在 DSR 有效时发生。</summary>
        public const uint DsrSensitivityMask = 1u << 6;

        /// <summary><c>DCBlength</c>：结构体字节数，由 <c>GetCommState</c> 填。</summary>
        public uint Length;

        /// <summary><c>BaudRate</c>。</summary>
        public uint BaudRate;

        /// <summary>位域合成体（fBinary..fDummy2，见类型 <c>remarks</c>）。</summary>
        public uint Flags;

        /// <summary><c>wReserved</c>。</summary>
        public ushort Reserved;

        /// <summary><c>XonLim</c>。</summary>
        public ushort XonLim;

        /// <summary><c>XoffLim</c>。</summary>
        public ushort XoffLim;

        /// <summary><c>ByteSize</c>。</summary>
        public byte ByteSize;

        /// <summary><c>Parity</c>。</summary>
        public byte Parity;

        /// <summary><c>StopBits</c>。</summary>
        public byte StopBits;

        /// <summary><c>XonChar</c>。</summary>
        public byte XonChar;

        /// <summary><c>XoffChar</c>。</summary>
        public byte XoffChar;

        /// <summary><c>ErrorChar</c>。</summary>
        public byte ErrorChar;

        /// <summary><c>EofChar</c>。</summary>
        public byte EofChar;

        /// <summary><c>EvtChar</c>。</summary>
        public byte EvtChar;

        /// <summary><c>wReserved1</c>。</summary>
        public ushort Reserved1;

        /// <summary><c>fDsrSensitivity</c> 是否置位。</summary>
        public readonly bool DsrSensitivity => (Flags & DsrSensitivityMask) != 0;

        /// <summary><c>fOutxCtsFlow</c> 是否置位。</summary>
        public readonly bool OutxCtsFlow => (Flags & OutxCtsFlowMask) != 0;
    }
}
