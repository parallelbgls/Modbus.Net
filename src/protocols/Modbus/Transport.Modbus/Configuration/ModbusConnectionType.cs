namespace Transport.Modbus.Configuration
{

    /// <summary>
    ///     Modbus 连接类型
    /// </summary>
    public enum ModbusConnectionType
    {
        /// <summary>
        ///     TCP
        /// </summary>
        Tcp = 0,

        /// <summary>
        ///     RTU (串口)
        /// </summary>
        Rtu = 1,

        /// <summary>
        ///     ASCII (串口)
        /// </summary>
        Ascii = 2,

        /// <summary>
        ///     UDP
        /// </summary>
        Udp = 3
    }
}
