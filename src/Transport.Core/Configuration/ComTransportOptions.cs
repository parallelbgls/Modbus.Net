using System.IO.Ports;

namespace Transport.Configuration
{

    /// <summary>
    ///     串口传输配置
    /// </summary>
    public class ComTransportOptions
    {
        /// <summary>
        ///     串口名称（如 COM1, /dev/ttyUSB0）
        /// </summary>
        public string PortName { get; set; } = "COM1";

        /// <summary>
        ///     波特率
        /// </summary>
        public int BaudRate { get; set; } = 9600;

        /// <summary>
        ///     数据位
        /// </summary>
        public int DataBits { get; set; } = 8;

        /// <summary>
        ///     停止位
        /// </summary>
        public StopBits StopBits { get; set; } = StopBits.One;

        /// <summary>
        ///     奇偶校验
        /// </summary>
        public Parity Parity { get; set; } = Parity.None;

        /// <summary>
        ///     读取超时时间（毫秒）
        /// </summary>
        public int ReadTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     写入超时时间（毫秒）
        /// </summary>
        public int WriteTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     接收缓冲容量（字节）—— 即 <see cref="ITransport.ReceiveCapacity" />。
        ///     <c>&lt;= 0</c> 表示用 <see cref="TransportDefaults.ComReceiveCapacity" />（65536，
        ///     对齐上游 <c>SerialTransportInstance.DEFAULT_BUFFER_SIZE</c>）。
        /// </summary>
        /// <remarks>
        ///     注意上游 serial transport **未覆写** <c>getReceiveCapacity()</c>
        ///     （实测 grep 结果为 0），于是它落到接口默认的 <c>Integer.MAX_VALUE</c>，
        ///     上界防护对串口实际失效——尽管它有 65536 的 ringBuffer。
        ///     本实现按 serial 的真实缓冲尺寸声明容量，让防护真正生效。
        /// </remarks>
        public int ReceiveBufferSize { get; set; }

        /// <summary>
        ///     DTR 线控制（默认 <see cref="SerialDtrControl.Unspecified" /> = 不触碰该线）。
        /// </summary>
        public SerialDtrControl DtrControl { get; set; }

        /// <summary>
        ///     RTS 线控制（默认 <see cref="SerialRtsControl.Unspecified" /> = 不触碰该线）。
        ///     <see cref="SerialRtsControl.Manual" /> 时每次发送都会拉高/释放 RTS，并插入两个延时。
        /// </summary>
        public SerialRtsControl RtsControl { get; set; }

        /// <summary>
        ///     <see cref="SerialRtsControl.Manual" /> 下，拉高 RTS 之后到写出第一个字符之间的等待（毫秒）。
        /// </summary>
        public int RtsDelayBeforeSendMs { get; set; }

        /// <summary>
        ///     <see cref="SerialRtsControl.Manual" /> 下，写出最后一个字符（含 flush）之后到释放 RTS 之间的等待（毫秒）。
        /// </summary>
        public int RtsDelayAfterSendMs { get; set; }

        /// <summary>
        ///     接收仅在 DSR 有效时进行（DCB <c>fDsrSensitivity</c>）。
        /// </summary>
        /// <remarks>
        ///     <see cref="System.IO.Ports.SerialPort" /> 没有 DSR 敏感性开关，落地在 Win32 DCB 上；
        ///     因此**仅 Windows 生效**。其余平台、拿不到原生句柄、DCB 读写失败时静默跳过并记日志——
        ///     选项默认为 <c>false</c>，即该选项出现之前的旧行为。
        /// </remarks>
        public bool WaitForDsr { get; set; }

        /// <summary>
        ///     发送等 CTS 有效（DCB <c>fOutxCtsFlow</c>）。
        /// </summary>
        /// <remarks>
        ///     与 <see cref="WaitForDsr" /> 同样只落在 Win32 DCB 上，仅 Windows 生效；
        ///     与 <see cref="SerialRtsControl.Handshake" /> 置的是同一位，两者同时开启时互不冲突。
        /// </remarks>
        public bool WaitForCts { get; set; }
    }
}
