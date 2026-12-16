namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 文件记录
    /// </summary>
    public class ModbusFileRecord
    {
        /// <summary>
        ///     文件编号 (1-65535)
        /// </summary>
        public ushort FileNumber { get; set; }

        /// <summary>
        ///     记录编号 (0-9999)
        /// </summary>
        public ushort RecordNumber { get; set; }

        /// <summary>
        ///     记录数据（字节数组，长度必须为偶数）
        /// </summary>
        public byte[] Data { get; set; } = Array.Empty<byte>();
    }

    /// <summary>
    ///     Modbus 设备标识对象（MEI 类型 0x0E）
    /// </summary>
    public class ModbusDeviceIdentificationObject
    {
        /// <summary>
        ///     对象 ID
        /// </summary>
        public byte ObjectId { get; set; }

        /// <summary>
        ///     对象值（UTF-8 字符串）
        /// </summary>
        public byte[] Data { get; set; } = Array.Empty<byte>();
    }

    /// <summary>
    ///     Modbus 设备信息级别（MEI ReadDeviceIdentification）
    /// </summary>
    public enum ModbusDeviceInformationLevel : byte
    {
        /// <summary>
        ///     0x01 基本信息
        /// </summary>
        Basic = 0x01,

        /// <summary>
        ///     0x02 常规信息
        /// </summary>
        Regular = 0x02,

        /// <summary>
        ///     0x03 扩展信息
        /// </summary>
        Extended = 0x03,

        /// <summary>
        ///     0x04 单个对象
        /// </summary>
        Individual = 0x04
    }

    /// <summary>
    ///     Modbus 设备信息一致性级别
    /// </summary>
    public enum ModbusDeviceInformationConformityLevel : byte
    {
        /// <summary>
        ///     0x01 仅基本流
        /// </summary>
        BasicStreamOnly = 0x01,

        /// <summary>
        ///     0x02 仅常规流
        /// </summary>
        RegularStreamOnly = 0x02,

        /// <summary>
        ///     0x03 仅扩展流
        /// </summary>
        ExtendedStreamOnly = 0x03
    }
}
