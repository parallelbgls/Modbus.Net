using System.Runtime.InteropServices;

namespace Transport
{
    /// <summary>
    ///     codec 层 <see cref="ReadOnlyMemory{T}" /> → <see cref="byte" />[]
    ///     的物化策略，集中一处实现（接口 DIM 与 MSpecProtocolCodec 共用）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         两条路径：
    ///     </para>
    ///     <list type="bullet">
    ///         <item>
    ///             <b>零拷贝快路径</b>——当 ROM 恰好整体包裹一个数组
    ///             （offset == 0 且 count == array.Length）时直接交出**同一数组实例**。
    ///             这是安全的：解码侧（<c>ParseContext</c> 及其 6 处 Buffer 消费点）
    ///             全程只读，且与既有 <c>Decode(byte[])</c> 收到同一数组的行为完全一致。
    ///         </item>
    ///         <item>
    ///             <b>切片复制</b>——ROM 是大数组的一段（<c>ArrayPool</c> 池化缓冲的
    ///             典型形态）时，复制出**长度正好等于 count** 的新数组。必须复制：
    ///             解码逻辑依赖 <c>Buffer.Length</c> 推断帧长（例如
    ///             上游生成的 helper 用 <c>context.Buffer.Length - initialPos - NoTrailingBytes</c>
    ///             计算数据单元长度），把整个池化数组交进去会让帧边界算错。
    ///         </item>
    ///     </list>
    /// </remarks>
    public static class CodecMemoryHelper
    {
        /// <summary>
        ///     把 <see cref="ReadOnlyMemory{T}" /> 物化为 <see cref="byte" />[]：
        ///     整体包裹时零拷贝返回原数组，否则返回精确长度的副本。
        /// </summary>
        /// <param name="data">待解码的帧数据（可以是池化缓冲的切片）</param>
        /// <returns>可直接交给 <c>Decode(byte[])</c> 的数组</returns>
        public static byte[] ToArray(ReadOnlyMemory<byte> data)
        {
            if (MemoryMarshal.TryGetArray(data, out ArraySegment<byte> segment)
                && segment.Offset == 0
                && segment.Count == segment.Array!.Length)
            {
                return segment.Array;
            }

            return data.ToArray();
        }
    }
}
