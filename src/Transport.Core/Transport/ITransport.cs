namespace Transport
{
    /// <summary>
    ///     传输层抽象，负责原始字节流的发送和接收
    /// </summary>
    public interface ITransport : IAsyncDisposable
    {
        /// <summary>
        ///     连接标识（如 IP:Port 或 COM3）
        /// </summary>
        string ConnectionToken { get; }

        /// <summary>
        ///     是否已连接
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        ///     建立连接
        /// </summary>
        Task ConnectAsync(CancellationToken ct = default);

        /// <summary>
        ///     断开连接
        /// </summary>
        Task DisconnectAsync(CancellationToken ct = default);

        /// <summary>
        ///     仅发送数据（不等待响应）
        /// </summary>
        Task SendAsync(byte[] data, CancellationToken ct = default);

        /// <summary>
        ///     接收缓冲容量（字节）—— 帧长上界防护（对标上游
        ///     <c>TransportInstance.getReceiveCapacity()</c>）。
        /// </summary>
        /// <remarks>
        ///     codec 经 <see cref="IProtocolCodec.GetFrameLength" /> 声明的帧长超过本容量时，
        ///     接收循环按 <see cref="FramingFailureMode" /> 处理（默认抛错），而不是无限等待。
        ///     上游的同一判断（"a length the transport can never hold is not
        ///     worth waiting for"）：对端可以声称任意长度，无有限上界时等待与永久等待无法区分。
        ///     Netty 等价物是 <c>LengthFieldBasedFrameDecoder.maxFrameLength</c>。
        ///     <para>
        ///         DIM 默认值取**有限的** <see cref="TransportDefaults.DefaultReceiveCapacity" />
        ///         （65536），而非上游接口默认的 <c>Integer.MAX_VALUE</c> —— 上游 serial
        ///         transport 未覆写它，防护对串口实际失效；有限默认保证忘记覆写的实现仍受保护。
        ///     </para>
        /// </remarks>
        int ReceiveCapacity => TransportDefaults.DefaultReceiveCapacity;

        /// <summary>
        ///     是否为**消息型**传输（一次接收 = 一条完整消息，消息边界由传输保留）。
        /// </summary>
        /// <remarks>
        ///     <c>true</c>（UDP）：数据报原子，<see cref="FrameReader" /> 须整报读入本地缓冲再切帧，
        ///     一报多帧时 leftover 留给下一次调用；"等更多数据"= 接收下一个数据报。
        ///     <c>false</c>（TCP/COM，DIM 默认）：字节流，帧边界完全由 codec 决定，
        ///     "等更多数据"= 从流上增量读取。
        ///     上游对应差异：UDP transport 一次 read 即一条消息；TCP/serial 走 ringBuffer 累积。
        /// </remarks>
        bool IsMessageOriented => false;

        /// <summary>
        ///     精确读满 <paramref name="count" /> 字节 —— 长度驱动成帧的最后一环。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         为什么需要它：上游成帧的收尾是 <c>transport.read(totalMessageSize)</c>
        ///         （<c>MessageCodecBase</c> L196、上游 transport 实例 L356）——
        ///         长度一旦算出就必须**读满那么多**才能消费。本接口现有的
        ///         <see cref="ReceiveAsync(Memory{byte}, CancellationToken)" /> 家族全是
        ///         "尽力聚合"语义（TCP/COM 靠 50ms inter-byte 超时，UDP 数据报即帧），
        ///         没有一个能保证读满指定字节数。
        ///     </para>
        ///     <para>
        ///         它也是**不需要 peek 的最小原语**：长度字段总在帧头，而帧头就是下一次读取的
        ///         起点，故 <c>读满帧头 → 算总长 → 读满剩余</c> 即可完成成帧，
        ///         无需上游那样的 peek/ringBuffer 基础设施。
        ///     </para>
        ///     <para>
        ///         契约：<c>count == 0</c> → 立即返回 0（**不触碰连接**，上游 <c>read(0)</c>
        ///         会消费零字节导致活锁，故长度下界防护在 codec/接收循环侧）；
        ///         对端分多段到达 → 循环读满；EOF 时仍未读满 →
        ///         <see cref="ErrorCode.ConnectionLost" />；超时 → <see cref="ErrorCode.Timeout" />。
        ///         超时在这里的含义是"等够 N 字节的上限"，**不参与帧边界判定**
        ///         （上游 <c>TcpTransportInstance</c> L100-104：
        ///         "Read timeouts are enforced at the protocol/driver layer, not by the transport"）。
        ///     </para>
        ///     <para>
        ///         默认实现桥接 <see cref="ReceiveAsync(Memory{byte}, CancellationToken)" />
        ///         循环读满，保证 29 个测试替身零改动可编译；三个真实传输原生覆写。
        ///     </para>
        /// </remarks>
        /// <param name="buffer">目标缓冲，长度须 ≥ <paramref name="count" />（可更长，只写前 count 字节）</param>
        /// <param name="count">要读满的字节数</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>实际读取字节数，恒等于 <paramref name="count" />（不足即抛）</returns>
        async ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
        {
            if (count == 0)
            {
                return 0;
            }

            int total = 0;
            while (total < count)
            {
                int n = await ReceiveAsync(buffer.Slice(total), ct).ConfigureAwait(false);
                if (n <= 0)
                {
                    throw new TransportException(ErrorCode.ConnectionLost,
                        $"Connection closed after {total} of {count} requested bytes on {ConnectionToken}");
                }

                total += n;
            }

            return total;
        }

        /// <summary>
        ///     发送数据（不等待响应），Span 路径——高性能调用方免数组分配。
        ///     默认实现桥接到 <see cref="SendAsync(byte[], CancellationToken)" />；
        ///     实现类应原生覆盖以避免拷贝。
        /// </summary>
        /// <param name="data">待发送字节</param>
        /// <param name="ct">取消令牌</param>
        ValueTask SendAsync(ReadOnlySpan<byte> data, CancellationToken ct = default) =>
            new(SendAsync(data.ToArray(), ct));

        /// <summary>
        ///     丢弃**驱动侧**已收到但尚未消费的字节（清输入缓冲）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         为什么需要它：主站每轮「发一帧 → 等一帧应答」。上一轮的应答如果迟到到本轮之外，
        ///         它就滞留在接收侧，会被**下一轮**当成本轮的应答读走（RTU/ASCII 帧里没有可用于判
        ///         归属的字段，直接读到错值）。发帧前清空驱动缓冲可以排除这种陈旧应答；TCP 的字节流
        ///         不能这样丢（会切断在途帧的边界，且 MBAP 事务号已能判归属）。
        ///     </para>
        ///     <para>
        ///         DIM 默认**无操作**：语义只对「有驱动缓冲」的实现成立（串口），
        ///         其余实现（TCP/UDP/测试替身）保持零改动可编译。
        ///         <see cref="ComTransport" /> 原生覆写为 <c>SerialPort.DiscardInBuffer()</c>。
        ///     </para>
        /// </remarks>
        /// <param name="ct">取消令牌</param>
        ValueTask DiscardInputBufferAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

        /// <summary>
        ///     接收数据（不发送），Memory 路径——响应直填调用方缓冲，免中间数组分配。
        ///     Span 不能跨 await，故接收侧签名用 Memory。收口后为**抽象成员**：
        ///     旧 <c>ReceiveAsync(ct)</c> 已删除，本成员是唯一的接收原语，实现类必须原生实现。
        /// </summary>
        /// <param name="buffer">接收缓冲</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>实际写入 <paramref name="buffer" /> 的字节数</returns>
        ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default);

        /// <summary>
        ///     发送数据并等待响应，Memory 路径——响应直填调用方缓冲。
        ///     默认实现（桥接）= <see cref="SendAsync(ReadOnlySpan{byte}, CancellationToken)" />
        ///     + <see cref="ReceiveAsync(Memory{byte}, CancellationToken)" /> 组合；
        ///     三个真实传输原生覆盖以保证收发原子性（IO 锁内完成）。
        /// </summary>
        /// <param name="data">请求字节</param>
        /// <param name="responseBuffer">响应缓冲</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>实际写入 <paramref name="responseBuffer" /> 的字节数</returns>
        async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
        {
            await SendAsync(data.Span, ct).ConfigureAwait(false);
            return await ReceiveAsync(responseBuffer, ct).ConfigureAwait(false);
        }
    }
}
