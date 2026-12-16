namespace Transport.Configuration
{

    /// <summary>
    ///     DTR 控制模式——把 <see cref="ComTransportOptions.DtrControl" /> 的三态映射到串口 DTR 线。
    /// </summary>
    /// <remarks>
    ///     <see cref="Unspecified" /> 是选项的默认值：不读写串口的 DTR 线，保持
    ///     <see cref="System.IO.Ports.SerialPort" /> 自身的默认状态（向后兼容——该选项
    ///     出现之前本库从不触碰 DTR/RTS）。
    /// </remarks>
    public enum SerialDtrControl
    {
        /// <summary>不改变 DTR 线（默认，保留旧行为）。</summary>
        Unspecified = 0,

        /// <summary>DTR 保持无效。</summary>
        Disable = 1,

        /// <summary>DTR 保持有效。</summary>
        Enable = 2,

        /// <summary>DTR 由驱动按握手维护（与 Enable 等效的线状态）。</summary>
        Handshake = 3,
    }

    /// <summary>
    ///     RTS 控制模式——把 <see cref="ComTransportOptions.RtsControl" /> 的五态映射到串口 RTS 线。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <see cref="Manual" /> 是本库唯一会**逐次改线**的模式：每次发送前拉高 RTS、
    ///         按 <see cref="ComTransportOptions.RtsDelayBeforeSendMs" /> 等待、写完 flush 后
    ///         按 <see cref="ComTransportOptions.RtsDelayAfterSendMs" /> 等待再释放 RTS。
    ///     </para>
    ///     <para>
    ///         <see cref="Handshake" /> 与 <see cref="Toggle" /> 都映射到
    ///         <see cref="System.IO.Ports.Handshake.RequestToSend" />——.NET 的 SerialPort
    ///         没有独立的「Toggle」通道，两者在驱动层的差异本库无法表达，故按上游语义
    ///         （发送期间由驱动控制 RTS）落在同一档。
    ///     </para>
    /// </remarks>
    public enum SerialRtsControl
    {
        /// <summary>不改变 RTS 线（默认，保留旧行为）。</summary>
        Unspecified = 0,

        /// <summary>RTS 保持无效。</summary>
        Disable = 1,

        /// <summary>RTS 保持有效。</summary>
        Enable = 2,

        /// <summary>RTS/CTS 硬件握手（驱动在发送期间控制 RTS）。</summary>
        Handshake = 3,

        /// <summary>驱动在有待发字节时拉高 RTS；本库映射为 <see cref="System.IO.Ports.Handshake.RequestToSend" />。</summary>
        Toggle = 4,

        /// <summary>软件控制：每次发送前拉高、发送后按延时释放（唯一的逐次改线模式）。</summary>
        Manual = 5,
    }
}
