namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 异常码（Modbus Application Protocol Specification V1.1b）
    /// </summary>
    public enum ModbusErrorCode : byte
    {
        /// <summary>
        ///     0x01 非法功能码
        /// </summary>
        IllegalFunction = 0x01,

        /// <summary>
        ///     0x02 非法数据地址
        /// </summary>
        IllegalDataAddress = 0x02,

        /// <summary>
        ///     0x03 非法数据值
        /// </summary>
        IllegalDataValue = 0x03,

        /// <summary>
        ///     0x04 从站设备故障
        /// </summary>
        SlaveDeviceFailure = 0x04,

        /// <summary>
        ///     0x05 确认（长耗时请求）
        /// </summary>
        Acknowledge = 0x05,

        /// <summary>
        ///     0x06 从站设备忙
        /// </summary>
        SlaveDeviceBusy = 0x06,

        /// <summary>
        ///     0x07 否定确认
        /// </summary>
        NegativeAcknowledge = 0x07,

        /// <summary>
        ///     0x08 内存奇偶校验错误
        /// </summary>
        MemoryParityError = 0x08,

        /// <summary>
        ///     0x0A 网关路径不可用
        /// </summary>
        GatewayPathUnavailable = 0x0A,

        /// <summary>
        ///     0x0B 网关目标设备未响应
        /// </summary>
        GatewayTargetDeviceFailedToRespond = 0x0B
    }
}
