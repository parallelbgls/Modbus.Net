namespace Transport
{

    /// <summary>
    ///     协议响应
    /// </summary>
    public class ProtocolResponse
    {
        /// <summary>
        ///     是否成功
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        ///     错误码（协议级错误）
        /// </summary>
        public byte ErrorCode { get; set; }

        /// <summary>
        ///     响应数据（彻底版零分配）：由 <c>byte[]?</c> 改为
        ///     <see cref="Memory{T}"/>?——codec 解码产出可交出池化缓冲/入参数组的切片视图，
        ///     调用方按需 <c>.Span</c> 零拷贝消费或 <c>.ToArray()</c> 物化持有。
        ///     <para>
        ///         ⚠️ 赋值侧 <c>byte[]</c> → <see cref="Memory{T}"/> 是隐式转换（既有
        ///         <c>Data = someArray</c> 初始化器零改动）；消费侧若需长期持有
        ///         （如存入 <c>DataValue.RawValue</c>）且来源可能是池化/复用缓冲，
        ///         必须 <c>.ToArray()</c> 物化——与 <c>FrameReader</c> 交付 owned 副本
        ///         是同一条 use-after-return 纪律。
        ///     </para>
        /// </summary>
        public Memory<byte>? Data { get; set; }

        /// <summary>
        ///     扩展信息
        /// </summary>
        public Dictionary<string, object>? Extensions { get; set; }
    }
}
