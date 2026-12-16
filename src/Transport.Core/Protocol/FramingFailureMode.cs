namespace Transport
{
    /// <summary>
    ///     帧畸形（失步）时的处理模式 —— 用户决策第 3 项：
    ///     「Transport 采用畸形即报错和失步重同步双模式，**默认畸形即报错**」。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         上游 PLC4X 把 <see cref="Resynchronize" /> 硬编码为唯一行为
    ///         （<c>MessageCodecBase.resynchronize()</c> L102-105、
    ///         上游 transport 实例的 <c>resynchronize(int)</c> L298-311）。
    ///         Transport 保留 <see cref="Throw" /> 为**默认**是一处有意的偏离，理由：
    ///         工控主站一问一答场景下，静默重同步会掩盖接线错误、波特率不匹配、
    ///         从站地址写错这类配置故障，让问题表现为"读不到数据"而非明确报错，
    ///         现场排障成本远高于一次断链。
    ///     </para>
    ///     <para>
    ///         两种模式共用同一套三态判定（<see cref="IProtocolCodec.GetFrameLength" />），
    ///         仅在判定为 <see cref="FrameFraming.Desynchronized" />、帧长超出
    ///         <c>ITransport.ReceiveCapacity</c>、或帧长不可能（&lt; 最小帧头）时分叉。
    ///     </para>
    /// </remarks>
    public enum FramingFailureMode
    {
        /// <summary>
        ///     畸形即报错（**默认**）：抛 <see cref="TransportException" />，断链语义。
        ///     异常信息须含前导字节的 hex，便于现场用抓包工具比对。
        /// </summary>
        Throw = 0,

        /// <summary>
        ///     失步重同步：丢弃无法成帧的前导字节后重试（上游 PLC4X 行为）。
        ///     <para>
        ///         丢弃策略取决于 codec 是否提供 magic 钩子：
        ///         <list type="bullet">
        ///             <item>
        ///                 无 magic → 丢 1 字节。上游注释：*"one byte is enough to guarantee
        ///                 the receive cycle always moves"*（保证循环必定前进，防活锁）。
        ///             </item>
        ///             <item>
        ///                 有 magic → 扫描跳到下一个 magic，
        ///                 并**保留末尾 1 字节**（要找的 magic 可能跨越已到达/未到达边界）。
        ///                 上游注释明确说明逐字节丢在这里不够用：*"Stepping through
        ///                 03 00 00 00 one byte at a time lands on 00 00 03 00, which reads as
        ///                 a length of 768 and leaves us waiting for bytes that were never coming."*
        ///             </item>
        ///         </list>
        ///     </para>
        /// </summary>
        Resynchronize = 1
    }
}
