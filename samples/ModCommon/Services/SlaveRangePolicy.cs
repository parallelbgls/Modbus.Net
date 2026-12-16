using ModCommon.Models;
using Transport.Modbus.Server;

namespace ModCommon.Services
{
    /// <summary>
    ///     从站的一个「文档区间」：点类型 + 从站号 + 零基区间 <c>[Start, Start + Length)</c>。
    /// </summary>
    /// <remarks>
    ///     ModSim32 的多区域 = 多文档，每个文档只描述一个区块；起址 = `Address`（one-based）− 1，
    ///     填 0000 时钳到 0（<c>docs/modscansim-parity.md</c> §7）。
    /// </remarks>
    public readonly record struct SlaveRange(PointType PointType, int DeviceId, int Start, int Length)
    {
        /// <summary>区间右端（不含）。</summary>
        public int End => Start + Length;

        /// <summary>请求窗口 <c>[address, address + quantity)</c> 是否整段落在本区间内。</summary>
        public bool Contains(int address, int quantity) =>
            quantity > 0 && address >= Start && address + quantity <= End;
    }

    /// <summary>
    ///     ModSim32 从站应答裁剪：**只应答所有已打开文档区间的并集**，其余地址回异常 02。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         实测口径（§7）：文档 `Address=0600 / Length=5` ⇒ wire 598 EXC │ 599..603 OK │ 604 EXC；
    ///         两个文档 `0100/100` + `0300/100` ⇒ 199 与 298 都回异常 02（两文档之间的空洞不服务）。
    ///     </para>
    ///     <para>
    ///         功能码映射：01/05/0F → 线圈，02 → 离散输入，03/06/10 → 保持寄存器，04 → 输入寄存器。
    ///         **没有对应文档的功能码一律拒**（例如只开 holding 文档时 FC01 回 <c>01 81 02</c>）；
    ///         非标准功能码返回 <c>false</c>，即不服务。
    ///     </para>
    ///     <para>
    ///         线程安全：<see cref="Update"/> 换掉整个数组引用，读路径只读快照，可被服务端工作线程并发调用。
    ///     </para>
    /// </remarks>
    public sealed class SlaveRangePolicy : IModbusAddressPolicy
    {
        private SlaveRange[] _ranges = [];

        /// <summary>当前文档区间快照（诊断/测试用）。</summary>
        public IReadOnlyList<SlaveRange> Ranges => Volatile.Read(ref _ranges);

        /// <summary>用当前打开的文档重建区间集合（整体替换）。</summary>
        public void Update(IEnumerable<SlaveRange> ranges) =>
            Volatile.Write(ref _ranges, ranges is null ? [] : [.. ranges]);

        /// <inheritdoc />
        public bool IsServed(byte functionCode, int startAddress, int quantity) =>
            IsServedCore(null, functionCode, startAddress, quantity);

        /// <summary>
        ///     带从站号判定：只有 <c>DeviceId</c> 相同的文档才服务该请求。
        /// </summary>
        public bool IsServed(int deviceId, byte functionCode, int startAddress, int quantity) =>
            IsServedCore(deviceId, functionCode, startAddress, quantity);

        /// <summary>
        ///     ModSim32 参考件 A18 实测的请求闸门：
        ///     <list type="bullet">
        ///         <item>unit == 0 或任一文档的 <c>DeviceId</c> 命中 ⇒ 才继续；否则一律视为不服务（回异常 02，</item>
        ///         <item>与地址/数量无关 —— 且 83 02 优先于 qty=0 的空数据应答）；</item>
        ///         <item>qty == 0 且 unit 合法 ⇒ 放行（参考件回 <c>03 00</c> 正常空数据）；</item>
        ///         <item>其余标准读写功能码按该 unit 的文档区间并集（unit=0）或该 unit 自己的文档判定；</item>
        ///         <item>非区间原语功能码（FC07/08/16/20…）不套区间策略，直接放行。</item>
        ///     </list>
        /// </summary>
        public bool IsRequestServed(byte unitId, byte functionCode, int startAddress, int quantity)
        {
            if (unitId != 0 && !HasDocumentForDevice(unitId)) return false;
            if (quantity <= 0) return true;
            if (!IsWindowFunctionCode(functionCode)) return true;
            return unitId == 0
                ? IsServed(functionCode, startAddress, quantity)
                : IsServed(unitId, functionCode, startAddress, quantity);
        }

        /// <summary>是否至少有一个文档属于该 <c>DeviceId</c>。</summary>
        private bool HasDocumentForDevice(byte deviceId)
        {
            foreach (SlaveRange range in Volatile.Read(ref _ranges))
            {
                if (range.DeviceId == deviceId) return true;
            }

            return false;
        }

        /// <summary>套用文档区间策略的标准读写功能码（与 <c>IModbusAddressPolicy</c> 的范围一致）。</summary>
        private static bool IsWindowFunctionCode(byte functionCode) => functionCode switch
        {
            0x01 or 0x02 or 0x03 or 0x04 or 0x05 or 0x06 or 0x0F or 0x10 => true,
            _ => false,
        };

        private bool IsServedCore(int? deviceId, byte functionCode, int startAddress, int quantity)
        {
            if (quantity <= 0) return false;

            PointType? area = MapFunctionCode(functionCode);
            if (area is null) return false;

            foreach (SlaveRange range in Volatile.Read(ref _ranges))
            {
                if (range.PointType != area) continue;
                if (deviceId is not null && range.DeviceId != deviceId) continue;
                if (range.Contains(startAddress, quantity)) return true;
            }

            return false;
        }

        /// <summary>功能码 → 数据区；读写同一区的功能码归到同一个 <see cref="PointType"/>。</summary>
        private static PointType? MapFunctionCode(byte functionCode) => functionCode switch
        {
            0x01 or 0x05 or 0x0F => PointType.CoilStatus,
            0x02 => PointType.InputStatus,
            0x03 or 0x06 or 0x10 => PointType.HoldingRegister,
            0x04 => PointType.InputRegister,
            _ => null,
        };
    }
}
