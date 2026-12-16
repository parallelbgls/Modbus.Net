namespace Transport
{
    /// <summary>
    ///     长度驱动成帧接收器—— 把 <see cref="IProtocolCodec.GetFrameLength" />
    ///     三态判定、<see cref="ITransport.ReadExactAsync" /> 精确读取、
    ///     <see cref="ITransport.ReceiveCapacity" /> 上界防护与 <see cref="FramingFailureMode" />
    ///     双模式串成可用的接收路径。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         对标上游 <c>MessageCodecBase.processIncomingData()</c>（L128-212，22 个 codec 共用）：
    ///         ① 不足最小帧头 → 等 ② 取帧头 ③ 三态算整帧长 ④ 不可能的长度 → 失步处理
    ///         ⑤ 超容量 → 失步处理 ⑥ 读满整帧 ⑦ 交付。
    ///     </para>
    ///     <para>
    ///         与上游的结构差异（有意）：上游有 peek + ringBuffer + 独立读线程；
    ///         Transport 用"读满帧头 → 算总长 → <see cref="ITransport.ReadExactAsync" /> 读满剩余"，
    ///         无需 peek —— 长度字段总在帧头，帧头就是下一次读取的起点。
    ///         长度未知时（分隔符协议 NeedMoreData）逐字节增量读：多读会在超时窗口上
    ///         等一个可能永远不来的字节，1 字节步进是唯一语义安全的粒度。
    ///     </para>
    ///     <para>
    ///         取代的旧机制：<c>TcpTransport.ReadAllAvailableAsync</c> /
    ///         <c>ComTransport.ReadAllAvailableAsync</c> 的 50ms inter-byte 定时启发式
    ///         （慢链路大帧中途停顿 &gt;50ms → 半帧当整帧；快链路小帧密集 → 多帧粘连）。
    ///         上游权威立场（<c>TcpTransportInstance</c> L100-104）：帧边界只能由协议决定，
    ///         "Read timeouts are enforced at the protocol/driver layer, not by the transport"。
    ///     </para>
    ///     <para>
    ///         交付物是**精确长度的 owned <c>byte[]</c> 副本**：Device 层
    ///         <c>DataValue.RawValue</c> 保留引用不复制（逃逸分析结论），池化缓冲会
    ///         use-after-return；精确尺寸一次分配最简单最安全。粘包时 leftover 留在内部
    ///         缓冲，下一次调用直接切帧，不重复读传输。
    ///     </para>
    ///     <para>线程约定：实例持有接收缓冲状态，同一实例的调用必须串行
    ///     （与 <c>TcpTransport</c> 的 ioLock 同级的约定；并发接收本就不是合法用法）。</para>
    /// </remarks>
    public sealed class FrameReader : IDisposable
    {
        /// <summary>畸形诊断信息里最多 dump 的前导字节数。</summary>
        private const int MaxHexDumpBytes = 16;

        /// <summary>流式缓冲初始尺寸（按需倍增，上限 = ReceiveCapacity）。</summary>
        private const int InitialStreamBuffer = 256;

        private readonly ITransport _transport;
        private readonly IProtocolCodec _codec;
        private readonly FramingFailureMode _mode;
        private readonly int _capacity;

        /// <summary>
        ///     事务锁：包裹"发送 + 读满一帧"的全过程，保证并发调用零交错。
        ///     与传输自身的 ioLock 职责不同——ioLock 保护单次读/写的流完整性，
        ///     本锁保护**请求-响应配对**（旧 SendReceiveAsync 在 ioLock 内原子收发，
        ///     迁移到 SendAsync+FrameReader 后必须由本锁接管这一语义）。
        ///     对标上游：PLC4X driver 层用请求队列 + CompletableFuture 串行化事务。
        ///     SemaphoreSlim 不可重入 → 读循环抽为无锁内核 ReadFrameCoreAsync，
        ///     公开入口（ReadFrameAsync / SendAndReceiveFrameAsync）各自加锁后调内核。
        /// </summary>
        private readonly SemaphoreSlim _transactionLock = new(1, 1);

        private byte[]? _buffer;
        private int _held;

        /// <param name="transport">传输层（提供 ReadExactAsync / ReceiveAsync / ReceiveCapacity）</param>
        /// <param name="codec">协议编解码器（提供三态 GetFrameLength / MinimumHeaderSize / ResyncMagicBytes）</param>
        /// <param name="mode">畸形处理模式，默认 <see cref="FramingFailureMode.Throw" />（Throw 为选定缺省）</param>
        public FrameReader(ITransport transport, IProtocolCodec codec, FramingFailureMode mode = FramingFailureMode.Throw)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _mode = mode;
            _capacity = transport.ReceiveCapacity;
            if (_capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(transport),
                    $"ReceiveCapacity must be > 0 (got {_capacity}); a zero capacity would make read(0) a livelock");
            }
        }

        /// <summary>当前内部缓冲中已持有但未消费的字节数（诊断/测试用）。</summary>
        public int BufferedBytes => _held;

        /// <summary>
        ///     读取下一条完整帧，返回精确长度的 owned 副本。
        /// </summary>
        /// <exception cref="TransportException">
        ///     Throw 模式：畸形帧（<see cref="ErrorCode.InvalidFrame" />，消息含前导字节 hex）或
        ///     声明长度超容量（<see cref="ErrorCode.FrameTooLarge" />）；
        ///     任何模式下：EOF（<see cref="ErrorCode.ConnectionLost" />）与超时
        ///     （<see cref="ErrorCode.Timeout" />）由传输层原样传播。
        /// </exception>
        public async ValueTask<byte[]> ReadFrameAsync(CancellationToken ct = default)
        {
            await _transactionLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await ReadFrameCoreAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _transactionLock.Release();
            }
        }

        /// <summary>
        ///     原子收发事务：发送请求并等待完整响应帧，全程持事务锁。
        /// </summary>
        /// <remarks>
        ///     这是 Device 层 <c>SendReceiveAsync</c> 的迁移形态：旧路径靠传输 ioLock 原子收发，
        ///     本方法把"发+收帧"绑成一个事务，保证并发调用下请求-响应严格配对。
        ///     发送用 <c>SendAsync(ReadOnlySpan)</c> 零拷贝路径。
        ///     异常时锁必然释放（finally），后续事务不被卡死——有专项测试锁定。
        /// </remarks>
        /// <param name="request">请求帧（由 codec.Encode 产出）</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>响应帧：精确长度 owned byte[]，可安全存入 DataValue.RawValue</returns>
        public async ValueTask<byte[]> SendAndReceiveFrameAsync(ReadOnlyMemory<byte> request, CancellationToken ct = default)
        {
            await _transactionLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // 请求上下文钩子 —— 发送前把请求帧交给 codec（默认 no-op DIM），
                // 解锁「响应定帧依赖请求帧」的协议。在事务锁内，
                // 与后续 GetFrameLength 同一事务，实现类无需加锁。
                _codec.SetPendingRequest(request);
                await _transport.SendAsync(request.Span, ct).ConfigureAwait(false);
                return await ReadFrameCoreAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _transactionLock.Release();
            }
        }

        /// <summary>成帧主循环（无锁内核，调用方必须持有 <see cref="_transactionLock" />）。</summary>
        private async ValueTask<byte[]> ReadFrameCoreAsync(CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                // ① 帧头不足 → 补充数据（上游 L133-135：availableBytes < minimumHeaderSize → return/wait）
                if (_held < _codec.MinimumHeaderSize)
                {
                    await FillMoreAsync(ct).ConfigureAwait(false);
                    continue;
                }

                // ②③ 三态算整帧长（上游 L136-142）
                int frameLength = _codec.GetFrameLength(BufferSpan, _held);

                // NeedMoreData：长度字段/分隔符还没到齐 → 增量补充（上游 L151）
                if (frameLength == FrameFraming.NeedMoreData)
                {
                    if (_held >= _capacity)
                    {
                        // 缓冲已到容量上限仍定不了长 —— 无限增长正是废弃旧
                        // TransportReceive（按需翻倍）的理由。
                        HandleFramingFailure(ErrorCode.FrameTooLarge,
                            $"no frame boundary within receive capacity {_capacity} bytes");
                        continue; // Resync 模式：丢弃后重扫
                    }

                    await FillMoreAsync(ct).ConfigureAwait(false);
                    continue;
                }

                // ④ 失步 或 不可能的长度（上游 L153：<= DESYNCHRONIZED || < minimumHeaderSize；
                //    后者防 read(0) 消费零字节 → 活锁）
                if (frameLength <= FrameFraming.Desynchronized || frameLength < _codec.MinimumHeaderSize)
                {
                    HandleFramingFailure(ErrorCode.InvalidFrame,
                        $"bytes do not begin a {_codec.ProtocolName} frame (length signal {frameLength})");
                    continue;
                }

                // ⑤ 声明长度超容量：装不下的长度永远等不齐
                if (frameLength > _capacity)
                {
                    HandleFramingFailure(ErrorCode.FrameTooLarge,
                        $"declared frame length {frameLength} exceeds receive capacity {_capacity}");
                    continue;
                }

                // ⑥ 读满整帧（上游 L188：availableBytes < totalMessageSize → wait，绝不消费半帧）
                if (_held < frameLength)
                {
                    await FillToAsync(frameLength, ct).ConfigureAwait(false);
                    continue;
                }

                // ⑦ 交付：精确长度 owned 副本；leftover 留在缓冲供下一次调用。
                // 🔴 核对确认：此处 .ToArray() 物化是**必要的分配，不可"优化"掉**——
                // _buffer 复用，而返回帧被 Device 层 DataValue.RawValue（object?）长期持有；
                // 若改返回 Memory 切片，后续帧会覆盖已交付数据（use-after-return 数据损坏）。
                // 消除它需 ArrayPool + 引用计数（复杂度/风险 > 收益），见类 remarks「交付物」段。
                byte[] frame = BufferSpan.Slice(0, frameLength).ToArray();
                Consume(frameLength);
                return frame;
            }
        }

        // ============================================================
        // 内部
        // ============================================================

        private ReadOnlySpan<byte> BufferSpan => (_buffer ??= []).AsSpan(0, _held);

        /// <summary>
        ///     补充数据：流式 = ReadExactAsync 1 字节（长度未知时的唯一安全粒度）；
        ///     消息型 = 接收下一个数据报整报入缓冲（上游 UDP：一次 read 即一条消息）。
        /// </summary>
        private async ValueTask FillMoreAsync(CancellationToken ct)
        {
            if (_transport.IsMessageOriented)
            {
                // 数据报可达 capacity 大小；缓冲必须一次性给足，否则 socket 会丢报
                // （实测 Windows：缓冲小于数据报 → SocketError.MessageSize，数据报被丢弃）。
                EnsureBuffer(_capacity);
                int n = await _transport.ReceiveAsync(_buffer.AsMemory(_held), ct).ConfigureAwait(false);
                if (n <= 0)
                {
                    throw new TransportException(ErrorCode.ConnectionLost,
                        $"no datagram received on {_transport.ConnectionToken}");
                }

                _held += n;
                return;
            }

            EnsureBuffer(Math.Min(_capacity, Math.Max(_held + 1, InitialStreamBuffer)));
            await _transport.ReadExactAsync(_buffer.AsMemory(_held, 1), 1, ct).ConfigureAwait(false);
            _held += 1;
        }

        /// <summary>
        ///     长度已知：精确读满剩余字节（上游 <c>transport.read(totalMessageSize)</c> 的等价物；
        ///     EOF/超时由 ReadExactAsync 抛出 —— 半帧对长度驱动接收没有意义）。
        /// </summary>
        private async ValueTask FillToAsync(int frameLength, CancellationToken ct)
        {
            if (_transport.IsMessageOriented)
            {
                // 消息型不能"读满 N 字节"（数据报原子，跨报拼接会把两条消息粘成一帧）——
                // 只能继续整报接收，直到 held >= frameLength。
                while (_held < frameLength)
                {
                    await FillMoreAsync(ct).ConfigureAwait(false);
                }

                return;
            }

            EnsureBuffer(frameLength);
            int need = frameLength - _held;
            await _transport.ReadExactAsync(_buffer.AsMemory(_held, need), need, ct).ConfigureAwait(false);
            _held += need;
        }

        /// <summary>
        ///     畸形/失步双模式分叉：Throw → 带前导 hex 的异常；
        ///     Resynchronize → 按 <see cref="IProtocolCodec.ResyncMagicBytes" /> 丢弃后继续。
        /// </summary>
        private void HandleFramingFailure(ErrorCode code, string reason)
        {
            if (_mode == FramingFailureMode.Throw)
            {
                throw new TransportException(code,
                    $"{reason} on {_transport.ConnectionToken}; leading bytes: {HexDump()}");
            }

            int discarded = Resynchronize();
            _ = discarded; // Resync 模式：丢弃即前进，循环继续
        }

        /// <summary>
        ///     失步重同步，返回丢弃字节数（保证 ≥ 1 —— 循环必须前进，防活锁）。
        /// </summary>
        /// <remarks>
        ///     有 magic：扫描跳到下一个 magic 起点。**必须从 index 1 起扫**——held[0] 就是刚判畸形
        ///     的位置，从 0 起扫会"找到"它并丢 0 字节 = 活锁（上游 <c>resynchronize(int)</c> 的
        ///     <c>for (int i = 1; ...)</c> 同构）。扫不到时保留末尾 magic.Length-1 字节
        ///     （magic 对可能跨越已到达/未到达边界，上游注释同旨）。
        ///     无 magic：丢 1 字节（上游 <c>MessageCodecBase.resynchronize()</c>：
        ///     "one byte is enough to guarantee the receive cycle always moves"）。
        /// </remarks>
        private int Resynchronize()
        {
            byte[]? magic = _codec.ResyncMagicBytes;
            if (magic is { Length: > 0 })
            {
                for (int i = 1; i + magic.Length <= _held; i++)
                {
                    if (MatchesAt(i, magic))
                    {
                        Consume(i);
                        return i;
                    }
                }

                int discard = Math.Max(1, _held - (magic.Length - 1));
                Consume(discard);
                return discard;
            }

            Consume(1);
            return 1;
        }

        private bool MatchesAt(int index, byte[] magic)
        {
            for (int j = 0; j < magic.Length; j++)
            {
                if (_buffer![index + j] != magic[j])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>消费前 n 字节：leftover 前移（粘包时余下的帧留给下一次调用）。</summary>
        private void Consume(int n)
        {
            if (n <= 0)
            {
                return;
            }

            int remaining = _held - n;
            if (remaining > 0)
            {
                Array.Copy(_buffer!, n, _buffer!, 0, remaining);
            }

            _held = remaining;
        }

        /// <summary>确保缓冲容量 ≥ size（倍增扩容，上限 = ReceiveCapacity）。</summary>
        private void EnsureBuffer(int size)
        {
            if (_buffer is not null && _buffer.Length >= size)
            {
                return;
            }

            int doubled = (_buffer?.Length ?? 0) * 2;
            int target = Math.Min(_capacity, Math.Max(size, Math.Max(doubled, InitialStreamBuffer)));
            if (target < size)
            {
                // size 超过容量：只可能来自 FillToAsync(frameLength > capacity)，
                // 而该路径在调用前已被 ⑤ 拦截，此处为防御。
                throw new TransportException(ErrorCode.FrameTooLarge,
                    $"cannot buffer {size} bytes within receive capacity {_capacity}");
            }

            byte[] grown = new byte[target];
            if (_buffer is not null && _held > 0)
            {
                Array.Copy(_buffer, grown, _held);
            }

            _buffer = grown;
        }

        private string HexDump()
        {
            int n = Math.Min(_held, MaxHexDumpBytes);
            if (n == 0)
            {
                return "(empty)";
            }

            return Convert.ToHexString(_buffer!.AsSpan(0, n));
        }

        /// <summary>
        ///     释放事务锁。Device 持有 FrameReader 时应在其 DisposeAsync 中调用
        ///     （<see cref="SemaphoreSlim" /> 是 IDisposable；不释放不会泄漏内核对象
        ///     直到 GC，但显式释放是正确做法，且能在锁被误持时尽早暴露）。
        /// </summary>
        public void Dispose() => _transactionLock.Dispose();
    }
}
