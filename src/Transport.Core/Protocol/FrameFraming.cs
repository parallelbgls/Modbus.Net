namespace Transport
{
    /// <summary>
    ///     三态成帧协议的哨兵值，对齐上游 PLC4X
    ///     <c>MessageCodecBase.NEED_MORE_DATA / DESYNCHRONIZED</c>
    ///     （<c>plc4j/spi/drivers/.../MessageCodecBase.java</c> L64/L72）。
    /// </summary>
    /// <remarks>
    ///     <see cref="IProtocolCodec.GetFrameLength" /> 的返回值是三态的：
    ///     <list type="bullet">
    ///         <item>
    ///             <see cref="NeedMoreData" /> — 长度字段本身还没到齐，**算不出**帧长。
    ///             调用方必须原样保留缓冲、不消费任何字节、继续等待。
    ///         </item>
    ///         <item>
    ///             <see cref="Desynchronized" /> — 这些字节不构成消息开头。调用方按
    ///             <see cref="FramingFailureMode" /> 决定抛错还是重同步。
    ///         </item>
    ///         <item>
    ///             正数 — 整帧总长（**含帧头**）。注意：此值可能大于当前已到达的字节数，
    ///             这是**有意的**——上游把"够不够"交给接收循环判断
    ///             （<c>if (availableBytes &lt; totalMessageSize) return;</c>），
    ///             因为只有拿到声明的长度，调用方才能做
    ///             <c>getReceiveCapacity()</c> 上界校验。若在此处折叠成
    ///             <see cref="NeedMoreData" />，对端声称一个我方缓冲永远装不下的长度时
    ///             会静默永久等待——上游的同一修复
    ///             ("a length the transport can never hold is not worth waiting for") 修的正是这个。
    ///         </item>
    ///     </list>
    ///     任何 <c>&lt;= </c><see cref="Desynchronized" /> 的返回值都按失步处理（上游 L153 同规则）。
    /// </remarks>
    public static class FrameFraming
    {
        /// <summary>
        ///     帧头不足以定长 → 再等，不消费任何字节。对应上游 <c>NEED_MORE_DATA</c>。
        /// </summary>
        public const int NeedMoreData = -1;

        /// <summary>
        ///     这些字节不是消息开头 → 重同步。对应上游 <c>DESYNCHRONIZED</c>。
        /// </summary>
        public const int Desynchronized = -2;
    }
}
