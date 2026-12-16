namespace Transport.Modbus
{

    /// <summary>
    ///     Modbus 地址区域（Area）词法白名单。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         仓内唯一合法词法：<c>0X</c> 线圈 / <c>1X</c> 离散输入 / <c>3X</c> 输入寄存器 /
    ///         <c>4X</c> 保持寄存器。解析大小写不敏感、忽略两端空白，但不接受任何别名
    ///         （<c>COIL</c> / <c>coil</c> / <c>HR</c> / <c>holdingRegisters</c> / <c>0L</c> / 空串）。
    ///     </para>
    ///     <para>
    ///         🔴 不存在「默认当保持寄存器」的回落路径：非白名单输入一律
    ///         <see cref="TransportException" />（<see cref="ErrorCode.InvalidParameter" />）。
    ///         历史行为（两处 switch 落 <c>_ =&gt; 0x03</c>）会把任意拼写静默发成 FC03 且返回成功，
    ///         把客户的错地址读成「某个保持寄存器」的数据 —— 静默错读比失败危险得多。
    ///     </para>
    /// </remarks>
    internal static class ModbusArea
    {
        /// <summary>线圈（读写：FC01 / FC05 / FC15）。</summary>
        internal const string Coil = "0X";

        /// <summary>离散输入（只读：FC02）。</summary>
        internal const string DiscreteInput = "1X";

        /// <summary>输入寄存器（只读：FC04）。</summary>
        internal const string InputRegister = "3X";

        /// <summary>保持寄存器（读写：FC03 / FC06 / FC16）。</summary>
        internal const string HoldingRegister = "4X";

        /// <summary>
        ///     把区域字符串规范为白名单大写形式。
        /// </summary>
        /// <exception cref="TransportException">输入不在白名单内（<see cref="ErrorCode.InvalidParameter" />）。</exception>
        internal static string Normalize(string? area)
        {
            string normalized = (area ?? string.Empty).Trim().ToUpperInvariant();

            if (normalized is Coil or DiscreteInput or InputRegister or HoldingRegister)
            {
                return normalized;
            }

            throw new TransportException(ErrorCode.InvalidParameter,
                $"Unsupported Modbus area '{area}'. Supported areas: {Coil} (coils), {DiscreteInput} (discrete inputs), " +
                $"{InputRegister} (input registers), {HoldingRegister} (holding registers). Aliases are not accepted.");
        }

        /// <summary>是否为寄存器区（<c>3X</c> / <c>4X</c>：地址单位 = 16 位寄存器）。</summary>
        internal static bool IsRegister(string? area)
        {
            string normalized = Normalize(area);
            return normalized is InputRegister or HoldingRegister;
        }

        /// <summary>是否为位区（<c>0X</c> / <c>1X</c>：地址单位 = 单个位）。</summary>
        internal static bool IsBitArea(string? area)
        {
            string normalized = Normalize(area);
            return normalized is Coil or DiscreteInput;
        }

        /// <summary>该区是否可写（Modbus 无写离散输入 / 输入寄存器的功能码）。</summary>
        internal static bool IsWritable(string? area)
        {
            string normalized = Normalize(area);
            return normalized is Coil or HoldingRegister;
        }

        /// <summary>读取功能码：<c>0X</c>→FC01、<c>1X</c>→FC02、<c>3X</c>→FC04、<c>4X</c>→FC03。</summary>
        internal static byte ReadFunctionCode(string? area)
        {
            return Normalize(area) switch
            {
                Coil => 0x01,
                DiscreteInput => 0x02,
                InputRegister => 0x04,
                HoldingRegister => 0x03,
                _ => throw new TransportException(ErrorCode.InvalidParameter,
                    $"Unsupported Modbus area '{area}'.")
            };
        }
    }
}
