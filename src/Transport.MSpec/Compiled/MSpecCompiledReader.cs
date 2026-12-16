using System.Buffers.Binary;

namespace Transport.MSpec.Compiled
{
    /// <summary>
    ///     编译式 codec 的读游标 —— 与 <see cref="Runtime.ParseContext" /> 的读取语义**逐字节一致**
    ///     （位级 MSB-first、非对齐 byte 走位流、越界抛 <see cref="Runtime.MSpecBufferUnderrunException" />），
    ///     但**不分配**：只持有一个 <see cref="ReadOnlySpan{T}" /> 与两个整数。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么不让生成代码直接用 <see cref="Runtime.ParseContext" />：那是引擎的求值上下文，
    ///         每帧要新建对象 + 变量字典 + 作用域快照。生成代码没有解释器，只需要「游标 + 字节序」，
    ///         所以用一个 <c>ref struct</c> 把成本压到零 —— 这正是编译式通道要拿回的每帧分配。
    ///     </para>
    ///     <para>
    ///         语义对照点（改动任何一条都必须同步引擎）：
    ///         <list type="bullet">
    ///             <item><c>ReadBit</c>：字节内 MSB-first，8 位攒满进下一字节；</item>
    ///             <item><c>ReadByte</c>：位对齐时直读，非对齐时按 8 位位流读；</item>
    ///             <item>越界：抛 <see cref="Runtime.MSpecBufferUnderrunException" />（调用方映射成 NeedMoreData）；</item>
    ///             <item>多字节整数：按 <see cref="ByteOrder" />，非对齐走位流。</item>
    ///         </list>
    ///     </para>
    /// </remarks>
    public ref struct MSpecCompiledReader
    {
        private readonly ReadOnlySpan<byte> _buffer;
        private readonly ReadOnlyMemory<byte> _memory;
        private int _position;
        private int _bitPosition;

        /// <summary>在给定窗口上建立游标（窗口长度即有效字节数）。</summary>
        public MSpecCompiledReader(ReadOnlySpan<byte> buffer)
        {
            _buffer = buffer;
            _memory = default;
            _position = 0;
            _bitPosition = 0;
            ByteOrder = Runtime.ByteOrder.BigEndian;
        }

        /// <summary>
        ///     在给定窗口上建立游标，**并保留底层 <see cref="ReadOnlyMemory{T}" /> 视图**。
        /// </summary>
        /// <remarks>
        ///     <c>[manual]</c> / <c>[array … terminated]</c> / <c>[validation]</c> 的求值表达式会把
        ///     <c>readBuffer</c> 交给 <c>STATIC_CALL</c> 处理器，而处理器签名收的是引擎的
        ///     <see cref="Runtime.ParseContext" />（一个**类**）—— <c>ref struct</c> 装不进
        ///     <c>object?</c>。因此这些字段需要能从本游标重建一个同窗口的 <see cref="Runtime.ParseContext" />：
        ///     只有经本构造器建立的游标才带 <see cref="Memory" />，纯 span 构造（探针通道）不带，
        ///     用到时显式失败而不是猜。
        /// </remarks>
        public MSpecCompiledReader(ReadOnlyMemory<byte> buffer)
        {
            _buffer = buffer.Span;
            _memory = buffer;
            _position = 0;
            _bitPosition = 0;
            ByteOrder = Runtime.ByteOrder.BigEndian;
        }

        /// <summary>字节序（语料 <c>byteOrder</c> 属性 / 类型级默认；逐字段由生成代码设置）。</summary>
        public Runtime.ByteOrder ByteOrder { get; set; }

        /// <summary>当前字节游标（下一字节起点）。</summary>
        public int Position => _position;

        /// <summary>
        ///     当前类型的起始字节（引擎 <c>ParseContext.CurrentTypeStart</c>）：<c>curPos</c>
        ///     与 terminated 谓词的 <c>typeStart</c> 都相对它。生成代码在每个 <c>Dec_</c> 入口
        ///     用 <see cref="SetTypeStart" /> 记录、出口复位。
        /// </summary>
        public int CurrentTypeStart { get; private set; }

        /// <summary>相对当前类型起点的偏移（引擎 <c>ParseContext.PositionInCurrentType</c>，字节）。</summary>
        public int PositionInCurrentType => _position - CurrentTypeStart;

        /// <summary>设置当前类型起点（<see cref="CurrentTypeStart" />）。</summary>
        public void SetTypeStart(int position) => CurrentTypeStart = position;

        /// <summary>当前字节内已消费位数（0–7，MSB-first）。</summary>
        public int BitPosition => _bitPosition;

        /// <summary>窗口内剩余字节数（含尚未消费的半字节所在字节）。</summary>
        public int Remaining => _buffer.Length - _position;

        /// <summary>整帧窗口（<c>readBuffer</c> 类谓词用；生成代码自己不做 peek 时不用）。</summary>
        public ReadOnlySpan<byte> Buffer => _buffer;

        /// <summary>
        ///     整帧窗口的内存视图（重建 <see cref="Runtime.ParseContext" /> 用）。
        ///     经 <see cref="MSpecCompiledReader(ReadOnlyMemory{byte})" /> 构造时非空。
        /// </summary>
        public ReadOnlyMemory<byte> Memory => _memory;

        /// <summary>保存游标（<c>[optional]</c> 的回滚点：位置 + 位内偏移，不含字节序）。</summary>
        public (int Position, int BitPosition) Mark() => (_position, _bitPosition);

        /// <summary>回滚到 <see cref="Mark" /> 保存的游标（E2：<c>[optional]</c> 子树失败复位）。</summary>
        public void Rewind((int Position, int BitPosition) mark)
        {
            _position = mark.Position;
            _bitPosition = mark.BitPosition;
        }

        /// <summary>
        ///     绝对定位游标（手动字段处理器回写位置用；<c>[peek]</c> 的相对位移按
        ///     <see cref="Mark" /> 的当前位置 + offset 计算）。
        /// </summary>
        public void Seek(int position, int bitPosition = 0)
        {
            _position = position;
            _bitPosition = bitPosition;
        }

        /// <summary>跳过 <paramref name="count" /> 个整字节（位对齐时直接移动游标）。</summary>
        /// <remarks>
        ///     位对齐（<c>_bitPosition == 0</c>）是解码/探针的绝对主流路径 ⇒ 直接推进游标并做一次
        ///     越界判断；非位对齐时才逐字节走 <see cref="ReadByte" />（会把位游标吃完）。
        ///     探针里连续 <c>[reserved]</c> 段的代价就从「每字节一次读判」降到一次比较
        ///     （MC 3E 信封有 6 个 reserved 字段）。
        /// </remarks>
        public void Skip(int count)
        {
            if (count <= 0)
            {
                return;
            }

            if (_bitPosition == 0)
            {
                if (_position + count > _buffer.Length)
                {
                    throw new Runtime.MSpecBufferUnderrunException(_position);
                }

                _position += count;
                return;
            }

            for (int i = 0; i < count; i++)
            {
                ReadByte();
            }
        }

        /// <summary>读 1 位（MSB-first）。</summary>
        public bool ReadBit()
        {
            if (_position >= _buffer.Length)
            {
                throw new Runtime.MSpecBufferUnderrunException(_position);
            }

            bool bit = (_buffer[_position] & (1 << (7 - _bitPosition))) != 0;
            _bitPosition++;
            if (_bitPosition == 8)
            {
                _position++;
                _bitPosition = 0;
            }

            return bit;
        }

        /// <summary>读 <paramref name="bitCount" /> 位（MSB-first，零分配）。</summary>
        public long ReadBits(int bitCount)
        {
            long value = 0;
            for (int i = 0; i < bitCount; i++)
            {
                value = (value << 1) | (ReadBit() ? 1L : 0L);
            }

            return value;
        }

        /// <summary>读 1 字节（位对齐直读，非对齐走位流）。</summary>
        public byte ReadByte()
        {
            if (_bitPosition == 0 && _position < _buffer.Length)
            {
                return _buffer[_position++];
            }

            return (byte)ReadBits(8);
        }

        /// <summary>读 <paramref name="count" /> 字节的只读视图（对齐且足量时零分配）。</summary>
        public ReadOnlySpan<byte> ReadBytesSpan(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            if (_bitPosition == 0)
            {
                if (_position + count > _buffer.Length)
                {
                    throw new Runtime.MSpecBufferUnderrunException(_position);
                }

                ReadOnlySpan<byte> span = _buffer.Slice(_position, count);
                _position += count;
                return span;
            }

            byte[] slow = new byte[count];
            for (int i = 0; i < count; i++)
            {
                slow[i] = (byte)ReadBits(8);
            }

            return slow;
        }

        /// <summary>读 <paramref name="count" /> 字节的独立数组（调用方持有）。</summary>
        public byte[] ReadBytes(int count) => ReadBytesSpan(count).ToArray();

        /// <inheritdoc cref="ReadUnsigned(int)" />
        public byte ReadUInt8() => ReadByte();

        /// <inheritdoc cref="ReadUnsigned(int)" />
        public ushort ReadUInt16() => (ushort)ReadUnsigned(16);

        /// <inheritdoc cref="ReadUnsigned(int)" />
        public uint ReadUInt24() => (uint)ReadUnsigned(24);

        /// <inheritdoc cref="ReadUnsigned(int)" />
        public uint ReadUInt32() => (uint)ReadUnsigned(32);

        /// <inheritdoc cref="ReadUnsigned(int)" />
        public ulong ReadUInt64() => (ulong)ReadUnsigned(64);

        /// <summary>无符号整数读取（按 <see cref="ByteOrder" />；字节对齐走 <see cref="BinaryPrimitives" /> 直读，非对齐回落位流）。</summary>
        /// <remarks>
        ///     <para>
        ///         <b>字节对齐快路径</b>（多字段信封的帧长成本）：位偏移为 0 且位宽是 8 的整数倍
        ///         （16…64）时按字节直读 —— 宽 2/4/8 是一次 <see cref="BinaryPrimitives" />
        ///         非对齐 load（x86 上即 <c>movzx</c>/<c>bswap</c>），宽 3/5/6/7 是定长字节汇总。
        ///         改前每个字段都要「切片 + 逐字节移位/或」，这类多字段信封（9–12 字节）
        ///         的成帧成本主要付在这里。
        ///         单字节不走快路径：<see cref="ReadByte" /> 的位对齐分支已经是「一次判断 + 一次取字节」，
        ///         再套一层 <c>Slice</c> 只会更慢（实测口径见 <c>CompiledReaderAlignmentBenchmarks</c>）。
        ///     </para>
        ///     <para>
        ///         <b>逐值等价口径</b>（改任何一条都必须同步
        ///         <c>MSpecCompiledReaderAlignmentTests</c> 的 A/B 对拍）：
        ///         宽 8/16/24/32/64 按 <see cref="ByteOrder" />（引擎 <c>ReadUnsignedInt</c>
        ///         同尺寸分支）；宽 40/48/56 在引擎侧落到 <c>ReadBits</c> 的位流分支 ——
        ///         那条分支**与字节序无关**（MSB-first 累积 ⇒ 大端汇总），本快路径照抄，
        ///         不把字节序语义偷偷加进这些位宽。
        ///     </para>
        ///     <para>
        ///         位宽不是 8 的整数倍、或位偏移非 0，一律回落逐位循环（<see cref="ReadBits" />
        ///         / <see cref="ReadBytesSpan" /> 的位流分支）—— 快路径只在它能证明等价的地方走。
        ///     </para>
        /// </remarks>
        public long ReadUnsigned(int size)
        {
            if (size >= 16 && size <= 64 && (size & 7) == 0 && _bitPosition == 0)
            {
                return ReadUnsignedAligned(size >> 3);
            }

            // 位级双轨（与引擎 Reader 相同）：非标准位宽走位流；标准位宽一律经
            // ReadBytesSpan 取字节 —— 位对齐时那是零分配切片，非对齐时它自己退化成
            // 逐 8 位位流读取，所以小端非对齐的字节序语义与引擎逐值一致。
            switch (size)
            {
                case 8:
                    return ReadByte();
                case 16:
                {
                    ReadOnlySpan<byte> b = ReadBytesSpan(2);
                    return ByteOrder == Runtime.ByteOrder.BigEndian
                        ? (long)((b[0] << 8) | b[1])
                        : (long)((b[1] << 8) | b[0]);
                }

                case 24:
                {
                    ReadOnlySpan<byte> b = ReadBytesSpan(3);
                    return ByteOrder == Runtime.ByteOrder.BigEndian
                        ? (long)((b[0] << 16) | (b[1] << 8) | b[2])
                        : (long)((b[2] << 16) | (b[1] << 8) | b[0]);
                }

                case 32:
                {
                    ReadOnlySpan<byte> b = ReadBytesSpan(4);
                    return ByteOrder == Runtime.ByteOrder.BigEndian
                        ? (long)(((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3])
                        : (long)(((uint)b[3] << 24) | ((uint)b[2] << 16) | ((uint)b[1] << 8) | b[0]);
                }

                case 64:
                {
                    ReadOnlySpan<byte> b = ReadBytesSpan(8);
                    ulong value = ByteOrder == Runtime.ByteOrder.BigEndian
                        ? ((ulong)b[0] << 56) | ((ulong)b[1] << 48) | ((ulong)b[2] << 40) | ((ulong)b[3] << 32)
                          | ((ulong)b[4] << 24) | ((ulong)b[5] << 16) | ((ulong)b[6] << 8) | b[7]
                        : ((ulong)b[7] << 56) | ((ulong)b[6] << 48) | ((ulong)b[5] << 40) | ((ulong)b[4] << 32)
                          | ((ulong)b[3] << 24) | ((ulong)b[2] << 16) | ((ulong)b[1] << 8) | b[0];
                    return unchecked((long)value);
                }

                default:
                    return ReadBits(size);
            }
        }

        /// <summary>
        ///     字节对齐的无符号直读 —— <see cref="ReadUnsigned" /> 的快路径（<paramref name="byteCount" /> = 2…8）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         调用方（<see cref="ReadUnsigned" />）已保证位偏移为 0，所以这里只需一次窗口越界判断 +
        ///         一次切片。宽 2/4/8 走 <see cref="BinaryPrimitives" />（大端/小端各一条），宽 3/5/6/7
        ///         走定长汇总 —— 取值与改前的「切片 + 逐字节移位/或」逐位相同。
        ///     </para>
        ///     <para>
        ///         🔴 单字节（<c>uint 8</c> / <c>byte</c>）**不进这里**：<see cref="ReadByte" /> 的位对齐
        ///         分支本身就是「一次判断 + 一次取字节」，多一次 <c>Slice</c> 只会更慢 ——
        ///         <see cref="ReadUnsigned" /> 因此把 8 位留给 <see cref="ReadByte" />（与改前逐值逐速一致）。
        ///     </para>
        /// </remarks>
        private long ReadUnsignedAligned(int byteCount)
        {
            if (_position + byteCount > _buffer.Length)
            {
                throw new Runtime.MSpecBufferUnderrunException(_position);
            }

            ReadOnlySpan<byte> bytes = _buffer.Slice(_position, byteCount);
            _position += byteCount;
            bool littleEndian = ByteOrder == Runtime.ByteOrder.LittleEndian;

            switch (byteCount)
            {
                case 1:
                    return bytes[0];
                case 2:
                    return littleEndian
                        ? BinaryPrimitives.ReadUInt16LittleEndian(bytes)
                        : BinaryPrimitives.ReadUInt16BigEndian(bytes);
                case 3:
                    return littleEndian
                        ? (long)((uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16)))
                        : (long)((uint)((bytes[0] << 16) | (bytes[1] << 8) | bytes[2]));
                case 4:
                    return littleEndian
                        ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
                        : BinaryPrimitives.ReadUInt32BigEndian(bytes);
                case 8:
                    return unchecked((long)(littleEndian
                        ? BinaryPrimitives.ReadUInt64LittleEndian(bytes)
                        : BinaryPrimitives.ReadUInt64BigEndian(bytes)));
                default:
                    // 5/6/7 字节（语料 uint 40/48/56）：引擎侧落 ReadBits 位流 ⇒ MSB-first 累积，
                    // **与字节序无关**。照抄这一口径（大端汇总），不引入字节序语义。
                    ulong accumulated = 0;
                    for (int i = 0; i < byteCount; i++)
                    {
                        accumulated = (accumulated << 8) | bytes[i];
                    }

                    return unchecked((long)accumulated);
            }
        }

        /// <summary>有符号整数读取（补码；24 位与非标准位宽按引擎的符号扩展口径）。</summary>
        public long ReadSigned(int size)
        {
            long raw = ReadUnsigned(size);
            if (size is 64 or 8 or 16 or 24 or 32)
            {
                return size switch
                {
                    8 => (sbyte)raw,
                    16 => (short)raw,
                    24 => (raw << 40) >> 40,
                    32 => (int)raw,
                    _ => raw
                };
            }

            long signBit = 1L << (size - 1);
            return (raw & signBit) != 0 ? raw | (~0L << size) : raw;
        }

        /// <summary>读 32 位 IEEE754 浮点（按 <see cref="ByteOrder" />）。</summary>
        public float ReadFloat32()
        {
            ReadOnlySpan<byte> src = ReadBytesSpan(4);
            Span<byte> tmp = stackalloc byte[4];
            src.CopyTo(tmp);
            if ((ByteOrder == Runtime.ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                tmp.Reverse();
            }

            return BitConverter.ToSingle(tmp);
        }

        /// <summary>读 64 位 IEEE754 浮点（按 <see cref="ByteOrder" />）。</summary>
        public double ReadFloat64()
        {
            ReadOnlySpan<byte> src = ReadBytesSpan(8);
            Span<byte> tmp = stackalloc byte[8];
            src.CopyTo(tmp);
            if ((ByteOrder == Runtime.ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                tmp.Reverse();
            }

            return BitConverter.ToDouble(tmp);
        }

        /// <summary>读定宽字符串（UTF-8，截断到首个 NUL，与引擎 <c>ReadString</c> 同口径）。</summary>
        public string ReadString(int sizeInBits)
        {
            int sizeInBytes = sizeInBits / 8;
            ReadOnlySpan<byte> bytes = ReadBytesSpan(sizeInBytes);
            int end = bytes.IndexOf((byte)0);
            return System.Text.Encoding.UTF8.GetString(end >= 0 ? bytes.Slice(0, end) : bytes);
        }
    }
}
