namespace Transport
{

    /// <summary>
    ///     串口上下文抽象，解耦 <see cref="ComTransport"/> 与具体串口实现，
    ///     支持虚拟串口注入以进行单元测试。
    /// </summary>
    public interface ISerialPortContext : IDisposable
    {
        /// <summary>
        ///     串口名称（如 COM1）
        /// </summary>
        string PortName { get; }

        /// <summary>
        ///     是否已打开
        /// </summary>
        bool IsOpen { get; }

        /// <summary>
        ///     打开串口
        /// </summary>
        void Open();

        /// <summary>
        ///     关闭串口
        /// </summary>
        void Close();

        /// <summary>
        ///     丢弃输入缓冲区
        /// </summary>
        void DiscardInBuffer();

        /// <summary>
        ///     输入缓冲区待读取字节数
        /// </summary>
        int BytesToRead { get; }

        /// <summary>
        ///     读取超时时间（毫秒）
        /// </summary>
        int ReadTimeout { get; set; }

        /// <summary>
        ///     写入超时时间（毫秒）
        /// </summary>
        int WriteTimeout { get; set; }

        /// <summary>
        ///     底层数据流（用于异步读写）
        /// </summary>
        Stream BaseStream { get; }
    }
}
