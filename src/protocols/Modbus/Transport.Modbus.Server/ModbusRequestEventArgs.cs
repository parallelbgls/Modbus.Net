namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 请求事件参数
    /// </summary>
    public class ModbusRequestEventArgs : EventArgs
    {
        /// <summary>
        ///     原始请求字节
        /// </summary>
        public byte[] RawBytes { get; }

        /// <summary>
        ///     从站地址
        /// </summary>
        public byte UnitId { get; }

        /// <summary>
        ///     功能码
        /// </summary>
        public byte FunctionCode { get; }

        /// <summary>
        ///     起始地址
        /// </summary>
        public int StartAddress { get; }

        /// <summary>
        ///     数量
        /// </summary>
        public int Quantity { get; }

        /// <summary>
        ///     时间戳
        /// </summary>
        public DateTimeOffset Timestamp { get; }

        /// <summary>
        ///     客户端标识（IP:Port 或 COM port）
        /// </summary>
        public string? ClientId { get; }

        public ModbusRequestEventArgs(byte[] rawBytes, byte unitId, byte functionCode, int startAddress, int quantity, string? clientId = null)
        {
            RawBytes = rawBytes;
            UnitId = unitId;
            FunctionCode = functionCode;
            StartAddress = startAddress;
            Quantity = quantity;
            Timestamp = DateTimeOffset.Now;
            ClientId = clientId;
        }
    }
}
