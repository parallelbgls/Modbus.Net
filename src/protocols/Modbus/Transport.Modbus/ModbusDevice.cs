using System.Buffers;
using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Transport.Configuration;
using Transport.Modbus.Configuration;

namespace Transport.Modbus
{

    /// <summary>
    ///     Modbus 设备实现
    /// </summary>
    public class ModbusDevice : IDevice
    {
        private readonly ITransport _transport;
        private readonly IProtocolCodec _codec;
        private readonly ILogger<ModbusDevice> _logger;
        private readonly IAddressMerger _addressMerger;
        private readonly byte _slaveAddress;
        private readonly ModbusDataFormat _dataFormat;

        /// <summary>
        ///     地址基址：<c>true</c>（默认）= 地址从 0 开始，原样上线；
        ///     <c>false</c> = 地址从 1 开始，下发前减 1（与 HSL <c>AddressStartWithZero</c> 同构）。
        /// </summary>
        private readonly bool _addressStartWithZero;

        private bool _disposed;

        /// <summary>
        ///     长度驱动收发器仅当 codec 具备真实定帧能力时构造。
        ///     Modbus TCP（MBAP 长度字段）→ 非 null，走长度驱动精确成帧；
        ///     Modbus RTU/ASCII（档2 待改造，能力标志暂 false）→ null，继续走旧
        ///     <c>SendAsync</c>+<c>ReceiveAsync(Memory)</c> 池化回退路径，行为零变化。
        /// </summary>
        private readonly FrameReader? _frameReader;

        /// <summary>
        ///     超限（位区 &gt; 2000 / 寄存器区 &gt; 125）时的处置口径：
        ///     <c>false</c>（默认）= fail-fast，返回 <see cref="ErrorCode.InvalidParameter" /> 且**不发帧**；
        ///     <c>true</c> = 按协议上限切成多片顺序读取，再把各片载荷按地址序拼回同一块后统一切片。
        /// </summary>
        private readonly bool _splitOversizedReads;

        /// <summary>
        ///     寄存器区读取分批长度（只能收紧协议上限 125，构造时 clamp 到 [1, 125]）。
        ///     对应 HSL <c>WordReadBatchLength</c>（其默认 120）；位区不受本旋钮影响，恒为 2000。
        /// </summary>
        private readonly int _registerReadBatchLength;

        /// <summary>
        ///     初始化 Modbus 设备
        /// </summary>
        /// <param name="deviceId">设备 ID</param>
        /// <param name="name">设备名称</param>
        /// <param name="transport">传输层</param>
        /// <param name="codec">协议编解码器</param>
        /// <param name="logger">日志</param>
        /// <param name="addressMerger">地址合并策略（默认 <see cref="AutoAddressMerger.Default" />）</param>
        /// <param name="slaveAddress">从站地址</param>
        /// <param name="endian">端格式</param>
        /// <param name="splitOversizedReads">
        ///     单次读取超协议上限时是否自动分片（默认 <c>false</c> = fail-fast 返回错误，不发非法帧）
        /// </param>
        /// <param name="registerReadBatchLength">
        ///     寄存器区读取分批长度（默认 <see cref="ModbusProtocolLimits.MaxRegisterReadQuantity" />）；
        ///     超出 [1, 125] 的部分会被 clamp —— 本旋钮只能收紧，不能把规范上限放宽
        /// </param>
        /// <param name="addressStartWithZero">
        ///     地址基址：<c>true</c>（默认）= 地址从 0 开始原样上线；<c>false</c> = 逻辑地址从 1 开始，下发前减 1
        /// </param>
        /// <remarks>
        ///     <paramref name="endian" /> 是遗留的两态参数（大端族 → ABCD，小端族 → DCBA）；
        ///     需要 BADC / CDAB 时用 <paramref name="dataFormat" /> 显式指定，它优先于 <paramref name="endian" />。
        ///     <paramref name="addressStartWithZero" /> 默认 <c>true</c>（地址从 0 开始，原样上线）；
        ///     置 <c>false</c> 时逻辑地址从 1 开始，下发前统一减 1（与 HSL <c>AddressStartWithZero = false</c> 同构）。
        /// </remarks>
        public ModbusDevice(
            string deviceId,
            string name,
            ITransport transport,
            IProtocolCodec codec,
            ILogger<ModbusDevice> logger,
            IAddressMerger? addressMerger = null,
            byte slaveAddress = 1,
            Endian endian = Endian.BigEndianLsb,
            bool splitOversizedReads = false,
            int registerReadBatchLength = ModbusProtocolLimits.MaxRegisterReadQuantity,
            ModbusDataFormat? dataFormat = null,
            bool addressStartWithZero = true)
        {
            ArgumentNullException.ThrowIfNull(deviceId);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(transport);
            ArgumentNullException.ThrowIfNull(codec);
            ArgumentNullException.ThrowIfNull(logger);

            DeviceId = deviceId;
            Name = name;
            _transport = transport;
            _codec = codec;
            _logger = logger;
            _addressMerger = addressMerger ?? AutoAddressMerger.Default;
            _slaveAddress = slaveAddress;
            _dataFormat = dataFormat ?? FromEndian(endian);
            _splitOversizedReads = splitOversizedReads;
            _registerReadBatchLength = Math.Clamp(registerReadBatchLength, 1, ModbusProtocolLimits.MaxRegisterReadQuantity);
            _addressStartWithZero = addressStartWithZero;
            // 能力标志驱动的渐进迁移 TCP codec 声明定帧能力 → 长度驱动；
            // RTU/ASCII（档2 待改造）→ 保持旧路径。畸形即报错（默认 Throw）。
            _frameReader = codec.SupportsLengthDrivenFraming
                ? new FrameReader(transport, codec)
                : null;
        }

        /// <summary>
        ///     传输层 —— 供**协议变体**子类做自定义握手/事务用。
        /// </summary>
        protected ITransport Transport => _transport;

        /// <summary>从站地址 —— 协议变体的握手帧通常要回填站号。</summary>
        protected byte SlaveAddress => _slaveAddress;

        /// <summary>
        ///     长度驱动收发器；codec 无成帧能力（<see cref="IProtocolCodec.SupportsLengthDrivenFraming"/>
        ///     为 false）时为 <c>null</c>，此时 <see cref="TransceiveAsync"/> 走池化回退路径。
        /// </summary>
        protected FrameReader? FrameReader => _frameReader;

        /// <summary>已释放则抛 <see cref="ObjectDisposedException"/>。</summary>
        protected void EnsureNotDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

        /// <remarks>
        ///     <c>protected virtual</c>：南京自动化 DCS 是 Modbus TCP 的非标准变体 ——
        ///     应答前可能先到一帧 6 字节状态帧，子类需要「取到一帧后丢弃状态帧、补收数据帧」的钩子。
        ///     默认实现（发送 + 收一帧）与之前逐字节相同。
        /// </remarks>
        /// <summary>
        ///     发送请求并接收响应帧 —— 按 codec 能力标志分发：
        ///     有定帧能力走 <see cref="FrameReader.SendAndReceiveFrameAsync" />（原子事务 +
        ///     长度驱动精确成帧），否则走 <c>SendAsync</c>+<c>ReceiveAsync(Memory)</c> 池化单发单收
        ///     （50ms inter-byte 启发式，档2/档3 改造完成后自动切换）。
        /// </summary>
        protected virtual async ValueTask<byte[]> TransceiveAsync(byte[] encoded, CancellationToken ct)
        {
            if (_frameReader is not null)
            {
                return await _frameReader.SendAndReceiveFrameAsync(encoded, ct);
            }

            // 旧 ITransport.SendReceiveAsync(byte[]) 已删除。回退分支改为
            // SendAsync + ReceiveAsync(Memory) 池化单发单收：真实 TCP/COM 传输的
            // ReceiveAsync(Memory) 仍是首段阻塞读 + 50ms inter-byte 尽力聚合（与旧路径同构，
            // 仅缓冲上界=ReceiveCapacity），UDP 数据报原子单读无损；ToArray 精确裁剪。
            await _transport.SendAsync(encoded, ct).ConfigureAwait(false);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(_transport.ReceiveCapacity);
            try
            {
                int count = await _transport.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                return buffer.AsSpan(0, count).ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <inheritdoc />
        public string DeviceId { get; }

        /// <inheritdoc />
        public string Name { get; }

        /// <inheritdoc />
        public string ProtocolName => _codec.ProtocolName;

        /// <inheritdoc />
        public bool IsConnected => _transport.IsConnected;

        /// <inheritdoc />
        public virtual async Task ConnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _transport.ConnectAsync(ct);
            _logger.LogInformation("Modbus device {DeviceId} connected", DeviceId);
        }

        /// <inheritdoc />
        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _transport.DisconnectAsync(ct);
            _logger.LogInformation("Modbus device {DeviceId} disconnected", DeviceId);
        }

        /// <inheritdoc />
        public async Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            IReadOnlyList<AddressDescriptor> addressList = addresses as IReadOnlyList<AddressDescriptor>
                           ?? addresses.ToList();

            if (addressList.Count == 0)
                return ReadResult.CreateSuccess(new Dictionary<string, DataValue>());

            try
            {
                // Step 0: 词法 + 量程校验 —— 未知 Area 在发第一帧之前就失败，
                // 绝不再出现「拼错区名 → 静默按 FC03 读保持寄存器并返回成功」。
                foreach (AddressDescriptor address in addressList)
                {
                    ValidateAddress(address);
                }

                // Step 1: 合并地址 → 读取计划
                IReadOnlyList<ReadPlan> plans = _addressMerger.Merge(addressList);

                // Step 2: 逐计划发送请求 → 切片提取
                Dictionary<string, DataValue> values = new Dictionary<string, DataValue>();
                foreach (ReadPlan plan in plans)
                {
                    ReadResult? planFailure = await ReadPlanIntoAsync(plan, values, ct).ConfigureAwait(false);
                    if (planFailure is not null)
                    {
                        return planFailure;
                    }
                }

                return ReadResult.CreateSuccess(values);
            }
            catch (TransportException tex)
            {
                // 地址面拒绝（区名/量程/位址）：带上具体错误码，便于调用方区分「参数错」与「设备错」
                _logger.LogError(tex, "Modbus read rejected for device {DeviceId}", DeviceId);
                return ReadResult.CreateFailure(
                    TransportError.Create(tex.ErrorCode, tex.Message, tex));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read from device {DeviceId}", DeviceId);
                return ReadResult.CreateFailure(
                    TransportError.Create(ErrorCode.UnknownError, ex.Message, ex));
            }
        }

        /// <summary>
        ///     读取一个合并计划，把各成员的值写入 <paramref name="values" />。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         🔴 请求侧数量守卫的落点就在这里：合并器（<see cref="AutoAddressMerger" />）只在
        ///         **跨描述符合并**时按窗口切组（判据 <c>addrEnd &gt; maxAddress</c>），
        ///         单个超量描述符永远不会被裁剪 ⇒ 守卫必须在发出请求之前按协议上限判一次。
        ///     </para>
        ///     <para>
        ///         三条处置分支（口径固定，不随下面的开关漂移）：
        ///         <list type="number">
        ///             <item>计划数量 ≤ 分批长度：走单帧路径 —— 与改造前**逐字节相同**。</item>
        ///             <item>超协议上限且未开分片：fail-fast，返回 <see cref="ErrorCode.InvalidParameter" />，**不发帧**。</item>
        ///             <item>超分批长度（含开了分片的超上限情形）：切多片顺序读，载荷按地址序拼回同一块后统一切片。</item>
        ///         </list>
        ///     </para>
        /// </remarks>
        private async Task<ReadResult?> ReadPlanIntoAsync(ReadPlan plan, Dictionary<string, DataValue> values, CancellationToken ct)
        {
            int protocolLimit = ModbusProtocolLimits.GetMaxReadQuantity(plan.Area);
            // 位区恒用规范上限（无旋钮）；寄存器区可用 _registerReadBatchLength 收紧。
            // 旋钮在构造时已 clamp ≤ protocolLimit ⇒ 分批长度永远不会超过规范上限。
            int batchLimit = ModbusProtocolLimits.IsBitArea(plan.Area) ? protocolLimit : _registerReadBatchLength;

            if (plan.Quantity > protocolLimit && !_splitOversizedReads)
            {
                string message = $"Modbus 单次读取数量超协议上限 (Area={plan.Area}, Start={plan.StartAddress}, " +
                                 $"Qty={plan.Quantity} > {protocolLimit})：规范不允许发出该请求帧。" +
                                 "请缩减 Count，或开启 ModbusDevice.SplitOversizedReads 自动分片。";
                _logger.LogError("{Message}", message);
                return ReadResult.CreateFailure(TransportError.Create(ErrorCode.InvalidParameter, message));
            }

            if (plan.Quantity > batchLimit)
            {
                return await ReadPlanInChunksAsync(plan, batchLimit, values, ct).ConfigureAwait(false);
            }

            // 合法范围单帧路径（与改造前逐字节一致：一次 Encode/收发/Decode + 逐成员切片）
            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = ModbusArea.ReadFunctionCode(plan.Area),
                SlaveAddress = _slaveAddress,
                StartAddress = ToWireAddress(plan.StartAddress),
                Quantity = plan.Quantity
            };

            byte[] encoded = _codec.Encode(request);
            byte[] response = await TransceiveAsync(encoded, ct);
            ProtocolResponse decoded = _codec.Decode(response);

            if (!decoded.IsSuccess)
            {
                _logger.LogError("Merged read failed for area {Area} start {Start} qty {Qty}: {Error}",
                    plan.Area, plan.StartAddress, plan.Quantity, decoded.ErrorCode);
                return ReadResult.CreateFailure(
                    TransportError.Create(ErrorCode.ProtocolError,
                        $"Modbus 合并读取失败 (Area={plan.Area}, Start={plan.StartAddress}, Qty={plan.Quantity}): {decoded.ErrorCode}"));
            }

            // Step 3: 切片——从大块结果中提取各成员的值
            foreach (AddressDescriptor member in plan.Members)
            {
                // Data 是 Memory<byte>?（切片视图零拷贝传递，提取即消费不持有）
                object rawValue = SliceAndExtract(decoded.Data!.Value, member, plan.StartAddress);
                values[member.Id] = CreateDataValue(rawValue, member);
            }

            return null;
        }

        /// <summary>
        ///     超分批长度时的分片读取：按地址序逐片收发，把各片载荷依次拼进同一块缓冲区，
        ///     再按**原计划**的起始地址统一切片（成员偏移语义与单帧路径完全一致）。
        /// </summary>
        /// <remarks>
        ///     失败语义：**整次读取失败，不产生部分结果**（与合并读的既有口径一致 ——
        ///     <see cref="ReadResult.CreateFailure" /> 的 Values 为空）。任一片解码失败或
        ///     收发抛错时，错误上浮并带上「分片 i/N + 该片起址/数量」，便于定位是哪一片出的问题；
        ///     <see cref="OperationCanceledException" /> 原样抛出（取消不是协议错误）。
        /// </remarks>
        private async Task<ReadResult?> ReadPlanInChunksAsync(ReadPlan plan, int batchLimit, Dictionary<string, DataValue> values, CancellationToken ct)
        {
            bool isBitArea = ModbusProtocolLimits.IsBitArea(plan.Area);
            List<(int Start, int Quantity)> chunks = BuildReadChunks(plan.StartAddress, plan.Quantity, batchLimit);

            int totalBytes = 0;
            foreach ((int Start, int Quantity) chunk in chunks)
            {
                totalBytes += GetPayloadByteCount(isBitArea, chunk.Quantity);
            }

            byte[] combined = new byte[totalBytes];
            int written = 0;

            for (int i = 0; i < chunks.Count; i++)
            {
                (int start, int quantity) = chunks[i];
                string shardTag = $"分片 {i + 1}/{chunks.Count} (分片起址={start}, 分片数量={quantity})";

                ProtocolResponse decoded;
                try
                {
                    ProtocolRequest request = new ProtocolRequest
                    {
                        FunctionCode = ModbusArea.ReadFunctionCode(plan.Area),
                        SlaveAddress = _slaveAddress,
                        StartAddress = ToWireAddress(start),
                        Quantity = quantity
                    };

                    byte[] encoded = _codec.Encode(request);
                    byte[] response = await TransceiveAsync(encoded, ct).ConfigureAwait(false);
                    decoded = _codec.Decode(response);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return CreateChunkFailure(plan, shardTag, $"收发异常: {ex.Message}", ex);
                }

                if (!decoded.IsSuccess)
                {
                    return CreateChunkFailure(plan, shardTag, $"解码失败: {decoded.ErrorCode}", null);
                }

                ReadOnlyMemory<byte> payload = decoded.Data is { } shardPayload
                    ? shardPayload
                    : ReadOnlyMemory<byte>.Empty;
                if (written + payload.Length > combined.Length)
                {
                    return CreateChunkFailure(plan, shardTag,
                        $"分片载荷超长 (实收 {payload.Length} 字节, 剩余容量 {combined.Length - written} 字节)", null);
                }

                payload.Span.CopyTo(combined.AsSpan(written));
                written += payload.Length;
            }

            if (written != combined.Length)
            {
                return CreateChunkFailure(plan, "拼接", $"分片载荷总长不符 (实收 {written} 字节, 期望 {combined.Length} 字节)", null);
            }

            foreach (AddressDescriptor member in plan.Members)
            {
                object rawValue = SliceAndExtract(combined, member, plan.StartAddress);
                values[member.Id] = CreateDataValue(rawValue, member);
            }

            return null;
        }

        /// <summary>
        ///     把分片失败包装成带上下文的结果：错误码优先沿用底层
        ///     <see cref="TransportException.ErrorCode" />（如 <see cref="ErrorCode.ConnectionLost" />），
        ///     否则用 <see cref="ErrorCode.ProtocolError" />。
        /// </summary>
        private ReadResult CreateChunkFailure(ReadPlan plan, string shardTag, string detail, Exception? inner)
        {
            string message = $"Modbus 分片读取失败 (Area={plan.Area}, Start={plan.StartAddress}, Qty={plan.Quantity}) — " +
                             $"{shardTag}：{detail}";
            _logger.LogError(inner, "{Message}", message);
            ErrorCode code = inner is TransportException transportException
                ? transportException.ErrorCode
                : ErrorCode.ProtocolError;
            return ReadResult.CreateFailure(TransportError.Create(code, message, inner));
        }

        /// <summary>
        ///     按分批长度把一次读取切成若干片。
        /// </summary>
        /// <remarks>
        ///     🔴 位区分片的拼接正确性依赖一条不变量：**除末片外每片宽度必须是 8 的倍数**。
        ///     各片载荷是按片首重新打包的位字节，只有片宽为 8 的倍数时第二片起的字节边界
        ///     才与位序对齐。位区固定用 <see cref="ModbusProtocolLimits.MaxBitReadQuantity" />（2000 = 250×8）
        ///     作片宽，故 2001 位自然切成 2000 + 1 而不错位；该约束由
        ///     <c>ModbusReadQuantityGuardTests</c> 的 <c>MaxBitReadQuantity % 8 == 0</c> 锁定 ——
        ///     将来若允许调整位区片宽，必须同时按 8 对齐。
        /// </remarks>
        private static List<(int Start, int Quantity)> BuildReadChunks(int startAddress, int quantity, int batchLimit)
        {
            List<(int Start, int Quantity)> chunks = new List<(int Start, int Quantity)>();
            int address = startAddress;
            int remaining = quantity;

            while (remaining > 0)
            {
                int take = Math.Min(remaining, batchLimit);
                chunks.Add((address, take));
                address += take;
                remaining -= take;
            }

            return chunks;
        }

        /// <summary>
        ///     一次读响应载荷的字节数：寄存器区每寄存器 2 字节，位区每 8 位 1 字节（向上取整）。
        /// </summary>
        private static int GetPayloadByteCount(bool isBitArea, int quantity) =>
            isBitArea ? (quantity + 7) / 8 : quantity * 2;


        /// <inheritdoc />
        public async Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            IReadOnlyList<WriteRequest> writeList = writes as IReadOnlyList<WriteRequest> ?? writes.ToList();
            Dictionary<string, bool> itemResults = new Dictionary<string, bool>();

            try
            {
                // Step 0: 先全量校验 —— 一个非法地址不应导致同批前半已上线、后半抛错
                foreach (WriteRequest write in writeList)
                {
                    ValidateAddress(write.Address);
                    ValidateWritable(write.Address);
                }

                foreach (WriteRequest write in writeList)
                {
                    // 寄存器位写 = 读-改-写（FC03 + FC16），见 WriteRegisterBitAsync
                    if (IsRegisterBitWrite(write.Address))
                    {
                        itemResults[write.Address.Id] = await WriteRegisterBitAsync(write, ct).ConfigureAwait(false);
                        continue;
                    }

                    ProtocolRequest request = CreateWriteRequest(write);
                    byte[] encoded = _codec.Encode(request);
                    byte[] response = await TransceiveAsync(encoded, ct);
                    ProtocolResponse decoded = _codec.Decode(response);

                    itemResults[write.Address.Id] = decoded.IsSuccess;
                }

                return WriteResult.CreateSuccess(itemResults);
            }
            catch (TransportException tex)
            {
                _logger.LogError(tex, "Modbus write rejected for device {DeviceId}", DeviceId);
                return WriteResult.CreateFailure(
                    TransportError.Create(tex.ErrorCode, tex.Message, tex));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to write to device {DeviceId}", DeviceId);
                return WriteResult.CreateFailure(
                    TransportError.Create(ErrorCode.UnknownError, ex.Message, ex));
            }
        }

        /// <summary>
        ///     raw 通道：发送一条**原始 PDU**（功能码起始），返回校验过的响应 PDU 与完整 ADU。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         6 个高频读/写功能码与 FC16/FC17 两个类型化方法之外，所有功能码
        ///         （FC07/08/0B/0C/11/12/17/20/21/24/2B…）都走这里：调用方自带 PDU 字节，框架层只做
        ///         ADU 包装（TCP MBAP / RTU CRC16 / ASCII LRC+hex）、收发，以及**帧层校验**
        ///         （从站地址与事务号配对、CRC/LRC、功能码回显）。
        ///     </para>
        ///     <para>
        ///         🔴 不做引擎解码 —— 响应 PDU 原样返回。引擎/上游语料尚未覆盖的响应形状（例如
        ///         FC21 写文件记录响应：上游语料的 <c>recordData</c> 长度表达式少一个 <c>*2</c>，
        ///         见证据目录 F-6 金帧报告的 R2）因此仍可用，代价是调用方自己解释 PDU 语义。
        ///     </para>
        /// </remarks>
        /// <param name="pdu">功能码起始的 PDU（1..253 字节）</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>响应：<see cref="ModbusRawResponse.Pdu" /> 为剥壳后的 PDU，<see cref="ModbusRawResponse.Frame" /> 为线上原样 ADU</returns>
        /// <exception cref="TransportException">
        ///     <see cref="ErrorCode.InvalidParameter" />：PDU 长度非法；
        ///     <see cref="ErrorCode.InvalidFrame" />：响应帧结构/配对号/功能码不符；
        ///     <see cref="ErrorCode.ChecksumMismatch" />：CRC / LRC 失配；
        ///     <see cref="ErrorCode.UnsupportedFunction" />：codec 未实现 <see cref="IModbusRawFrameCodec" />
        /// </exception>
        public async Task<ModbusRawResponse> TransceiveRawAsync(ReadOnlyMemory<byte> pdu, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            IModbusRawFrameCodec rawCodec = RawCodec;
            byte[] frame = rawCodec.WrapPdu(pdu.Span, _slaveAddress);
            byte[] response = await TransceiveAsync(frame, ct).ConfigureAwait(false);
            ModbusRawResponse raw = rawCodec.UnwrapPdu(frame, response);
            EnsureFunctionCodeMatches(pdu.Span, raw);
            return raw;
        }

        /// <summary>
        ///     FC16 掩码写保持寄存器：目标值 = (当前值 AND <paramref name="andMask" />) OR
        ///     (<paramref name="orMask" /> AND (NOT <paramref name="andMask" />))。
        /// </summary>
        /// <param name="address">目标寄存器地址</param>
        /// <param name="andMask">AND 掩码</param>
        /// <param name="orMask">OR 掩码</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>true = 设备响应成功且回显的地址/掩码与请求逐字段相等</returns>
        /// <exception cref="TransportException">协议错误（异常响应）或回显不一致</exception>
        public async Task<bool> MaskWriteRegisterAsync(
            ushort address, ushort andMask, ushort orMask, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            ProtocolRequest request = new()
            {
                FunctionCode = 0x16,
                SlaveAddress = _slaveAddress,
                StartAddress = ToWireAddress(address),
                Quantity = 1,
                Extensions = new Dictionary<string, object>
                {
                    ["referenceAddress"] = ToWireAddress(address),
                    ["andMask"] = (int)andMask,
                    ["orMask"] = (int)orMask
                }
            };

            ProtocolResponse decoded = await SendTypedRequestAsync(request, ct).ConfigureAwait(false);

            if (!EchoedValueEquals(decoded.Extensions, "referenceAddress", address)
                || !EchoedValueEquals(decoded.Extensions, "andMask", andMask)
                || !EchoedValueEquals(decoded.Extensions, "orMask", orMask))
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus FC16 response echo does not match the request (want address {address}, and 0x{andMask:X4}, or 0x{orMask:X4})");
            }

            return true;
        }

        /// <summary>
        ///     FC17（0x17）读写多个保持寄存器：一次事务内先写后读，返回读到的寄存器。
        /// </summary>
        /// <param name="readAddress">读起始地址</param>
        /// <param name="readQuantity">读寄存器数量（1..125）</param>
        /// <param name="writeAddress">写起始地址</param>
        /// <param name="writeValues">写入寄存器值（1..121 个）</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>读到的寄存器值（按 <see cref="ModbusDataFormat" /> 折算回规范大端序后解码）</returns>
        /// <exception cref="TransportException">
        ///     <see cref="ErrorCode.InvalidParameter" />：数量越界；
        ///     <see cref="ErrorCode.ProtocolError" />：设备异常响应；
        ///     <see cref="ErrorCode.DataLengthMismatch" />：响应字节数与读数量不符
        /// </exception>
        public async Task<ushort[]> ReadWriteMultipleRegistersAsync(
            ushort readAddress, ushort readQuantity,
            ushort writeAddress, ReadOnlyMemory<ushort> writeValues,
            CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // V1.1b3 §6.17：读 0x0001..0x007D（125）、写 0x0001..0x0079（121）
            if (readQuantity is 0 or > 0x7D)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"FC23 read quantity must be 1..125 (got {readQuantity})");
            }

            if (writeValues.Length is 0 or > 0x79)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"FC23 write quantity must be 1..121 (got {writeValues.Length})");
            }

            // 规范大端序 → wire 序（与读侧 ExtractValue 同一折算函数，四模式皆自反）
            byte[] writeData = new byte[writeValues.Length * 2];
            Span<byte> canonicalRegister = stackalloc byte[2];
            for (int i = 0; i < writeValues.Length; i++)
            {
                BinaryPrimitives.WriteUInt16BigEndian(canonicalRegister, writeValues.Span[i]);
                ApplyDataFormat(canonicalRegister, writeData.AsSpan(i * 2, 2), _dataFormat);
            }

            ProtocolRequest request = new()
            {
                FunctionCode = 0x17,
                SlaveAddress = _slaveAddress,
                StartAddress = ToWireAddress(readAddress),
                Quantity = readQuantity,
                WriteData = writeData,
                Extensions = new Dictionary<string, object>
                {
                    ["readStartingAddress"] = ToWireAddress(readAddress),
                    ["writeStartingAddress"] = ToWireAddress(writeAddress),
                    ["writeQuantity"] = writeValues.Length
                }
            };

            ProtocolResponse decoded = await SendTypedRequestAsync(request, ct).ConfigureAwait(false);

            if (decoded.Data is not { } data)
            {
                throw new TransportException(ErrorCode.DataLengthMismatch,
                    "FC23 response carries no register data");
            }

            int expectedBytes = readQuantity * 2;
            if (data.Length != expectedBytes)
            {
                throw new TransportException(ErrorCode.DataLengthMismatch,
                    $"FC23 response carries {data.Length} data bytes, expected {expectedBytes} for {readQuantity} registers");
            }

            ushort[] registers = new ushort[readQuantity];
            Span<byte> canonicalRead = stackalloc byte[2];
            for (int i = 0; i < readQuantity; i++)
            {
                ApplyDataFormat(data.Span.Slice(i * 2, 2), canonicalRead, _dataFormat);
                registers[i] = BinaryPrimitives.ReadUInt16BigEndian(canonicalRead);
            }

            return registers;
        }

        /// <summary>raw 通道所需的框架层（内置三种 Modbus codec 均实现）。</summary>
        private IModbusRawFrameCodec RawCodec =>
            _codec as IModbusRawFrameCodec
            ?? throw new TransportException(ErrorCode.UnsupportedFunction,
                $"codec '{_codec.ProtocolName}' ({_codec.GetType().Name}) does not implement {nameof(IModbusRawFrameCodec)}; raw transceive is available on the built-in Modbus TCP/RTU/ASCII codecs only");

        /// <summary>响应功能码必须是请求功能码本身，或带异常位（0x80）的同一功能码。</summary>
        private static void EnsureFunctionCodeMatches(ReadOnlySpan<byte> requestPdu, ModbusRawResponse response)
        {
            if (requestPdu.Length == 0)
            {
                return;
            }

            byte requested = (byte)(requestPdu[0] & 0x7F);
            if (response.FunctionCode != requested)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus response function code 0x{response.FunctionCode:X2} does not answer request 0x{requested:X2}");
            }
        }

        /// <summary>类型化请求：编码 → 收发 → 解码，异常响应直接抛 <see cref="ErrorCode.ProtocolError" />。</summary>
        private async Task<ProtocolResponse> SendTypedRequestAsync(ProtocolRequest request, CancellationToken ct)
        {
            byte[] encoded = _codec.Encode(request);
            byte[] response = await TransceiveAsync(encoded, ct).ConfigureAwait(false);
            ProtocolResponse decoded = _codec.Decode(response);

            if (!decoded.IsSuccess)
            {
                throw new TransportException(ErrorCode.ProtocolError,
                    $"Modbus FC0x{request.FunctionCode:X2} request failed: error code {decoded.ErrorCode}");
            }

            return decoded;
        }

        /// <summary>比较响应回显字段与请求值（引擎解码出的整数可能是 int/long/ushort/byte）。</summary>
        private static bool EchoedValueEquals(Dictionary<string, object>? extensions, string key, ushort expected)
        {
            if (extensions is null || !extensions.TryGetValue(key, out object? value) || value is null)
            {
                return false;
            }

            return Convert.ToUInt32(value, System.Globalization.CultureInfo.InvariantCulture) == expected;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            _frameReader?.Dispose();
            await _transport.DisposeAsync();
            _logger.LogInformation("Modbus device {DeviceId} disposed", DeviceId);
        }

        /// <summary>
        ///     从合并读取的大块数据中切片提取单个地址的值。
        ///     入参由 <c>byte[]</c> 改为 <see cref="ReadOnlyMemory{T}"/>——
        ///     Data 现为 <c>Memory&lt;byte&gt;?</c>，Span 视图零拷贝直取；提取是同步即消费，
        ///     无持有/跨 await，Span 安全。
        /// </summary>
        /// <param name="blockData">大块读取的完整响应数据（可为池化缓冲切片视图）</param>
        /// <param name="member">要提取的地址描述符</param>
        /// <param name="blockStartAddress">大块的起始地址</param>
        private object SliceAndExtract(ReadOnlyMemory<byte> blockData, AddressDescriptor member, int blockStartAddress)
        {
            if (ModbusArea.IsRegister(member.Area))
            {
                // 寄存器：每地址 = 2 字节。切片字节数与请求数量共用
                // AddressMergerHelper.GetRegisterCount（唯一口径），否则请求 qty 与切片宽度
                // 各算一套就会出现「按 2 个寄存器读、按 8 字节切」的越界。
                int byteOffset = (member.Address - blockStartAddress) * 2;
                // 寄存器位读：Bool 单值 = 该寄存器的第 BitAddress 位（LSB 起算，0..15）。
                // 旧实现忽略 BitAddress、以 data[0] != 0 作「真」，把客户指定的位址静默读成别的位。
                if (member.DataType == DataType.Bool && member.Count == 1)
                {
                    Span<byte> canonicalRegister = stackalloc byte[2];
                    ApplyDataFormat(blockData.Span.Slice(byteOffset, 2), canonicalRegister, _dataFormat);
                    ushort registerValue = BinaryPrimitives.ReadUInt16BigEndian(canonicalRegister);
                    return ((registerValue >> member.BitAddress) & 1) != 0;
                }
                int byteSize = AddressMergerHelper.GetRegisterCount(member) * 2;

                // Span.Slice 零拷贝（原 Array.Copy 物化 slice）
                ReadOnlyMemory<byte> slice = blockData.Slice(byteOffset, byteSize);
                return ExtractValue(slice, member);
            }
            else
            {
                // 线圈/离散输入：位提取
                int bitOffset = member.Address - blockStartAddress;

                if (member.Count == 1)
                {
                    int bytePosition = bitOffset / 8;
                    int bitInByte = bitOffset % 8;
                    return (blockData.Span[bytePosition] & (1 << bitInByte)) != 0;
                }

                // Count > 1：逐位提取，支持非字节对齐偏移
                bool[] result = new bool[member.Count];
                for (int i = 0; i < member.Count; i++)
                {
                    int bitPos = bitOffset + i;
                    int bp = bitPos / 8;
                    int bb = bitPos % 8;
                    result[i] = (blockData.Span[bp] & (1 << bb)) != 0;
                }
                return result;
            }
        }

        /// <summary>
        ///     构造读取结果值。String 没有数值投影——<see cref="DataValue.Create" /> 对非数值
        ///     原始值是**有意的硬失败**（<c>DataValueBoundaryTests.Create_WithString_ShouldThrow</c>），
        ///     文本读数的产物是 <see cref="DataValue.RawValue" />，<see cref="DataValue.ScaledValue" /> 恒 0。
        /// </summary>
        private static DataValue CreateDataValue(object rawValue, AddressDescriptor descriptor)
        {
            if (rawValue is string)
            {
                return new DataValue
                {
                    RawValue = rawValue,
                    ScaledValue = 0,
                    Descriptor = descriptor
                };
            }

            return DataValue.Create(rawValue, descriptor);
        }

        ///     地址校验：Area 词法白名单 + 地址量程 + 位址（<see cref="AddressDescriptor.BitAddress" />）合法性。
        /// </summary>
        /// <exception cref="TransportException">
        ///     区名不在白名单（<see cref="ErrorCode.InvalidParameter" />）、地址越界
        ///     （<see cref="ErrorCode.AddressOutOfRange" />）或位址用法非法。
        /// </exception>
        private void ValidateAddress(AddressDescriptor address)
        {
            ArgumentNullException.ThrowIfNull(address);

            string area = ModbusArea.Normalize(address.Area);

            if (address.Count < 1)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"Address '{address.Id}' has Count={address.Count}; Modbus requires Count >= 1.");
            }

            // 1 基址：逻辑地址从 1 开始（= 线上 0 地址）；0 基址：逻辑地址即线上地址。
            // 上界取线上可表达的最大单元号，数量/跨度上界属另一张票（数量守卫）。
            int minAddress = _addressStartWithZero ? 0 : 1;
            int maxAddress = _addressStartWithZero ? 0xFFFF : 0x10000;

            if (address.Address < minAddress || address.Address > maxAddress)
            {
                throw new TransportException(ErrorCode.AddressOutOfRange,
                    $"Address '{address.Id}' = {address.Address} is out of the Modbus range " +
                    $"[{minAddress}, {maxAddress}] (addressStartWithZero={_addressStartWithZero}).");
            }

            if (address.BitAddress is < 0 or > 15)
            {
                throw new TransportException(ErrorCode.AddressOutOfRange,
                    $"Address '{address.Id}' has BitAddress={address.BitAddress}; a Modbus register carries bits 0..15.");
            }

            if (address.BitAddress == 0)
            {
                return;
            }

            // BitAddress 只有一个含义：寄存器内的位序号（LSB 起算）。
            // 位区（0X/1X）的地址本身就是位，再叠位址属歧义输入 ⇒ 拒绝而不是静默忽略。
            if (ModbusArea.IsBitArea(area))
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"Address '{address.Id}' is in bit area '{area}' and must not set BitAddress=" +
                    $"{address.BitAddress}; the address itself already denotes one bit.");
            }

            if (address.DataType != DataType.Bool)
            {
                throw new TransportException(ErrorCode.DataTypeNotSupported,
                    $"Address '{address.Id}' sets BitAddress={address.BitAddress} but DataType={address.DataType}; " +
                    "bit addressing requires DataType.Bool.");
            }

            if (address.Count != 1)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"Address '{address.Id}' sets BitAddress={address.BitAddress} with Count={address.Count}; " +
                    "bit addressing requires Count = 1.");
            }
        }

        /// <summary>
        ///     写入侧额外校验：Modbus 只有 <c>0X</c>（FC05/FC15）与 <c>4X</c>（FC06/FC16）可写；
        ///     <c>1X</c> / <c>3X</c> 没有对应的写功能码。
        /// </summary>
        /// <exception cref="TransportException"><see cref="ErrorCode.WriteNotAllowed" />。</exception>
        private static void ValidateWritable(AddressDescriptor address)
        {
            if (!ModbusArea.IsWritable(address.Area))
            {
                throw new TransportException(ErrorCode.WriteNotAllowed,
                    $"Address '{address.Id}' is in area '{ModbusArea.Normalize(address.Area)}' which is read-only; " +
                    "writable areas are 0X (coils) and 4X (holding registers).");
            }
        }

        /// <summary>逻辑地址 → 线上地址（1 基址时减 1）。量程已在 <see cref="ValidateAddress" /> 校验。</summary>
        private int ToWireAddress(int logicalAddress)
        {
            return _addressStartWithZero ? logicalAddress : logicalAddress - 1;
        }

        /// <summary>
        ///     是否为寄存器位写（<c>4X</c> + <c>Bool</c> + <c>Count = 1</c>）：读-改-写，不走 FC06。
        /// </summary>
        private static bool IsRegisterBitWrite(AddressDescriptor address)
        {
            return ModbusArea.Normalize(address.Area) == ModbusArea.HoldingRegister
                && address.DataType == DataType.Bool
                && address.Count == 1;
        }

        /// <summary>
        ///     寄存器位写：FC03 读回该寄存器 → 改第 <see cref="AddressDescriptor.BitAddress" /> 位 → FC16 写回。
        /// </summary>
        /// <remarks>
        ///     Modbus 没有「写单个位」的功能码；FC22 Mask Write Register 虽专为此设计，但现场设备支持面差，
        ///     且 HSL 的 bool 写路径（<c>ReadWriteNetHelper.WriteBoolWithWord</c>）同样是读-改-写，
        ///     故此处按 HSL 同构走 FC03 + FC16。
        /// </remarks>
        private async Task<bool> WriteRegisterBitAsync(WriteRequest write, CancellationToken ct)
        {
            AddressDescriptor address = write.Address;
            int wireAddress = ToWireAddress(address.Address);
            bool desired = Convert.ToBoolean(write.Value);

            byte[] readFrame = await TransceiveAsync(
                _codec.Encode(new ProtocolRequest
                {
                    FunctionCode = 0x03,
                    SlaveAddress = _slaveAddress,
                    StartAddress = wireAddress,
                    Quantity = 1
                }), ct).ConfigureAwait(false);
            ProtocolResponse current = _codec.Decode(readFrame);

            if (!current.IsSuccess || current.Data is null || current.Data.Value.Length < 2)
            {
                _logger.LogError("Bit write read-back failed for address {AddressId}: {ErrorCode}",
                    address.Id, current.ErrorCode);
                return false;
            }

            Span<byte> canonicalRegister = stackalloc byte[2];
            ApplyDataFormat(current.Data.Value.Span[..2], canonicalRegister, _dataFormat);
            ushort registerValue = BinaryPrimitives.ReadUInt16BigEndian(canonicalRegister);
            ushort mask = (ushort)(1 << address.BitAddress);
            ushort updated = desired
                ? (ushort)(registerValue | mask)
                : (ushort)(registerValue & ~mask);

            Span<byte> canonicalPayload = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(canonicalPayload, updated);
            byte[] payload = new byte[2];
            ApplyDataFormat(canonicalPayload, payload, _dataFormat);

            byte[] writeFrame = await TransceiveAsync(
                _codec.Encode(new ProtocolRequest
                {
                    FunctionCode = 0x10,
                    SlaveAddress = _slaveAddress,
                    StartAddress = wireAddress,
                    Quantity = 1,
                    WriteData = payload
                }), ct).ConfigureAwait(false);

            return _codec.Decode(writeFrame).IsSuccess;
        }

        private ProtocolRequest CreateWriteRequest(WriteRequest write)
        {
            AddressDescriptor address = write.Address;
            object value = write.Value;

            bool isCoil = ModbusArea.Normalize(address.Area) == ModbusArea.Coil;

            // 检测是否是批量写入（值是数组）
            bool isArray = value is Array;
            byte[] writeData = ConvertToBytes(value, address.DataType);

            byte functionCode;

            if (isCoil)
            {
                functionCode = isArray ? (byte)0x0F : (byte)0x05;

                // FC 0x05 (WriteSingleCoil) 需要 2 字节: 0xFF00 = ON, 0x0000 = OFF
                if (functionCode == 0x05 && writeData.Length == 1)
                {
                    writeData = writeData[0] != 0
                        ? new byte[] { 0xFF, 0x00 }
                        : new byte[] { 0x00, 0x00 };
                }
            }
            else
            {
                // 寄存器写的唯一功能码规则：一个寄存器（≤2 字节）走 FC06，其余一律 FC16。
                // 只看 isArray 会让 >16 位的标量（Int32/Float32/Int64/Float64）落到 FC06，
                // 而 FC06 的 value 字段是 uint16 ⇒ 多出来的字节被静默丢弃。
                writeData = NormalizeRegisterWriteData(writeData);
                functionCode = (isArray || writeData.Length > 2) ? (byte)0x10 : (byte)0x06;
            }

            return new ProtocolRequest
            {
                FunctionCode = functionCode,
                SlaveAddress = _slaveAddress,
                StartAddress = ToWireAddress(address.Address),
                Quantity = isCoil
                    ? (isArray ? ((Array)value).Length : 1)
                    : Math.Max(1, writeData.Length / 2),
                WriteData = writeData
            };
        }

        /// <summary>
        ///     把寄存器写入的字节整理成整寄存器的偶数长度。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         1 字节（Int8/UInt8 标量）落在**高字节**——总线上一问一答的主路径读侧
        ///         <see cref="ExtractValue" /> 对单 Int8/UInt8 取 <c>data[0]</c>，两侧对称；
        ///         若不补齐，FC06 会拿到 1 字节 WriteData 并被映射成线圈语义（0xFF00/0x0000）。
        ///     </para>
        ///     <para>
        ///         任意奇数字节（<see cref="DataType.String" /> / <see cref="DataType.Bytes" />）
        ///         补 0x00 到整寄存器：半个寄存器无法上帧（FC16 的 byteCount 必须是偶数）。
        ///     </para>
        /// </remarks>
        private static byte[] NormalizeRegisterWriteData(byte[] writeData)
        {
            if (writeData.Length == 1)
            {
                return [writeData[0], 0x00];
            }

            if ((writeData.Length & 1) == 0)
            {
                return writeData;
            }

            byte[] padded = new byte[writeData.Length + 1];
            Array.Copy(writeData, padded, writeData.Length);
            return padded;
        }

        /// <summary>
        ///     从寄存器字节切片提取值。多寄存器数值先按 <see cref="ModbusDataFormat" /> 折算回
        ///     规范大端序，再用 <c>BinaryPrimitives</c> 读取；Bool 与 1 字节类型（Int8/UInt8）
        ///     无字序可言，不参与排列。
        /// </summary>
        /// <remarks>
        ///     入参由 <c>byte[]?</c> 改为 <c>ReadOnlyMemory&lt;byte&gt;</c>（非 Span——下方 Buffer 的
        ///     切片跨越 lambda/局部函数边界，ref-like 类型不可被捕获）—— 用点即取 <c>.Span</c> 仍零拷贝。
        ///     Data 可能是池化缓冲切片视图，提取同步即消费。<c>DataType.Bytes</c> 返回值进
        ///     <c>DataValue.RawValue</c> 长期持有 → 必须 <c>ToArray()</c> 物化 owned 副本
        ///     （与 FrameReader 交付纪律同）。
        /// </remarks>
        private object ExtractValue(ReadOnlyMemory<byte> data, AddressDescriptor address)
        {
            if (data.Length == 0)
            {
                return 0;
            }

            int count = Math.Max(1, address.Count);

            if (address.DataType == DataType.Bool)
            {
                if (count == 1)
                {
                    return data.Span[0] != 0;
                }

                int boolBytes = (count + 7) / 8;
                if (data.Length < boolBytes)
                {
                    throw new TransportException(ErrorCode.DataConversionFailed,
                        $"Insufficient data for {count} bool values: need {boolBytes} bytes, got {data.Length}");
                }

                bool[] bits = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    bits[i] = (data.Span[i / 8] & (1 << (i % 8))) != 0;
                }
                return bits;
            }

            if (address.DataType == DataType.String)
            {
                return System.Text.Encoding.ASCII.GetString(data.Span);
            }

            if (address.DataType == DataType.Bytes)
            {
                return data.ToArray(); // 物化 owned 副本（RawValue 长期持有，池化切片会被覆盖）
            }

            if (!address.DataType.IsFixedSize())
            {
                throw new TransportException(ErrorCode.DataConversionFailed,
                    $"Unsupported data type '{address.DataType}'");
            }

            int elementSize = address.DataType.GetByteSize();
            int requiredBytes = count * elementSize;
            if (data.Length < requiredBytes)
            {
                throw new TransportException(ErrorCode.DataConversionFailed,
                    $"Insufficient data for {count} {address.DataType} values: need {requiredBytes} bytes, got {data.Length}");
            }

            return address.DataType switch
            {
                DataType.Int8 => ExtractFixedValues(data, count, 1, static canonical => (sbyte)canonical[0]),
                DataType.UInt8 => ExtractFixedValues(data, count, 1, static canonical => canonical[0]),
                DataType.Int16 => ExtractFixedValues(data, count, 2, static canonical => BinaryPrimitives.ReadInt16BigEndian(canonical)),
                DataType.UInt16 => ExtractFixedValues(data, count, 2, static canonical => BinaryPrimitives.ReadUInt16BigEndian(canonical)),
                DataType.Int32 => ExtractFixedValues(data, count, 4, static canonical => BinaryPrimitives.ReadInt32BigEndian(canonical)),
                DataType.UInt32 => ExtractFixedValues(data, count, 4, static canonical => BinaryPrimitives.ReadUInt32BigEndian(canonical)),
                DataType.Float32 => ExtractFixedValues(data, count, 4, static canonical => BinaryPrimitives.ReadSingleBigEndian(canonical)),
                DataType.Int64 => ExtractFixedValues(data, count, 8, static canonical => BinaryPrimitives.ReadInt64BigEndian(canonical)),
                DataType.UInt64 => ExtractFixedValues(data, count, 8, static canonical => BinaryPrimitives.ReadUInt64BigEndian(canonical)),
                DataType.Float64 => ExtractFixedValues(data, count, 8, static canonical => BinaryPrimitives.ReadDoubleBigEndian(canonical)),
                _ => throw new TransportException(ErrorCode.DataConversionFailed,
                    $"Unsupported data type '{address.DataType}'")
            };
        }

        /// <summary>
        ///     元素宽度上界（Int64 / Float64 = 8 字节）—— <c>stackalloc</c> 规范序缓冲的固定长度。
        /// </summary>
        private const int MaxElementSize = 8;

        /// <summary>
        ///     规范大端序读取器。自定义委托是必需的：<c>ReadOnlySpan&lt;byte&gt;</c> 是 ref struct，
        ///     不能作 <c>Func&lt;,&gt;</c> 的类型实参。
        /// </summary>
        private delegate T CanonicalReader<T>(ReadOnlySpan<byte> canonical);

        /// <summary>
        ///     按元素宽度逐元素把 wire 字节折算成规范大端序后读取：<paramref name="count" /> == 1 返回标量，
        ///     否则返回 <typeparamref name="T" /> 数组（与原「Count &gt; 1 → 数组」交付语义一致）。
        /// </summary>
        private object ExtractFixedValues<T>(ReadOnlyMemory<byte> data, int count, int elementSize, CanonicalReader<T> reader)
            where T : struct
        {
            Span<byte> canonical = stackalloc byte[MaxElementSize];
            ReadOnlySpan<byte> source = data.Span;

            if (count == 1)
            {
                Span<byte> single = canonical[..elementSize];
                ApplyDataFormat(source[..elementSize], single, _dataFormat);
                return reader(single);
            }

            T[] values = new T[count];
            for (int i = 0; i < count; i++)
            {
                Span<byte> element = canonical[..elementSize];
                ApplyDataFormat(source.Slice(i * elementSize, elementSize), element, _dataFormat);
                values[i] = reader(element);
            }
            return values;
        }

        private byte[] ConvertToBytes(object value, DataType dataType)
        {
            // String / Bytes 没有固定元素宽度，按字节串整体处理：byte[] 本身也是 Array，
            // 走下面的逐元素路径时每个 byte 都会被当成独立值转换而抛
            // 「Cannot convert value to data type 'Bytes'」。
            if (dataType == DataType.Bytes && value is byte[] rawBytes)
            {
                return rawBytes;
            }

            if (dataType == DataType.String && value is string text)
            {
                return System.Text.Encoding.ASCII.GetBytes(text);
            }

            if (value is Array array)
            {
                if (dataType == DataType.Bool)
                {
                    int coilCount = array.Length;
                    int byteCount = (coilCount + 7) / 8;
                    byte[] result = new byte[byteCount];
                    for (int i = 0; i < coilCount; i++)
                    {
                        object? item = array.GetValue(i);
                        if (item is bool b && b)
                        {
                            result[i / 8] |= (byte)(1 << (i % 8));
                        }
                    }
                    return result;
                }

                List<byte> list = new List<byte>();
                for (int i = 0; i < array.Length; i++)
                {
                    list.AddRange(ConvertSingleToBytes(array.GetValue(i)!, dataType));
                }
                return list.ToArray();
            }

            return ConvertSingleToBytes(value, dataType);
        }

        /// <summary>
        ///     单值 → wire 字节：先取规范大端序字节，再按 <see cref="ModbusDataFormat" /> 折算成线上字序
        ///     （四种排列皆自反，故与读侧共用 <see cref="ApplyDataFormat" />）。
        ///     <c>DataType.Bytes</c> 是原始字节流、1 字节类型无字序可言，两者原样返回。
        /// </summary>
        private byte[] ConvertSingleToBytes(object value, DataType dataType)
        {
            byte[] canonical = dataType switch
            {
                DataType.Bool => [(byte)(Convert.ToBoolean(value) ? 1 : 0)],
                DataType.Int8 => [(byte)Convert.ToSByte(value)],
                DataType.UInt8 => [Convert.ToByte(value)],
                DataType.Int16 => WriteValue(Convert.ToInt16(value)),
                DataType.UInt16 => WriteValue(Convert.ToUInt16(value)),
                DataType.Int32 => WriteValue(Convert.ToInt32(value)),
                DataType.UInt32 => WriteValue(Convert.ToUInt32(value)),
                DataType.Float32 => WriteValue(Convert.ToSingle(value)),
                DataType.Int64 => WriteValue(Convert.ToInt64(value)),
                DataType.UInt64 => WriteValue(Convert.ToUInt64(value)),
                DataType.Float64 => WriteValue(Convert.ToDouble(value)),
                DataType.Bytes when value is byte[] bytes => bytes,
                _ => throw new TransportException(ErrorCode.DataConversionFailed,
                    $"Cannot convert value to data type '{dataType}'")
            };

            if (dataType == DataType.Bytes || canonical.Length <= 1)
            {
                return canonical;
            }

            byte[] wire = new byte[canonical.Length];
            ApplyDataFormat(canonical, wire, _dataFormat);
            return wire;
        }

        private static byte[] WriteValue(short value)
        {
            byte[] bytes = new byte[2];
            BinaryPrimitives.WriteInt16BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(ushort value)
        {
            byte[] bytes = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(int value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(uint value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(float value)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteSingleBigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(long value)
        {
            byte[] bytes = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(ulong value)
        {
            byte[] bytes = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
            return bytes;
        }

        private static byte[] WriteValue(double value)
        {
            byte[] bytes = new byte[8];
            BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
            return bytes;
        }

        /// <summary>
        ///     按 <paramref name="format" /> 在 wire 序与规范大端序之间换算。
        /// </summary>
        /// <remarks>
        ///     两级规则：<b>字序</b>（<see cref="ModbusDataFormat.MidLittleEndian" /> /
        ///     <see cref="ModbusDataFormat.LittleEndian" /> 反转 16 位字的先后）与
        ///     <b>字内字节序</b>（<see cref="ModbusDataFormat.MidBigEndian" /> /
        ///     <see cref="ModbusDataFormat.LittleEndian" /> 交换字内两字节）。两级互不依赖、各自自反，
        ///     故整个排列也是自反的 —— 读、写两个方向共用本方法。
        /// </remarks>
        private static void ApplyDataFormat(ReadOnlySpan<byte> source, Span<byte> destination, ModbusDataFormat format)
        {
            if (source.Length <= 1)
            {
                source.CopyTo(destination);
                return;
            }

            bool reverseWordOrder = format is ModbusDataFormat.MidLittleEndian or ModbusDataFormat.LittleEndian;
            bool swapBytesInWord = format is ModbusDataFormat.MidBigEndian or ModbusDataFormat.LittleEndian;
            int wordCount = source.Length / 2;

            for (int word = 0; word < wordCount; word++)
            {
                int sourceOffset = (reverseWordOrder ? wordCount - 1 - word : word) * 2;
                int destinationOffset = word * 2;

                if (swapBytesInWord)
                {
                    destination[destinationOffset] = source[sourceOffset + 1];
                    destination[destinationOffset + 1] = source[sourceOffset];
                }
                else
                {
                    destination[destinationOffset] = source[sourceOffset];
                    destination[destinationOffset + 1] = source[sourceOffset + 1];
                }
            }
        }

        /// <summary>
        ///     遗留 <see cref="Endian" /> 只有两态语义（大端族 → ABCD，小端族 → DCBA），
        ///     四模式请用 <see cref="ModbusDataFormat" /> 显式指定。
        /// </summary>
        private static ModbusDataFormat FromEndian(Endian endian)
        {
            return endian switch
            {
                Endian.LittleEndianLsb or Endian.LittleEndianMsb => ModbusDataFormat.LittleEndian,
                _ => ModbusDataFormat.BigEndian
            };
        }
    }
}
