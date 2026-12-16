namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 响应事件参数
    /// </summary>
    public class ModbusResponseEventArgs : EventArgs
    {
        /// <summary>
        ///     原始响应字节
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
        ///     是否为错误响应
        /// </summary>
        public bool IsError { get; }

        /// <summary>
        ///     错误码（仅错误响应时有效）
        /// </summary>
        public byte ErrorCode { get; }

        /// <summary>
        ///     时间戳
        /// </summary>
        public DateTimeOffset Timestamp { get; }

        /// <summary>
        ///     客户端标识
        /// </summary>
        public string? ClientId { get; }

        public ModbusResponseEventArgs(byte[] rawBytes, byte unitId, byte functionCode, bool isError, byte errorCode = 0, string? clientId = null)
        {
            RawBytes = rawBytes;
            UnitId = unitId;
            FunctionCode = functionCode;
            IsError = isError;
            ErrorCode = errorCode;
            Timestamp = DateTimeOffset.Now;
            ClientId = clientId;
        }
    }
}
