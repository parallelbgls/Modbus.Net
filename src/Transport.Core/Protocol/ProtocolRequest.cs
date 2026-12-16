namespace Transport
{

    /// <summary>
    ///     协议请求
    /// </summary>
    public class ProtocolRequest
    {
        /// <summary>
        ///     功能码（如 Modbus FC03）
        /// </summary>
        public byte FunctionCode { get; set; }

        /// <summary>
        ///     从站地址
        /// </summary>
        public byte SlaveAddress { get; set; }

        /// <summary>
        ///     起始地址
        /// </summary>
        public int StartAddress { get; set; }

        /// <summary>
        ///     数量（寄存器数、字节数等）
        /// </summary>
        public int Quantity { get; set; }

        /// <summary>
        ///     写入数据（写操作时使用）
        /// </summary>
        public byte[]? WriteData { get; set; }

        /// <summary>
        ///     扩展参数（协议特有参数）
        /// </summary>
        public Dictionary<string, object>? Extensions { get; set; }
    }
}
