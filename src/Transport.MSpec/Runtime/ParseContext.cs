namespace Transport.MSpec.Runtime
{

    /// <summary>
    ///     字节序标记：多字节整数在 Buffer / 语料读写时按 BigEndian 或 LittleEndian 排列。
    /// </summary>
    public enum ByteOrder
    {
        BigEndian,
        LittleEndian
    }

    /// <summary>
    ///     解码期的读取上下文：持有缓冲、游标与变量表（由编译式读写原语驱动）。
    /// </summary>
    public class ParseContext
    {
        /// <summary>
        ///     解码缓冲（彻底版零分配）：由 <c>byte[]</c> 改为
        ///     <see cref="ReadOnlyMemory{T}"/>，使 <c>Decode(ReadOnlyMemory&lt;byte&gt;)</c>
        ///     入口无需 <c>ToArray</c> 物化即可贯穿到逐字段读取（对齐时走 Span 快路径，0 分配）。
        ///     ⚠️ 仅 6 处直接索引/取长（引擎 3 处 + 协议生成侧 helper 3 处），
        ///     全部改用 <c>.Span</c> 访问；<c>.Length</c> 在 ReadOnlyMemory 上原生可用。
        /// </summary>
        public ReadOnlyMemory<byte> Buffer { get; }
        public int Position { get; set; }
        public Dictionary<string, object> Variables { get; } = new();
        public ByteOrder ByteOrder { get; set; } = ByteOrder.BigEndian;
        public List<string> Errors { get; } = [];
        public int StartPosition { get; set; }

        // Bit-level read state
        private int _bitPosition; // 0-7, current bit position within the current byte

        // PLC4X parity: every staticParse captures startPos at type entry; `curPos` in
        // expressions is the offset relative to the enclosing type's start (bytes — plc4go
        // GetPos() = pos/8 is the byte-based reference). Track a stack of type start
        // positions so nested types each see their own relative curPos.
        private readonly Stack<int> _typeStartStack = new();
        private readonly Stack<Dictionary<string, object>> _variableScopes = new();

        public void PushTypeScope(Dictionary<string, object>? scopeVariables = null)
        {
            _typeStartStack.Push(Position);
            _variableScopes.Push(new Dictionary<string, object>(Variables));
            // Decode keeps the accumulated variables visible to nested types: PLC4X
            // generated code passes values as explicit method parameters, but the
            // Transport runtime threads them through the context (checksum fields and
            // type references depend on it). Scope here only restores on exit so nested
            // writes cannot pollute the enclosing type.
            if (scopeVariables is not null)
            {
                foreach (KeyValuePair<string, object> kvp in scopeVariables)
                {
                    Variables[kvp.Key] = kvp.Value;
                }
            }
        }

        public void PopTypeScope()
        {
            if (_typeStartStack.Count > 0)
            {
                _typeStartStack.Pop();
            }

            if (_variableScopes.Count > 0)
            {
                Dictionary<string, object> snapshot = _variableScopes.Pop();
                Variables.Clear();
                foreach (KeyValuePair<string, object> kvp in snapshot)
                {
                    Variables[kvp.Key] = kvp.Value;
                }
            }
        }

        public int CurrentTypeStart => _typeStartStack.Count > 0 ? _typeStartStack.Peek() : StartPosition;

        public int PositionInCurrentType => Position - CurrentTypeStart;

        public ParseContext(byte[] buffer, int offset = 0)
            : this((ReadOnlyMemory<byte>)buffer, offset)
        {
        }

        public ParseContext(ReadOnlyMemory<byte> buffer, int offset = 0)
        {
            Buffer = buffer;
            Position = offset;
            StartPosition = offset;
        }

        public int Remaining => Buffer.Length - Position;

        /// <summary>当前字节内已消费的位数（0-7，MSB-first；见 <see cref="ReadBit"/>）。</summary>
        /// <remarks>
        ///     <c>0</c> = 游标停在字节边界。非 0 时 <see cref="Position"/> 指向的字节已被部分消费，
        ///     第一个完整未消费字节是 <c>Position + 1</c> —— 亚字节字段（<c>uint 7</c> 占 1 字节）
        ///     不能按「已消费整字节数」判断。
        /// </remarks>
        public int BitPosition => _bitPosition;

        /// <summary>
        ///     游标绝对定位（字节游标 + 字节内已消费位数）。
        /// </summary>
        /// <remarks>
        ///     给需要把读上下文交给外部处理器、再由处理器把新游标写回来的场景用
        ///     （语义 = 逐字段推进 <see cref="Position"/> 与位状态）。
        /// </remarks>
        /// <param name="position">新的字节游标（下一未消费字节）。</param>
        /// <param name="bitPosition">该字节内已消费的位数（0–7，MSB-first）。</param>
        public void Seek(int position, int bitPosition = 0)
        {
            Position = position;
            _bitPosition = bitPosition;
        }

        /// <summary>
        ///     读取单个字节：字节对齐（<c>_bitPosition == 0</c>）时走 Span 快路径
        ///     （0 分配、单次索引）；非对齐时退回位级慢路径（PLC4X parity：byte 字段是
        ///     "当前位置起 8 bit"，不保证字节对齐 —— 上游语料数十处位字段实证）。
        /// </summary>
        public byte ReadByte()
        {
            if (_bitPosition == 0 && Position < Buffer.Length)
            {
                return Buffer.Span[Position++];
            }

            return (byte)ReadBits(8);
        }

        /// <summary>
        ///     读取 <paramref name="count"/> 字节并**物化为新数组**（调用方拥有该数组）。
        ///     ⚠️ 这是分配路径 —— 仅供需要持有 byte[] 的外部调用方（engine ReadString/
        ///     ReadAsciiDecimal 已改走 <see cref="ReadBytesSpan"/>）。内部整数/浮点读取一律用
        ///     <see cref="ReadBytesSpan"/> 快路径避免分配。
        /// </summary>
        public byte[] ReadBytes(int count)
        {
            // 对齐快路径：直接切片复制（仍分配返回值，但省掉逐 bit 累积）。
            if (_bitPosition == 0 && Position + count <= Buffer.Length)
            {
                byte[] result = Buffer.Span.Slice(Position, count).ToArray();
                Position += count;
                return result;
            }

            // 非对齐慢路径：逐 bit 累积（位级双轨，不可移除 —— 非对齐语义是硬约束）。
            byte[] slow = new byte[count];
            for (int i = 0; i < count; i++)
            {
                slow[i] = (byte)ReadBits(8);
            }

            return slow;
        }

        /// <summary>
        ///     读取 <paramref name="count"/> 字节的**只读 Span 视图**（零分配快路径）。
        ///     字节对齐且足量时返回 <see cref="Buffer"/> 的切片（0 分配）；非对齐时退回
        ///     <see cref="ReadBytes"/> 物化（罕见，位级慢路径）。
        ///     ⚠️ 返回的 Span 指向 Buffer 底层数组（get-only，生命周期与本 context 同），
        ///     调用方必须**立即消费**、不得跨 await/存储（无 await 场景，安全）。
        /// </summary>
        public ReadOnlySpan<byte> ReadBytesSpan(int count)
        {
            if (_bitPosition == 0 && Position + count <= Buffer.Length)
            {
                ReadOnlySpan<byte> span = Buffer.Span.Slice(Position, count);
                Position += count;
                return span;
            }

            return ReadBytes(count);
        }

        /// <summary>
        /// Read a single bit (MSB first within each byte).
        /// </summary>
        public bool ReadBit()
        {
            if (Position >= Buffer.Length)
            {
                throw new MSpecBufferUnderrunException(Position);
            }

            bool bit = (Buffer.Span[Position] & (1 << (7 - _bitPosition))) != 0;
            _bitPosition++;
            if (_bitPosition == 8)
            {
                Position++;
                _bitPosition = 0;
            }
            return bit;
        }

        /// <summary>
        /// Read an unsigned integer using only the specified number of bits (MSB first).
        /// </summary>
        public long ReadBits(int bitCount)
        {
            long value = 0;
            for (int i = 0; i < bitCount; i++)
            {
                value = (value << 1) | (ReadBit() ? 1L : 0L);
            }
            return value;
        }

        public ushort ReadUInt16()
        {
            ReadOnlySpan<byte> b = ReadBytesSpan(2);
            return ByteOrder == ByteOrder.BigEndian
                ? (ushort)((b[0] << 8) | b[1])
                : (ushort)((b[1] << 8) | b[0]);
        }

        public short ReadInt16()
        {
            ReadOnlySpan<byte> b = ReadBytesSpan(2);
            return ByteOrder == ByteOrder.BigEndian
                ? (short)((b[0] << 8) | b[1])
                : (short)((b[1] << 8) | b[0]);
        }

        public uint ReadUInt32()
        {
            ReadOnlySpan<byte> b = ReadBytesSpan(4);
            return ByteOrder == ByteOrder.BigEndian
                ? (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3])
                : (uint)((b[3] << 24) | (b[2] << 16) | (b[1] << 8) | b[0]);
        }

        public int ReadInt32()
        {
            ReadOnlySpan<byte> b = ReadBytesSpan(4);
            return ByteOrder == ByteOrder.BigEndian
                ? (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]
                : (b[3] << 24) | (b[2] << 16) | (b[1] << 8) | b[0];
        }

        public ulong ReadUInt64()
        {
            ReadOnlySpan<byte> b = ReadBytesSpan(8);
            if (ByteOrder == ByteOrder.BigEndian)
            {
                return ((ulong)b[0] << 56) | ((ulong)b[1] << 48) | ((ulong)b[2] << 40) | ((ulong)b[3] << 32)
                    | ((ulong)b[4] << 24) | ((ulong)b[5] << 16) | ((ulong)b[6] << 8) | b[7];
            }

            return ((ulong)b[7] << 56) | ((ulong)b[6] << 48) | ((ulong)b[5] << 40) | ((ulong)b[4] << 32)
                | ((ulong)b[3] << 24) | ((ulong)b[2] << 16) | ((ulong)b[1] << 8) | b[0];
        }

        public long ReadInt64() => (long)ReadUInt64();

        public float ReadFloat32()
        {
            ReadOnlySpan<byte> src = ReadBytesSpan(4);
            // stackalloc 中转（0 堆分配）：仅当线上序与机器序不一致时翻转。
            Span<byte> tmp = stackalloc byte[4];
            src.CopyTo(tmp);
            if ((ByteOrder == ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                tmp.Reverse();
            }

            return BitConverter.ToSingle(tmp);
        }

        public double ReadFloat64()
        {
            ReadOnlySpan<byte> src = ReadBytesSpan(8);
            Span<byte> tmp = stackalloc byte[8];
            src.CopyTo(tmp);
            if ((ByteOrder == ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                tmp.Reverse();
            }

            return BitConverter.ToDouble(tmp);
        }

        public bool ReadBit(int bitIndex)
        {
            int byteIdx = bitIndex / 8;
            int bitIdx = bitIndex % 8;
            if (Position + byteIdx >= Buffer.Length)
            {
                throw new InvalidOperationException($"Cannot read bit at index {bitIndex}");
            }

            return (Buffer.Span[Position + byteIdx] & (1 << (7 - bitIdx))) != 0;
        }

        public void SetVariable(string name, object value)
        {
            Variables[name] = value;
        }

        public object? GetVariable(string name)
        {
            return Variables.GetValueOrDefault(name);
        }

        public bool HasVariable(string name) => Variables.ContainsKey(name);

        public ParseContext CreateSnapshot()
        {
            ParseContext snapshot = new(Buffer, Position)
            {
                ByteOrder = ByteOrder,
                StartPosition = StartPosition,
                _bitPosition = _bitPosition
            };
            foreach (KeyValuePair<string, object> kvp in Variables)
            {
                snapshot.Variables[kvp.Key] = kvp.Value;
            }

            return snapshot;
        }

        /// <summary>
        ///     当前解析位置处于多少层 [optional] 字段的解析子树内
        ///     （DecodeOptionalField 进入 try 前 ++、finally --）。
        ///     字段级 <c>[validation ... shouldFail=false]</c> 仅在 depth &gt; 0 时求值——
        ///     PLC4X parity：上游 validation 是类型 parse 的一部分（生成的 reader 代码），
        ///     其 ParseAssertError 只有被 FieldReaderOptional 包住时才有「复位 + null」
        ///     语义（FieldReaderOptional.go L56-59）；非 optional 路径上游抛
        ///     ParseValidationError（shouldFail=true/缺省，go 生成器
        ///     complex-type-template.go.ftlh L1349-1354）本就传播。引擎将求值范围
        ///     收窄到 optional 子树 = 只补 FieldReaderOptional 缺的第①类分支，
        ///     非 optional decode 语义零变化（全协议热路径防回归）。
        ///     ⚠️ 不参与 CreateSnapshot/RestoreFrom——快照只回滚读位置与变量，
        ///     depth 由 DecodeOptionalField 的 try/finally 配对管理。
        /// </summary>
        public int OptionalValidationDepth { get; set; }

        public void RestoreFrom(ParseContext snapshot)
        {
            Position = snapshot.Position;
            _bitPosition = snapshot._bitPosition;
            ByteOrder = snapshot.ByteOrder;
            Variables.Clear();
            foreach (KeyValuePair<string, object> kvp in snapshot.Variables)
            {
                Variables[kvp.Key] = kvp.Value;
            }
        }
    }
}
