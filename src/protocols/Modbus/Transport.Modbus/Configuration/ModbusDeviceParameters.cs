using Transport.Configuration;

namespace Transport.Modbus.Configuration
{

    /// <summary>
    ///     Modbus 设备参数
    /// </summary>
    public class ModbusDeviceParameters : IDeviceParameters
    {
        /// <summary>
        ///     设备 ID
        /// </summary>
        public string DeviceId { get; set; } = string.Empty;

        /// <summary>
        ///     设备名称
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        ///     协议名称
        /// </summary>
        public string ProtocolName => "Modbus";

        /// <summary>
        ///     是否保持连接
        /// </summary>
        public bool KeepConnect { get; set; } = true;

        /// <summary>
        ///     最大错误次数
        /// </summary>
        public int MaxErrorCount { get; set; } = 3;

        /// <summary>
        ///     从站地址
        /// </summary>
        public byte SlaveAddress { get; set; } = 1;

        /// <summary>
        ///     主站地址
        /// </summary>
        public byte MasterAddress { get; set; } = 0;

        /// <summary>
        ///     连接类型
        /// </summary>
        public ModbusConnectionType ConnectionType { get; set; } = ModbusConnectionType.Tcp;

        /// <summary>
        ///     端格式
        /// </summary>
        public Endian Endian { get; set; } = Endian.BigEndianLsb;

        /// <summary>
        ///     多寄存器数值字序（ABCD / BADC / CDAB / DCBA）。
        ///     为 <c>null</c> 时按 <see cref="Endian" /> 推导（大端族 → ABCD，小端族 → DCBA）。
        /// </summary>
        public ModbusDataFormat? DataFormat { get; set; }

        /// <summary>
        ///     地址基址：<c>true</c>（默认）= 地址从 0 开始，原样上线；<c>false</c> = 地址从 1 开始，下发前减 1。
        /// </summary>
        /// <remarks>
        ///     与 HSL <c>ModbusTcpNet.AddressStartWithZero</c> 同构（HSL 默认也是 <c>true</c>）。
        ///     置 <c>false</c> 时地址必须是 1..65536（逻辑值），映射到线上 0..65535。
        /// </remarks>
        public bool AddressStartWithZero { get; set; } = true;

        /// <summary>
        ///     地址组合器最大数量
        /// </summary>
        public int AddressCombinerMaxCount { get; set; } = 100;

        /// <summary>
        ///     单次读取数量超协议上限（位区 2000 / 寄存器区 125）时是否自动分片。
        /// </summary>
        /// <remarks>
        ///     默认 <c>false</c> = fail-fast：<see cref="ModbusDevice.ReadAsync" /> 返回
        ///     <see cref="ErrorCode.InvalidParameter" /> 且**不发帧**（改造前是照发非法帧）；
        ///     置 <c>true</c> 时按协议上限切片顺序读取，再把各片载荷按地址序拼回同一块统一切片。
        /// </remarks>
        public bool SplitOversizedReads { get; set; }

        /// <summary>
        ///     寄存器区读取分批长度（默认 <see cref="ModbusProtocolLimits.MaxRegisterReadQuantity" /> = 125）。
        /// </summary>
        /// <remarks>
        ///     对等 HSL <c>WordReadBatchLength</c>（其默认 120），用于把一部分对单帧长度更敏感的设备
        ///     压到更小的批次。本值只能**收紧**：构造 <see cref="ModbusDevice" /> 时 clamp 到 [1, 125]，
        ///     位区不受本旋钮影响（恒按规范上限 2000 切片）。
        /// </remarks>
        public int RegisterReadBatchLength { get; set; } = ModbusProtocolLimits.MaxRegisterReadQuantity;

        /// <summary>
        ///     TCP 传输配置
        /// </summary>
        public TcpTransportOptions? TcpOptions { get; set; }

        /// <summary>
        ///     串口传输配置
        /// </summary>
        public ComTransportOptions? ComOptions { get; set; }

        /// <summary>
        ///     UDP 传输配置
        /// </summary>
        public UdpTransportOptions? UdpOptions { get; set; }
    }
}
