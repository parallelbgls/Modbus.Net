namespace Transport.Modbus.Configuration
{

    /// <summary>
    ///     多寄存器数值（32/64 位整数与浮点）在 Modbus 寄存器中的字节/字排列。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         四个成员对齐 HSL <c>HslCommunication.Core.DataFormat</c> 的 ABCD / BADC / CDAB / DCBA
    ///         四模式（实现基准 <c>RegularByteTransform.ByteTransDataFormat4/8</c>）：排列由两级正交规则
    ///         决定 —— <b>字序</b>（16 位寄存器之间谁在高位）与 <b>字内字节序</b>（单个 16 位寄存器内两字节谁在前）。
    ///     </para>
    ///     <para>
    ///         16 位类型只有一级规则可用，故 <see cref="BigEndian" /> 与 <see cref="MidLittleEndian" />
    ///         等价（字序反转对单字无意义），<see cref="MidBigEndian" /> 与 <see cref="LittleEndian" />
    ///         等价（同为字内字节交换）—— 与 HSL 的 <c>ByteTransDataFormat2</c> 分支一致。
    ///     </para>
    /// </remarks>
    public enum ModbusDataFormat
    {
        /// <summary>AB CD —— 字序高字在前、字内字节按顺序（整体大端）。对应 HSL <c>ABCD</c>。</summary>
        BigEndian,

        /// <summary>BA DC —— 字序高字在前、字内字节交换。对应 HSL <c>BADC</c>。</summary>
        MidBigEndian,

        /// <summary>CD AB —— 字序反转（字交换）、字内字节按顺序。对应 HSL <c>CDAB</c>。</summary>
        MidLittleEndian,

        /// <summary>DC BA —— 字序反转 + 字内字节交换（整体小端）。对应 HSL <c>DCBA</c>。</summary>
        LittleEndian
    }
}
