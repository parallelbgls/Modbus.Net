namespace Transport.Modbus.Server
{
    /// <summary>
    ///     从站侧的「地址窗口闸门」：判断一条请求的地址窗口是否允许被应答。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         存在的理由：真实的 ModSim32 从站**只应答它已定义文档覆盖的区间**，其余地址一律回
    ///         异常 02（ILLEGAL_DATA_ADDRESS）—— 字节级实测：`FC03 addr=598` → `01 83 02`，
    ///         `addr=599..603` 正常，`addr=604` → `01 83 02`。
    ///         三个服务端（TCP / RTU / ASCII）默认没有这个概念（缺省地址返回 0），所以这里做成
    ///         **可选注入**：不给策略就完全保持既有行为，给了才裁剪。
    ///     </para>
    ///     <para>
    ///         🔴 只在标准读写功能码上生效（FC01–06、0F、10）—— 这些 PDU 的「起始地址 + 数量」位置是
    ///         协议固定的；其它功能码（自定义/FIFO/文件记录）语义各异，不在本闸门的判断范围，
    ///         <see cref="IsServed"/> 不会被调用。
    ///     </para>
    /// </remarks>
    public interface IModbusAddressPolicy
    {
        /// <summary>
        ///     该请求是否在服务范围内。返回 <c>false</c> 时服务端回
        ///     <c>fc|0x80</c> + <c>0x02</c>（ILLEGAL_DATA_ADDRESS）。
        /// </summary>
        /// <param name="functionCode">功能码（01–06、0F、10）。</param>
        /// <param name="startAddress">PDU 里的零基起始地址。</param>
        /// <param name="quantity">请求点数；单点写（05/06）恒为 1。</param>
        bool IsServed(byte functionCode, int startAddress, int quantity);
    }
}
