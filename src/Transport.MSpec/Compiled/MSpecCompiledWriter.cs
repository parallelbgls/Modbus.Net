namespace Transport.MSpec.Compiled
{
    /// <summary>
    ///     编译式 codec 的写缓冲 —— 与 <see cref="Runtime.SerializeContext" /> 的写语义**逐字节一致**
    ///     （<c>WriteByte</c> = 当前位置起 8 位；<c>WriteBits</c> 为 MSB-first 位流；尾部半字节按 0 补齐）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         与 <see cref="Runtime.SerializeContext" /> 的差别只有两点，都不影响字节：
    ///         ① 用自带容量的 <c>byte[]</c> 而非 <c>List&lt;byte&gt;</c>（编码一次只分配输出数组本身）；
    ///         ② 没有 <c>frame</c> / <c>stuffed</c> / 延迟校验和这些帧面原语的簿记 —— 生成代码把
    ///         需要回填的校验和字段按「先写等宽占位、整帧写完再 <see cref="Patch" />」自行处理。
    ///     </para>
    /// </remarks>
    public sealed class MSpecCompiledWriter
    {
        private byte[] _buffer;
        private int _length;
        private byte _bitBuffer;
        private int _bitPosition;

        /// <summary>建立一个写缓冲（<paramref name="initialCapacity" /> 只影响扩容次数，不影响输出）。</summary>
        public MSpecCompiledWriter(int initialCapacity = 64)
        {
            _buffer = new byte[initialCapacity > 0 ? initialCapacity : 64];
            _length = 0;
            _bitPosition = 0;
            ByteOrder = Runtime.ByteOrder.BigEndian;
        }

        /// <summary>字节序（语料 <c>byteOrder</c> 属性 / 类型级默认；逐字段由生成代码设置）。</summary>
        public Runtime.ByteOrder ByteOrder { get; set; }

        /// <summary>已写入的**线上**字节数（含尚未 flush 的半字节，按 ceil 口径 —— 与引擎 <c>LengthInBytes</c> 同）。</summary>
        public int LengthInBytes => _bitPosition > 0 ? _length + 1 : _length;

        /// <summary>当前字节内已写入的位数（0–7，MSB-first；字节对齐时为 0）。</summary>
        /// <remarks>
        ///     帧面 <c>stuff</c> 原语要用它判「段是否落在字节边界上」（填充段是整字节产物，
        ///     半字节上做填充没有定义 —— 引擎 <c>SerializeContext.WriteEscapedSegment</c> 同口径）。
        /// </remarks>
        public int BitPosition => _bitPosition;

        /// <summary>当前类型的起始线上字节（引擎 <c>SerializeContext.CurrentTypeStart</c>；编码方向 <c>curPos</c> 相对它）。</summary>
        public int CurrentTypeStart { get; private set; }

        /// <summary>相对当前类型起点的偏移（引擎 <c>SerializeContext.PositionInCurrentType</c>，字节）。</summary>
        public int PositionInCurrentType => LengthInBytes - CurrentTypeStart;

        /// <summary>设置当前类型起点（生成代码在每个 <c>Enc_</c> 入口记录、出口复位）。</summary>
        public void SetTypeStart(int position) => CurrentTypeStart = position;

        /// <summary>写 1 位（MSB-first）。</summary>
        public void WriteBit(bool value)
        {
            if (value)
            {
                _bitBuffer |= (byte)(1 << (7 - _bitPosition));
            }

            _bitPosition++;
            if (_bitPosition == 8)
            {
                FlushByte(_bitBuffer);
                _bitBuffer = 0;
                _bitPosition = 0;
            }
        }

        /// <summary>写 <paramref name="bitCount" /> 位（MSB-first，取低位起算，与引擎 <c>WriteBits</c> 同）。</summary>
        public void WriteBits(long value, int bitCount)
        {
            for (int i = bitCount - 1; i >= 0; i--)
            {
                WriteBit(((value >> i) & 1) != 0);
            }
        }

        /// <summary>写 1 字节（= 当前位置起 8 位，不保证字节对齐）。</summary>
        public void WriteByte(byte value) => WriteBits(value, 8);

        /// <summary>写一串字节（逐字节走位流）。</summary>
        public void WriteBytes(ReadOnlySpan<byte> values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                WriteBits(values[i], 8);
            }
        }

        /// <summary>
        ///     追加一段**外部位流**（MSB-first，<paramref name="source" /> 的 bit 0 = 该字节的 bit 7）——
        ///     <c>[manual]</c> 处理器上下文的输出回灌用。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语义 = 「把 <paramref name="source" /> 的前 <paramref name="bitCount" /> 位接到本缓冲的
        ///         当前位偏移之后」，即引擎里「处理器直接写在活的父上下文上」的等价形态。整字节对齐时
        ///         （<paramref name="bitCount" /> 是 8 的倍数且本缓冲停在字节边界）与
        ///         <see cref="WriteBytes(ReadOnlySpan{byte})" /> 逐字节相同。
        ///     </para>
        ///     <para>
        ///         🔴 不接受「末字节补齐位」：<paramref name="bitCount" /> 必须来自真实写入位数
        ///         （<see cref="Runtime.SerializeContext.BitLength" />），否则补齐的 0 位会把后续字段推错位。
        ///         越界（<c>bitCount</c> &gt; <c>source.Length * 8</c>）直接抛 —— 静默截断会产出错帧。
        ///     </para>
        /// </remarks>
        /// <param name="source">外部位流（每个字节 MSB-first）。</param>
        /// <param name="bitCount">要追加的位数。</param>
        public void WriteBitsFrom(ReadOnlySpan<byte> source, int bitCount)
        {
            if (bitCount < 0 || bitCount > source.Length * 8)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bitCount),
                    $"bit count {bitCount} is outside the source stream ({source.Length} byte(s) = {source.Length * 8} bit(s))");
            }

            for (int i = 0; i < bitCount; i++)
            {
                int shift = 7 - (i & 7);
                WriteBit((source[i >> 3] & (1 << shift)) != 0);
            }
        }

        /// <summary>
        ///     写定宽 UTF-8 字符串（截断/零填充到 <paramref name="sizeInBits" /> 字节）——
        ///     与引擎 <c>WriteString</c> 逐字节同口径。
        /// </summary>
        public void WriteString(string value, int sizeInBits)
        {
            int sizeInBytes = sizeInBits / 8;
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
            byte[] padded = new byte[sizeInBytes];
            Array.Copy(bytes, padded, Math.Min(bytes.Length, sizeInBytes));
            WriteBytes(padded);
        }

        /// <summary>写无符号整数（按 <see cref="ByteOrder" />；超宽位按引擎口径截断）。</summary>
        public void WriteUnsigned(long value, int size)
        {
            if (size < 8)
            {
                WriteBits(value, size);
                return;
            }

            switch (size)
            {
                case 8:
                    WriteBits(value & 0xFF, 8);
                    return;
                case 16:
                    if (ByteOrder == Runtime.ByteOrder.BigEndian)
                    {
                        WriteBits(value & 0xFFFF, 16);
                    }
                    else
                    {
                        WriteBits(value & 0xFF, 8);
                        WriteBits((value >> 8) & 0xFF, 8);
                    }

                    return;
                case 24:
                    if (ByteOrder == Runtime.ByteOrder.BigEndian)
                    {
                        WriteBits((value >> 16) & 0xFF, 8);
                        WriteBits((value >> 8) & 0xFF, 8);
                        WriteBits(value & 0xFF, 8);
                    }
                    else
                    {
                        WriteBits(value & 0xFF, 8);
                        WriteBits((value >> 8) & 0xFF, 8);
                        WriteBits((value >> 16) & 0xFF, 8);
                    }

                    return;
                case 32:
                    if (ByteOrder == Runtime.ByteOrder.BigEndian)
                    {
                        WriteBits(value & 0xFFFFFFFFL, 32);
                    }
                    else
                    {
                        WriteBits(value & 0xFF, 8);
                        WriteBits((value >> 8) & 0xFF, 8);
                        WriteBits((value >> 16) & 0xFF, 8);
                        WriteBits((value >> 24) & 0xFF, 8);
                    }

                    return;
                case 64:
                    if (ByteOrder == Runtime.ByteOrder.BigEndian)
                    {
                        WriteBits(value, 64);
                    }
                    else
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            WriteBits((value >> (i * 8)) & 0xFF, 8);
                        }
                    }

                    return;
                default:
                    WriteBits(value, size);
                    return;
            }
        }

        /// <summary>写有符号整数（补码，按 <see cref="ByteOrder" />）。</summary>
        public void WriteSigned(long value, int size) => WriteUnsigned(value, size);

        /// <summary>写 32 位 IEEE754 浮点（按 <see cref="ByteOrder" />）。</summary>
        public void WriteFloat32(float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if ((ByteOrder == Runtime.ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            WriteBytes(bytes);
        }

        /// <summary>写 64 位 IEEE754 浮点（按 <see cref="ByteOrder" />）。</summary>
        public void WriteFloat64(double value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if ((ByteOrder == Runtime.ByteOrder.LittleEndian) != BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }

            WriteBytes(bytes);
        }

        /// <summary>回填一个字节（延迟校验和用；越界即抛，绝不静默错位）。</summary>
        public void Patch(int offset, byte value)
        {
            if (offset < 0 || offset >= _length)
            {
                throw new InvalidOperationException(
                    $"checksum backfill offset {offset} is outside the written frame (0..{_length - 1})");
            }

            _buffer[offset] = value;
        }

        /// <summary>
        ///     登记一条**延迟校验和**：先写等宽零占位（保证后续字段偏移正确），整帧写完后再求值回填。
        /// </summary>
        /// <remarks>
        ///     与引擎 <c>SerializeContext.PendingChecksumWrite</c> 同语义 —— 整帧校验必须看得见
        ///     排在自己后面的帧尾字节，所以只能等整帧写完再算。
        /// </remarks>
        /// <param name="width">字段宽度（字节）</param>
        /// <param name="compute">回填值计算（返回值长度必须等于 <paramref name="width" />）</param>
        public void AddPendingChecksum(int width, Func<byte[]> compute)
        {
            if (_bitPosition != 0)
            {
                throw new InvalidOperationException(
                    "a deferred checksum field must start on a byte boundary (the enclosing type had "
                    + $"{_bitPosition} pending bit(s) when it began).");
            }

            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            _pendingChecksums.Add(new PendingChecksum(_length, width, compute));
            for (int i = 0; i < width; i++)
            {
                WriteByte(0);
            }
        }

        /// <summary>执行全部延迟校验和回填（必须在 <see cref="ToArray" /> 之前调用）。</summary>
        public void ApplyPendingChecksums()
        {
            for (int i = 0; i < _pendingChecksums.Count; i++)
            {
                PendingChecksum pending = _pendingChecksums[i];
                byte[] bytes = pending.Compute();
                if (bytes.Length != pending.Width)
                {
                    throw new InvalidOperationException(
                        $"checksum backfill width mismatch: the field declared {pending.Width} byte(s) but the "
                        + $"expression produced {bytes.Length} — the frame layout would shift, so the write is rejected.");
                }

                for (int b = 0; b < bytes.Length; b++)
                {
                    Patch(pending.Offset + b, bytes[b]);
                }
            }

            _pendingChecksums.Clear();
        }

        private readonly List<PendingChecksum> _pendingChecksums = new();

        private readonly struct PendingChecksum
        {
            public PendingChecksum(int offset, int width, Func<byte[]> compute)
            {
                Offset = offset;
                Width = width;
                Compute = compute;
            }

            public int Offset { get; }

            public int Width { get; }

            public Func<byte[]> Compute { get; }
        }

        /// <summary>取成品字节（尾部半字节补 0，与引擎 <c>ToArray</c> 同）。</summary>
        public byte[] ToArray()
        {
            if (_bitPosition > 0)
            {
                FlushByte(_bitBuffer);
                _bitBuffer = 0;
                _bitPosition = 0;
            }

            byte[] result = new byte[_length];
            Array.Copy(_buffer, result, _length);
            return result;
        }

        private void FlushByte(byte value)
        {
            if (_length == _buffer.Length)
            {
                Array.Resize(ref _buffer, _buffer.Length * 2);
            }

            _buffer[_length++] = value;
        }
    }
}
