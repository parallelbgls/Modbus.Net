namespace ModbusTool.Shared.Services
{

    public class ModbusException : Exception
    {
        public byte ErrorCode { get; }

        public ModbusException(byte errorCode, string message)
            : base(message)
        {
            ErrorCode = errorCode;
        }

        public ModbusException(byte errorCode, string message, Exception innerException)
            : base(message, innerException)
        {
            ErrorCode = errorCode;
        }

        public string ErrorCodeName => ErrorCode switch
        {
            0x01 => "ILLEGAL FUNCTION",
            0x02 => "ILLEGAL DATA ACCESS",
            0x03 => "ILLEGAL DATA VALUE",
            0x04 => "SLAVE DEVICE FAILURE",
            0x05 => "ACKNOWLEDGE",
            0x06 => "SLAVE DEVICE BUSY",
            0x08 => "MEMORY PARITY ERROR",
            0x0A => "GATEWAY PATH UNAVAILABLE",
            0x0B => "GATEWAY TARGET DEVICE FAILED TO RESPOND",
            _ => $"UNKNOWN ERROR (0x{ErrorCode:X2})"
        };
    }
}
