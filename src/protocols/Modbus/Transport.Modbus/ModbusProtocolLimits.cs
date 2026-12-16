namespace Transport.Modbus
{

    /// <summary>
    ///     Modbus 请求侧数量上限（协议规范值，仓内单一来源）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Modbus 规范对单次读取数量给出硬上限：位区（FC01/FC02）2000 个、寄存器区
    ///         （FC03/FC04）125 个。超限的请求帧在线上是非法的（从站按 Illegal Data Value 拒绝，
    ///         或更糟：静默截断）。
    ///     </para>
    ///     <para>
    ///         🔴 客户端守卫（<see cref="ModbusDevice" /> 的读计划裁剪）与服务端校验
    ///         （<c>ModbusPduHandler</c> 的 quantity 范围检查）**共用本类**，
    ///         不得在两处各写一份字面量 —— 两处各写是同一个数会随一处改动而分叉的经典来源。
    ///     </para>
    /// </remarks>
    public static class ModbusProtocolLimits
    {
        /// <summary>
        ///     位区（0X/1X，FC01/FC02）单次读取的最大数量。
        /// </summary>
        public const int MaxBitReadQuantity = 2000;

        /// <summary>
        ///     寄存器区（3X/4X，FC03/FC04）单次读取的最大寄存器数。
        /// </summary>
        public const int MaxRegisterReadQuantity = 125;

        /// <summary>
        ///     判断区域是否属于位区（0X 线圈 / 1X 离散输入）。
        /// </summary>
        /// <param name="area">地址区域（大小写不敏感）</param>
        /// <remarks>
        ///     判别口径与 <see cref="ModbusDevice" /> 的功能码映射一致：只有 0X/1X 走 FC01/FC02，
        ///     其余（含未知区域的 FC03 默认分支）按寄存器区处理。
        /// </remarks>
        public static bool IsBitArea(string area) => area.ToUpperInvariant() is "0X" or "1X";

        /// <summary>
        ///     取得某区域单次读取的协议上限（位区 2000 / 寄存器区 125）。
        /// </summary>
        /// <param name="area">地址区域（大小写不敏感）</param>
        public static int GetMaxReadQuantity(string area) =>
            IsBitArea(area) ? MaxBitReadQuantity : MaxRegisterReadQuantity;
    }
}
