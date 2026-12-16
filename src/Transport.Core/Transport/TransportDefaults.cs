namespace Transport
{
    /// <summary>
    ///     传输层共享默认值与归一化规则。
    /// </summary>
    /// <remarks>
    ///     这些 helper 存在的唯一理由是**消除跨传输实现的漂移**。上游 PLC4X 正是栽在这里：
    ///     <c>UdpTransportInstance</c> L80-82 内联写了
    ///     <c>receiveBufferSize &gt; 0 ? configured : DEFAULT_BUFFER_SIZE</c>（正确），
    ///     而 <c>TcpTransportInstance</c> L74 直接 <c>new RingBuffer(configuration.receiveBufferSize)</c>
    ///     （**漏了守卫**）—— 于是同一份文档承诺的 "0 uses system default" 在 TCP 上会抛
    ///     <c>IllegalArgumentException("Capacity must be greater than zero")</c>。
    ///     已核查该路径上游零测试覆盖（所有构造级测试都显式设 81920）。
    ///     把规则收进一个方法后，三个传输不可能再各写一遍、各漏一遍。
    /// </remarks>
    public static class TransportDefaults
    {
        /// <summary>
        ///     <c>ITransport.ReceiveCapacity</c> 的接口默认值（65536）。
        /// </summary>
        /// <remarks>
        ///     ⚠️ **有意不取 <see cref="int.MaxValue" />**。上游
        ///     <c>TransportInstance.getReceiveCapacity()</c> 的默认实现返回
        ///     <c>Integer.MAX_VALUE</c>，而 serial transport **未覆写它**
        ///     （实测 <c>grep -c getReceiveCapacity SerialTransportInstance.java</c> = 0），
        ///     于是它有 65536 的 ringBuffer，上界防护对串口却**实际失效**——
        ///     任何实现忘记覆写都会静默失去防护。
        ///     取有限的保守值后，忘记覆写的实现仍受保护（宁可偶尔误判"装不下"，
        ///     也不要静默永久等待）。65536 同时满足：是 2 的幂、等于上游 serial 的
        ///     <c>DEFAULT_BUFFER_SIZE</c>、且大于所有已知协议的单帧上界
        ///     （Modbus TCP ADU 上界 260；两字节长度字段协议上界 65535，本值两者都覆盖）。
        /// </remarks>
        public const int DefaultReceiveCapacity = 65536;

        /// <summary>TCP 传输的接收容量默认值（上游 <c>TcpTransportInstance.DEFAULT_BUFFER_SIZE</c> L56）。</summary>
        public const int TcpReceiveCapacity = 81920;

        /// <summary>
        ///     UDP 传输的接收容量默认值（上游 <c>UdpTransportConfiguration.maxPacketSize</c> L60）。
        /// </summary>
        /// <remarks>
        ///     65507 = IPv4 UDP 最大载荷（65535 − 8 UDP 头 − 20 IP 头）。UDP 数据报是原子的：
        ///     一次 <c>ReceiveAsync</c> 必然返回完整一帧，故这里的语义是"单帧上界声明"，
        ///     而非 TCP 那样的累积缓冲容量。上游 L85-86 取
        ///     <c>max(receiveBufferSize, maxPacketSize)</c> 得到同一个数。
        /// </remarks>
        public const int UdpReceiveCapacity = 65507;

        /// <summary>
        ///     串口传输的接收容量默认值（上游 <c>SerialTransportInstance.DEFAULT_BUFFER_SIZE</c> L55）。
        /// </summary>
        public const int ComReceiveCapacity = 65536;

        /// <summary>
        ///     归一化用户配置的接收缓冲尺寸：<c>&lt;= 0</c> 表示"用本传输的默认值"，
        ///     对标上游 <c>@Description("... 0 uses system default.")</c> 的**承诺**
        ///     （上游只有 UDP 兑现了它）。
        /// </summary>
        /// <param name="configured">用户配置值；&lt;= 0 表示未指定</param>
        /// <param name="transportDefault">该传输的默认容量</param>
        /// <returns>始终 <c>&gt; 0</c>：容量为 0 会让接收循环 <c>read(0)</c> 消费零字节而活锁</returns>
        public static int NormalizeReceiveBufferSize(int configured, int transportDefault) =>
            configured > 0 ? configured : transportDefault;
    }
}
