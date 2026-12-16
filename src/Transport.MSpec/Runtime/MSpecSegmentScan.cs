namespace Transport.MSpec.Runtime
{
    /// <summary>
    ///     帧面 <c>stuff</c> 原语的**字节扫描原语**（去填充 + 终止符定位）—— 引擎与编译式通道的
    ///     唯一事实源。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么单独坐一层：同一条判据有两个消费者 ——
    ///         <c>历史引擎</c> 的帧面分部（对象语义、走 <see cref="ParseContext" />）
    ///         与生成代码（<c>ref struct</c> 游标 + span，零解释器）。两边若各写一份「成对 escape 不算
    ///         终止符」的循环，就是「成帧与解码两套口径」的经典分叉 —— 一旦某侧漏掉 <c>10 10</c>
    ///         折叠，线上字节会被当逻辑字节解出来且**不报错**（静默错解）。
    ///     </para>
    ///     <para>
    ///         判据（ADR 侧 <c>stuff</c> 原语定义）：逐字节走，遇 <paramref name="escape" /> 且
    ///         其后紧跟同一个字节 = 填充对（跳过两个，它绝不可能是终止符）；否则做终止符整串比较。
    ///     </para>
    /// </remarks>
    public static class MSpecSegmentScan
    {
        /// <summary>
        ///     在缓冲里找填充段终止符的起点（绝对下标，相对 <paramref name="buffer" /> 起点）。
        /// </summary>
        /// <param name="buffer">判定窗口（长度即有效字节数 —— 池化缓冲的脏尾不得进来）。</param>
        /// <param name="start">扫描起点（通常 = 段的第一个线上字节）。</param>
        /// <param name="escape">填充字节（语料 <c>stuff='0x10'</c>）。</param>
        /// <param name="terminator">终止字节序列（语料 <c>stuffTerminator='"10 03"'</c>）。</param>
        /// <returns>终止符首字节的下标；未找到返回 -1（帧不完整）。</returns>
        public static int IndexOfEscapedTerminator(ReadOnlySpan<byte> buffer, int start, byte escape, ReadOnlySpan<byte> terminator)
        {
            for (int i = start; i < buffer.Length; i++)
            {
                if (buffer[i] == escape && i + 1 < buffer.Length && buffer[i + 1] == escape)
                {
                    // 填充对：两个字节都是逻辑字节 0x10 的线上形态，绝不可能开启终止符。
                    i++;
                    continue;
                }

                if (i + terminator.Length > buffer.Length)
                {
                    return -1;
                }

                bool match = true;
                for (int j = 0; j < terminator.Length; j++)
                {
                    if (buffer[i + j] != terminator[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        ///     去填充：成对的 <c>escape escape</c> 折回单个 <c>escape</c>（终止符已排除在外，
        ///     调用方传的是终止符之前的线上字节）。
        /// </summary>
        /// <param name="wire">线上字节段（不含终止符）。</param>
        /// <param name="escape">填充字节（语料 <c>stuff='0x10'</c>）。</param>
        /// <returns>逻辑字节（未填充形态）。</returns>
        public static byte[] UnstuffSegment(ReadOnlySpan<byte> wire, byte escape)
        {
            List<byte> logical = new(wire.Length);
            for (int i = 0; i < wire.Length; i++)
            {
                logical.Add(wire[i]);
                if (wire[i] == escape && i + 1 < wire.Length && wire[i + 1] == escape)
                {
                    i++;
                }
            }

            return logical.ToArray();
        }
    }
}
