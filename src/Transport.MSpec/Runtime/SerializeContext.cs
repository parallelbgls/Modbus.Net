namespace Transport.MSpec.Runtime
{

    /// <summary>
    ///     编码期的写出上下文：持有输出缓冲、游标与变量表（由编译式读写原语驱动）。
    /// </summary>
    public class SerializeContext
    {
        private readonly List<byte> _buffer = [];
        public Dictionary<string, object> Variables { get; } = new();
        public ByteOrder ByteOrder { get; set; } = ByteOrder.BigEndian;
        public int Position => _buffer.Count;

        // Bit-level write state
        private byte _bitBuffer;
        private int _bitPosition; // 0-7, how many bits written in current byte

        // PLC4X parity: `curPos` is relative to the enclosing type's start (bytes —
        // plc4go GetPos() = pos/8). Track a stack of type start positions so nested
        // types each see their own relative curPos, mirroring the generated Java
        // `int startPos = writeBuffer.getPositionInBits()` per staticSerialize method.
        private readonly Stack<int> _typeStartStack = new();
        private readonly Stack<Dictionary<string, object>> _variableScopes = new();

        public void PushTypeScope(Dictionary<string, object>? scopeVariables = null)
        {
            _typeStartStack.Push(LengthInBytes);
            _variableScopes.Push(new Dictionary<string, object>(Variables));
            // PLC4X parity: each generated staticSerialize only sees its own values plus
            // explicitly passed parameters — ancestor values must not leak into nested
            // type expressions (an inner type's implicit payloadLength must not resolve
            Variables.Clear();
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

        public int CurrentTypeStart => _typeStartStack.Count > 0 ? _typeStartStack.Peek() : 0;

        public int PositionInCurrentType => LengthInBytes - CurrentTypeStart;

        public void WriteByte(byte value)
        {
            // PLC4X parity: pure bitstream — a byte field is 8 bits at the
            // current bit position, not necessarily byte-aligned.
            WriteBits(value, 8);
        }

        public void WriteBytes(byte[] values)
        {
            foreach (byte b in values)
            {
                WriteBits(b, 8);
            }
        }

        /// <summary>
        /// Write a single bit (MSB first within each byte).
        /// When 8 bits accumulate, flush to buffer.
        /// </summary>
        public void WriteBit(bool value)
        {
            if (value)
                _bitBuffer |= (byte)(1 << (7 - _bitPosition));
            _bitPosition++;
            if (_bitPosition == 8)
            {
                _buffer.Add(_bitBuffer);
                _bitBuffer = 0;
                _bitPosition = 0;
            }
        }

        /// <summary>
        /// Write an unsigned integer using only the specified number of bits (MSB first).
        /// </summary>
        public void WriteBits(long value, int bitCount)
        {
            for (int i = bitCount - 1; i >= 0; i--)
            {
                WriteBit(((value >> i) & 1) != 0);
            }
        }

        /// <summary>
        /// Flush any pending partial byte (pad remaining bits with 0).
        /// Must be called before finalizing output if bit-level writes were used.
        /// </summary>
        public void FlushBits()
        {
            if (_bitPosition > 0)
            {
                _buffer.Add(_bitBuffer);
                _bitBuffer = 0;
                _bitPosition = 0;
            }
        }

        public void WriteUInt16(ushort value)
        {
            if (ByteOrder == ByteOrder.BigEndian)
            {
                WriteBits(value, 16);
            }
            else
            {
                WriteBits(value & 0xFF, 8);
                WriteBits(value >> 8, 8);
            }
        }

        public void WriteInt16(short value) => WriteUInt16((ushort)value);

        public void WriteUInt32(uint value)
        {
            if (ByteOrder == ByteOrder.BigEndian)
            {
                WriteBits(value, 32);
            }
            else
            {
                WriteBits(value & 0xFF, 8);
                WriteBits((value >> 8) & 0xFF, 8);
                WriteBits((value >> 16) & 0xFF, 8);
                WriteBits(value >> 24, 8);
            }
        }

        public void WriteInt32(int value) => WriteUInt32((uint)value);

        public void WriteUInt64(ulong value)
        {
            if (ByteOrder == ByteOrder.BigEndian)
            {
                WriteBits((long)value, 64);
            }
            else
            {
                for (int i = 0; i < 8; i++)
                {
                    WriteBits((long)((value >> (i * 8)) & 0xFF), 8);
                }
            }
        }

        public void WriteInt64(long value) => WriteUInt64((ulong)value);

        public void WriteFloat32(float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian && ByteOrder == ByteOrder.BigEndian)
            {
                Array.Reverse(bytes);
            }
            else if (!BitConverter.IsLittleEndian && ByteOrder == ByteOrder.LittleEndian)
            {
                Array.Reverse(bytes);
            }

            WriteBytes(bytes);
        }

        public void WriteFloat64(double value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian && ByteOrder == ByteOrder.BigEndian)
            {
                Array.Reverse(bytes);
            }
            else if (!BitConverter.IsLittleEndian && ByteOrder == ByteOrder.LittleEndian)
            {
                Array.Reverse(bytes);
            }

            WriteBytes(bytes);
        }

        public void SetVariable(string name, object value) => Variables[name] = value;

        public object? GetVariable(string name) => Variables.GetValueOrDefault(name);

        public bool HasVariable(string name) => Variables.ContainsKey(name);

        /// <summary>线上字节快照（含尚未 flush 的半字节，按 ceil 口径；不 flush 缓冲）。</summary>
        /// <remarks>
        ///     与 <see cref="ToArray" /> 的差别只在「停在半字节」这一态：这里把正在攒的
        ///     那一位也交出去，调用方自己决定怎么处理补齐位。
        /// </remarks>
        /// <returns>已写字节（末字节可能是半字节状态的值）。</returns>
        public byte[] WireSnapshot()
        {
            if (_bitPosition == 0)
            {
                return _buffer.ToArray();
            }

            byte[] snapshot = new byte[_buffer.Count + 1];
            _buffer.CopyTo(snapshot, 0);
            snapshot[^1] = _bitBuffer;
            return snapshot;
        }

        /// <summary>已写入的真实位数（整字节数 × 8 + 半字节内已写位数）。</summary>
        /// <remarks>
        ///     <see cref="WireSnapshot" /> 只能回答 <c>ceil(bits / 8)</c> 个字节，末字节里
        ///     「真实写过的位」与「补齐的 0 位」分不开。跨上下文搬移位流时必须知道真实位数，
        ///     否则 10 bit 会被当成 16 bit 搬走（凭空多补 6 个 0 位）。
        /// </remarks>
        public int BitLength => (_buffer.Count * 8) + _bitPosition;

        public byte[] ToArray()
        {
            // Flush any trailing partial byte (zero-padded), mirroring
            // PLC4X WriteBufferByteBased.getBytes().
            FlushBits();
            return _buffer.ToArray();
        }

        /// <summary>
        /// Total byte length including any in-progress partial byte
        /// (PLC4X parity: getLengthInBytes = ceil(getLengthInBits / 8)).
        /// </summary>
        public int LengthInBytes => _bitPosition > 0 ? _buffer.Count + 1 : _buffer.Count;
    }
}
