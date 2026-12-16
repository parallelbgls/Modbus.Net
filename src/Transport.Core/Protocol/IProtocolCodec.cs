namespace Transport
{

    /// <summary>
    ///     协议编解码器，负责将业务请求编码为字节流、将字节流解码为业务响应
    /// </summary>
    public interface IProtocolCodec
    {
        /// <summary>
        ///     协议名称（如 "ModbusTcp"、"ModbusRtu"）
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        ///     将协议请求编码为待发送的字节流
        /// </summary>
        byte[] Encode(ProtocolRequest request);

        /// <summary>
        ///     请求上下文钩子：在 <c>FrameReader.SendAndReceiveFrameAsync</c> 于
        ///     <c>SendAsync</c> **之前**调用，把本次事务的请求帧交给 codec —— 解锁「响应定帧
        ///     依赖请求帧」的协议（响应内容长 = <c>SendBytes[12]*256+
        ///     SendBytes[13]</c>，或按 subheader 0x80/0x81 分支读 <c>SendBytes[10]</c>）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         默认接口方法（no-op）：既有实现零改动可编译（DIM 约束，C# 8+ /
        ///         net8.0+ 双 TFM 均支持）。需要请求上下文的 codec 覆写它，把请求帧存进
        ///         实例字段，供 <see cref="GetFrameLength" /> 判定响应帧长时使用。
        ///     </para>
        ///     <para>
        ///         线程约定：调用发生在 FrameReader 的事务锁内（发送前），与后续
        ///         <see cref="GetFrameLength" /> 调用同一事务 —— 实现类无需自行加锁，
        ///         但不得跨事务假设 <paramref name="request" /> 仍然有效（每事务更新）。
        ///         纯接收路径（<c>ReadFrameAsync</c>）不调用本钩子：无请求上下文可设。
        ///     </para>
        /// </remarks>
        /// <param name="request">本次事务即将发送的请求帧（codec.Encode 产物）</param>
        void SetPendingRequest(ReadOnlyMemory<byte> request)
        {
        }

        /// <summary>
        ///     将接收到的字节流解码为协议响应
        /// </summary>
        ProtocolResponse Decode(byte[] data);

        /// <summary>
        ///     将接收到的字节流解码为协议响应，Memory 路径——调用方可直接交出
        ///     <c>ArrayPool</c> 池化缓冲的切片，免 <c>ToArray()</c> 中转。
        ///     默认实现桥接到 <see cref="Decode(byte[])" />：ROM 整体包裹数组时零拷贝直传，
        ///     是切片时复制出精确长度副本（见 <see cref="CodecMemoryHelper.ToArray" />）。
        ///     实现类可原生覆盖以避免物化。
        /// </summary>
        /// <param name="data">待解码的帧数据（可为池化缓冲切片）</param>
        ProtocolResponse Decode(ReadOnlyMemory<byte> data) => Decode(CodecMemoryHelper.ToArray(data));

        /// <summary>
        ///     验证接收到的字节流是否完整（帧边界检测）
        /// </summary>
        FrameCheckResult CheckFrame(byte[] buffer, int offset, int length);

        /// <summary>
        ///     判定一帧所需的最少字节数 —— 对齐上游 <c>MessageCodecBase.getMinimumHeaderSize()</c>。
        ///     接收循环在 <c>availableBytes &lt; MinimumHeaderSize</c> 时**直接等待**，不调用
        ///     <see cref="GetFrameLength" />（上游 L133-135）。
        /// </summary>
        /// <remarks>
        ///     注意与既有 <c>MinFrameSize</c> 钩子的语义差别：<c>MinFrameSize</c> 是"最小**完整**帧"，
        ///     本属性是"**判定帧长所需**的最少字节"。对声明式长度字段协议二者常常相等，
        ///     对"头部少量字节即可读出长度、完整帧更长"的协议后者更小。默认取 1：
        ///     没有长度概念的 codec 把判定权整体交给 <see cref="CheckFrame" />。
        /// </remarks>
        int MinimumHeaderSize => 1;

        /// <summary>
        ///     失步重同步时要扫描的 magic 字节（仅在
        ///     <see cref="FramingFailureMode.Resynchronize" /> 模式下使用）。
        ///     <c>null</c> = 逐字节丢弃重扫（上游 <c>MessageCodecBase.resynchronize()</c> 行为）。
        /// </summary>
        /// <remarks>
        ///     为什么不能一律丢 1 字节：上游 <c>resynchronize()</c> L288-311
        ///     注释明确 *"A byte at a time is not enough here. Stepping through 03 00 00 00 one
        ///     byte at a time lands on 00 00 03 00, which reads as a length of 768 and leaves us
        ///     waiting for bytes that were never coming."* —— 对"magic + 长度"类协议，
        ///     逐字节丢会撞上伪长度字段。故有 magic 的协议应扫描跳到下一个 magic 对。
        ///     默认 <c>null</c>：无长度字段的协议（RTU 按功能码）逐字节丢是安全的。
        /// </remarks>
        byte[]? ResyncMagicBytes => null;

        /// <summary>
        ///     本 codec 是否具备**真实的帧边界判定能力**（渐进迁移的能力标志）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <c>true</c> = <see cref="GetFrameLength" /> 能给出真实帧长（长度字段/分隔符/
        ///         协议特定规则），Device 可用 <see cref="FrameReader" /> 长度驱动收发；
        ///         <c>false</c>（DIM 默认）= GetFrameLength 落"availableBytes 兜底"（有多少算多少），
        ///         流式下 FrameReader 会**每帧只交付 1 字节**（探针实测证实），
        ///         Device 必须继续走旧 <c>SendReceiveAsync</c> 启发式路径。
        ///     </para>
        ///     <para>
        ///         普查实测（script/census_codec_framing.py）：33 个 codec 中仅 9 个有定帧能力
        ///         （A 声明式长度 4 + B 桥接 4 + C 分隔符 1），19 个 D 类需逐个补定帧后翻转声明
        ///         补定帧需逐个附证据；无 mspec 的 7 个授权按官方规范手写。
        ///         默认 false 保证"忘记声明"的后果是保持现状，而非静默截断。
        ///     </para>
        /// </remarks>
        bool SupportsLengthDrivenFraming => false;

        /// <summary>
        ///     三态成帧 —— 对齐上游 <c>MessageCodecBase.calculateTotalMessageSize(header, availableBytes)</c>。
        ///     返回 <see cref="FrameFraming.NeedMoreData" />（算不出长度）、
        ///     <see cref="FrameFraming.Desynchronized" />（不构成消息开头）、或整帧总长（含帧头）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         **返回的长度可以大于 <paramref name="availableBytes" />**，这是有意的：
        ///         上游只让本方法算长度，"够不够"由接收循环判断，因为只有拿到声明长度才能做
        ///         <c>ReceiveCapacity</c> 上界校验（防"对端声称我方永远装不下的长度"导致静默永久等待）。
        ///         详见 <see cref="FrameFraming" />。
        ///     </para>
        ///     <para>
        ///         默认实现桥接布尔 <see cref="CheckFrame" />（expand 阶段，保证 21 个
        ///         <c>*InterfaceLockTests</c> 里的 <c>StubCodec</c> 及全部现有实现零改动可编译）：
        ///         Complete → <c>availableBytes</c>、Incomplete → NeedMoreData、Invalid → Desynchronized。
        ///         桥接期允许一次物化；<c>CheckFrame</c> 按契约收口删除时，本 DIM 随之转为抽象成员。
        ///     </para>
        /// </remarks>
        /// <param name="buffer">已到达的字节（可长于 <paramref name="availableBytes" />，如池化缓冲切片）</param>
        /// <param name="availableBytes">其中属于本次待判定数据的有效字节数</param>
        int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes)
        {
            // 桥接期物化：CheckFrame 的签名是 byte[]（既有 API 保留），此处按可用长度切片物化后委托。
            byte[] materialized = buffer.Slice(0, availableBytes).ToArray();
            return CheckFrame(materialized, 0, materialized.Length) switch
            {
                FrameCheckResult.Complete => availableBytes,
                FrameCheckResult.Incomplete => FrameFraming.NeedMoreData,
                _ => FrameFraming.Desynchronized
            };
        }
    }

    /// <summary>
    ///     帧检查结果
    /// </summary>
    public enum FrameCheckResult
    {
        /// <summary>数据完整</summary>
        Complete,
        /// <summary>数据不完整，需继续接收</summary>
        Incomplete,
        /// <summary>数据无效（校验失败）</summary>
        Invalid
    }
}
