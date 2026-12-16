namespace Transport
{

    /// <summary>
    ///     地址合并策略 —— 将一组 AddressDescriptor 分组为若干个大块读取计划。
    /// </summary>
    /// <remarks>
    ///     对标 PLC4X 的 Optimizer 模式：
    ///     <list type="bullet">
    ///         <item>自动合并：将同一 Area 内落入 PDU 窗口的地址合并为一次大块读取。</item>
    ///         <item>手动合并：按用户显式声明的固定区域分组。</item>
    ///     </list>
    ///     AddressDescriptor 本身不含任何合并元数据，策略完全由实现决定。
    /// </remarks>
    public interface IAddressMerger
    {
        /// <summary>
        ///     将业务地址列表合并为读取计划。
        /// </summary>
        /// <param name="addresses">原始地址描述符列表</param>
        /// <returns>
        ///     每个 ReadPlan 代表一次大块读取请求，
        ///     内含合并后的起止地址和该块涵盖的所有原始 AddressDescriptor。
        /// </returns>
        IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses);
    }
}
