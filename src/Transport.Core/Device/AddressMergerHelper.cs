namespace Transport
{

    /// <summary>
    ///     AddressMerger 共享工具方法。
    /// </summary>
    internal static class AddressMergerHelper
    {
        /// <summary>
        ///     计算一个 AddressDescriptor 消耗的地址单元数（寄存器区 = 寄存器数，线圈区 = 线圈数）。
        /// </summary>
        /// <remarks>
        ///     寄存器区（3X/4X）：<see cref="GetRegisterCount(AddressDescriptor)" />。
        ///     线圈/离散区（0X/1X）：每个元素占 1 个线圈地址。
        /// </remarks>
        public static int GetElementCount(AddressDescriptor addr, string area)
        {
            bool isRegisterArea = area is "3X" or "4X";

            if (!isRegisterArea)
                return Math.Max(1, addr.Count);

            return GetRegisterCount(addr);
        }

        /// <summary>
        ///     计算一个寄存器区地址描述符占用的寄存器数量 —— **读取数量的唯一口径**。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         合并侧（<see cref="AutoAddressMerger" /> 等产出的 ReadPlan.Quantity）与提取侧
        ///         （<c>ModbusDevice.SliceAndExtract</c> 的切片字节数）必须共用本方法：
        ///         两处各算一套是「请求 qty=2 却按 8 字节切片」这类越界缺陷的成因。
        ///     </para>
        ///     <para>
        ///         规则：单个元素占 <c>ceil(元素字节 / 2)</c> 个寄存器，总数再乘 <c>Count</c>。
        ///         <see cref="DataType.String" /> / <see cref="DataType.Bytes" /> 没有元素字节宽度，
        ///         <c>Count</c> 直接就是寄存器数（与 HSL <c>Read(address, length)</c> 的字长度语义一致）。
        ///     </para>
        /// </remarks>
        public static int GetRegisterCount(AddressDescriptor addr)
        {
            int count = Math.Max(1, addr.Count);

            if (!addr.DataType.IsFixedSize())
                return count;

            int registersPerElement = (addr.DataType.GetByteSize() + 1) / 2;
            return count * registersPerElement;
        }
    }
}
