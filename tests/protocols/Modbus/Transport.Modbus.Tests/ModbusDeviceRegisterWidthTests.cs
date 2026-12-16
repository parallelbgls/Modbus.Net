using Microsoft.Extensions.Logging.Abstractions;
using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests
{

    /// <summary>
    ///     寄存器宽度 → 功能码选择、读取数量口径、String / Bytes 类型的线上字节锁。
    /// </summary>
    /// <remarks>
    ///     三条数据正确性缺陷的回归锁：
    ///     <list type="number">
    ///         <item>宽度 &gt; 16 位的标量写被截成 1 个寄存器（静默丢数据）；</item>
    ///         <item><c>Count &gt; 1</c> 多寄存器读的数量算错并抛越界；</item>
    ///         <item>String / Bytes 数据类型两端不可用。</item>
    ///     </list>
    ///     所有断言都钉在**线上帧字节**上（含 MBAP 头 / 事务号 / CRCl），
    ///     不看内部字段，避免「口径改了但字节没对」的假绿。
    /// </remarks>
    public class ModbusDeviceRegisterWidthTests
    {
        private const byte UnitId = 0x01;

        // 缺陷 1：> 16 位标量写必须走 FC16，且两个字都要上帧

        [Fact]
        public async Task WriteAsync_UInt32Scalar_ShouldUseFC16WithBothRegisters()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 2));

            AddressDescriptor address = Reg("u32", 100, DataType.UInt32);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, 0xAABBCCDDu)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：00 01 00 00 00 06 01 06 00 64 AA BB —— 低字 CCDD 丢失
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x02, 0x04, 0xAA, 0xBB, 0xCC, 0xDD
                ],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_Float32Scalar_ShouldEmitIeee754Bytes()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 2));

            AddressDescriptor address = Reg("f32", 100, DataType.Float32);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, 1.5f)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：… 06 00 64 3F C0 —— 尾字 0000 丢失
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x02, 0x04, 0x3F, 0xC0, 0x00, 0x00
                ],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_Int64Scalar_ShouldEmitFourRegisters()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 4));

            AddressDescriptor address = Reg("i64", 100, DataType.Int64);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, 1L)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：… 06 00 64 00 00 —— 8 字节值只剩 2 字节
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0F, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x04, 0x08,
                    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01
                ],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_Int32Scalar_Rtu_ShouldUseFC16()
        {
            ScriptedTransport transport = new();
            ModbusDevice device = new("rtu", "RtuDevice", transport, new ModbusRtuMSpecCodec(),
                NullLogger<ModbusDevice>.Instance);

            // RTU 写回显响应：unit + FC10 + addr(2) + qty(2) + CRC
            transport.EnqueueResponse(BuildRtuEchoResponse(0x10, 100, 2));

            AddressDescriptor address = Reg("i32", 100, DataType.Int32);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, 0x00010002)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：01 06 00 64 00 01 09 D5 —— 只写 0001
            // 期望：01 10 00 64 00 02 04 00 01 00 02 + CRC(低字节在前) 24 75
            AssertFrame(
                [
                    0x01, 0x10, 0x00, 0x64, 0x00, 0x02, 0x04,
                    0x00, 0x01, 0x00, 0x02,
                    0x24, 0x75
                ],
                transport.GetSentData()[0],
                crcTailBytes: 2);
        }

        // 缺陷 2：Count > 1 的读取数量 = ceil(元素字节 / 2) × Count

        [Fact]
        public async Task ReadAsync_Int32Count2_ShouldRequestFourRegistersAndReturnTwoValues()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpReadResponse(0x03,
                [0x00, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x04]));

            AddressDescriptor address = Reg("i32x2", 100, DataType.Int32);
            address.Count = 2;
            ReadResult result = await device.ReadAsync([address]);

            // 修复前：qty = 0x0002（应 4）
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x03, 0x00, 0x64, 0x00, 0x04],
                transport.GetSentData()[0]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            int[] values = Assert.IsType<int[]>(result.Values["i32x2"].RawValue);
            Assert.Equal(new[] { 65538, 196612 }, values); // 0x00010002 / 0x00030004
        }

        [Fact]
        public async Task ReadAsync_Int64Count2_ShouldRequestEightRegistersWithoutOutOfRange()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            byte[] sixteen = new byte[16];
            for (int i = 0; i < 8; i++)
            {
                sixteen[15 - i] = (byte)(i + 1);
            }

            transport.EnqueueResponse(BuildTcpReadResponse(0x03, sixteen));

            AddressDescriptor address = Reg("i64x2", 100, DataType.Int64);
            address.Count = 2;
            ReadResult result = await device.ReadAsync([address]);

            // 修复前：qty = 0x0002，随后切片抛 ArgumentOutOfRangeException
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x03, 0x00, 0x64, 0x00, 0x08],
                transport.GetSentData()[0]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            long[] values = Assert.IsType<long[]>(result.Values["i64x2"].RawValue);
            Assert.Equal(2, values.Length);
        }

        // 缺陷 3：String / Bytes —— 寄存器数组 ↔ byte[] 双向

        [Fact]
        public async Task ReadAsync_StringCount6_ShouldRequestSixRegistersAndDecodeAscii()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpReadResponse(0x03,
                "ABCDEFGHIJKL"u8.ToArray()));

            AddressDescriptor address = Reg("text", 100, DataType.String);
            address.Count = 6;
            ReadResult result = await device.ReadAsync([address]);

            // 修复前：抛 NotSupportedException「DataType String has variable size」
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x03, 0x00, 0x64, 0x00, 0x06],
                transport.GetSentData()[0]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.Equal("ABCDEFGHIJKL", result.Values["text"].RawValue);
        }

        [Fact]
        public async Task ReadAsync_BytesCount4_ShouldReturnOwnedByteArray()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpReadResponse(0x03,
                [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08]));

            AddressDescriptor address = Reg("blob", 100, DataType.Bytes);
            address.Count = 4;
            ReadResult result = await device.ReadAsync([address]);

            // 修复前：抛 NotSupportedException「DataType Bytes has variable size」
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x03, 0x00, 0x64, 0x00, 0x04],
                transport.GetSentData()[0]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, Assert.IsType<byte[]>(result.Values["blob"].RawValue));
        }

        [Fact]
        public async Task WriteAsync_String_ShouldSendAsciiBytesViaFC16()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 2));

            AddressDescriptor address = Reg("text", 100, DataType.String);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, "ABCD")]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：抛「Cannot convert value to data type 'String'」
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x02, 0x04, 0x41, 0x42, 0x43, 0x44
                ],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_BytesEvenLength_ShouldSendRawBytesViaFC16()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 2));

            AddressDescriptor address = Reg("blob", 100, DataType.Bytes);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, new byte[] { 1, 2, 3, 4 })]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 修复前：抛「Cannot convert value to data type 'Bytes'」
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x02, 0x04, 0x01, 0x02, 0x03, 0x04
                ],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_BytesOddLength_ShouldPadToWholeRegister()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 100, 2));

            AddressDescriptor address = Reg("blob", 100, DataType.Bytes);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, new byte[] { 1, 2, 3 })]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 半个寄存器不能上帧：补 0x00 到 2 个寄存器（byteCount 必须是偶数）
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x64, 0x00, 0x02, 0x04, 0x01, 0x02, 0x03, 0x00
                ],
                transport.GetSentData()[0]);
        }

        // 反向护栏：既有正确路径逐字节不变

        [Theory]
        [InlineData(DataType.UInt64, 1, 0x0004)]
        [InlineData(DataType.Int64, 1, 0x0004)]
        [InlineData(DataType.Float64, 1, 0x0004)]
        [InlineData(DataType.Int32, 1, 0x0002)]
        [InlineData(DataType.Float32, 1, 0x0002)]
        [InlineData(DataType.UInt16, 1, 0x0001)]
        [InlineData(DataType.Int8, 1, 0x0001)]
        [InlineData(DataType.Int16, 2, 0x0002)]
        [InlineData(DataType.UInt16, 2, 0x0002)]
        [InlineData(DataType.Int32, 2, 0x0004)]
        [InlineData(DataType.UInt64, 2, 0x0008)]
        public async Task ReadAsync_RegisterQuantity_ShouldFollowElementByteWidth(
            DataType dataType, int count, int expectedQuantity)
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            int byteCount = expectedQuantity * 2;
            transport.EnqueueResponse(BuildTcpReadResponse(0x03, new byte[byteCount]));

            AddressDescriptor address = Reg("r", 100, dataType);
            address.Count = count;
            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);

            byte[] expected =
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x03, 0x00, 0x64,
                (byte)(expectedQuantity >> 8), (byte)(expectedQuantity & 0xFF)
            ];
            AssertFrame(expected, transport.GetSentData()[0]);
        }

        [Fact]
        public async Task ReadAsync_BoolCount16_Coils_ShouldKeepSixteenCoilQuantity()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpReadResponse(0x01, [0xFF, 0xFF]));

            AddressDescriptor address = new()
            {
                Id = "coils",
                Area = "0X",
                Address = 0,
                Count = 16,
                DataType = DataType.Bool
            };
            ReadResult result = await device.ReadAsync([address]);

            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x01, 0x00, 0x00, 0x00, 0x10],
                transport.GetSentData()[0]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            bool[] values = Assert.IsType<bool[]>(result.Values["coils"].RawValue);
            Assert.Equal(16, values.Length);
        }

        [Fact]
        public async Task WriteAsync_SingleUInt16_ShouldKeepFC06AndValueBytes()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x06, 10, 12345));

            AddressDescriptor address = Reg("reg", 10, DataType.UInt16);
            WriteResult result = await device.WriteAsync([new WriteRequest(address, (ushort)12345)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x06, 0x00, 0x0A, 0x30, 0x39],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_SingleBool_ShouldKeepFC05CoilSemantics()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x05, 5, 0xFF00));

            AddressDescriptor address = new()
            {
                Id = "coil",
                Area = "0X",
                Address = 5,
                Count = 1,
                DataType = DataType.Bool
            };
            WriteResult result = await device.WriteAsync([new WriteRequest(address, true)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(
                [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, UnitId, 0x05, 0x00, 0x05, 0xFF, 0x00],
                transport.GetSentData()[0]);
        }

        [Fact]
        public async Task WriteAsync_UInt16Array_ShouldKeepFC16()
        {
            (ModbusDevice device, ScriptedTransport transport) = CreateTcpDevice();
            transport.EnqueueResponse(BuildTcpEchoResponse(0x0001, 0x10, 0, 2));

            AddressDescriptor address = Reg("regs", 0, DataType.UInt16);
            address.Count = 2;
            WriteResult result = await device.WriteAsync([new WriteRequest(address, new ushort[] { 100, 200 })]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(
                [
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, UnitId,
                    0x10, 0x00, 0x00, 0x00, 0x02, 0x04, 0x00, 0x64, 0x00, 0xC8
                ],
                transport.GetSentData()[0]);
        }

        // 辅助

        private static AddressDescriptor Reg(string id, int address, DataType dataType) => new()
        {
            Id = id,
            Area = "4X",
            Address = address,
            Count = 1,
            DataType = dataType
        };

        private static (ModbusDevice Device, ScriptedTransport Transport) CreateTcpDevice()
        {
            ScriptedTransport transport = new();
            ModbusDevice device = new("tcp", "TcpDevice", transport, new ModbusTcpMSpecCodec(),
                NullLogger<ModbusDevice>.Instance, null, UnitId);
            return (device, transport);
        }

        /// <summary>逐字节断言线上帧；<paramref name="crcTailBytes" /> &gt; 0 时尾部该长度由 CRC 覆盖并单独校验。</summary>
        private static void AssertFrame(byte[] expected, byte[] actual, int crcTailBytes = 0)
        {
            int bodyLength = expected.Length - crcTailBytes;
            string expectedHex = Convert.ToHexString(expected.AsSpan(0, bodyLength));
            string actualBodyHex = Convert.ToHexString(actual.AsSpan(0, Math.Min(bodyLength, actual.Length)));
            Assert.True(expectedHex == actualBodyHex,
                $"线上帧正文不符{Environment.NewLine}期望: {expectedHex}{Environment.NewLine}实发: {Convert.ToHexString(actual)}");
            Assert.Equal(expected.Length, actual.Length);

            if (crcTailBytes > 0)
            {
                ushort crc = Crc16Helper.Calculate(actual, 0, actual.Length - crcTailBytes);
                for (int i = 0; i < crcTailBytes; i++)
                {
                    Assert.Equal((byte)(crc >> (8 * i)), actual[actual.Length - crcTailBytes + i]);
                }
            }
        }

        private static byte[] BuildTcpReadResponse(byte functionCode, byte[] data)
        {
            List<byte> bytes =
            [
                0x00, 0x01, 0x00, 0x00,
                (byte)((data.Length + 3) >> 8),
                (byte)((data.Length + 3) & 0xFF),
                UnitId,
                functionCode,
                (byte)data.Length
            ];
            bytes.AddRange(data);
            return bytes.ToArray();
        }

        private static byte[] BuildTcpEchoResponse(ushort transactionId, byte functionCode, int address, int valueOrQuantity) =>
        [
            (byte)(transactionId >> 8), (byte)transactionId, 0x00, 0x00, 0x00, 0x06, UnitId,
            functionCode,
            (byte)(address >> 8), (byte)address,
            (byte)(valueOrQuantity >> 8), (byte)valueOrQuantity
        ];

        private static byte[] BuildRtuEchoResponse(byte functionCode, int address, int valueOrQuantity)
        {
            byte[] body =
            [
                0x01, functionCode,
                (byte)(address >> 8), (byte)address,
                (byte)(valueOrQuantity >> 8), (byte)valueOrQuantity
            ];
            ushort crc = Crc16Helper.Calculate(body, 0, body.Length);
            return [.. body, (byte)crc, (byte)(crc >> 8)];
        }

        /// <summary>
        ///     记录发送帧 + 按字节队列供数（<c>ReadExactAsync</c> 增量供数，队列耗尽 = EOF）。
        /// </summary>
        private sealed class ScriptedTransport : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly List<byte[]> _sentData = new();

            public string ConnectionToken => "mock://scripted";

            public bool IsConnected => true;

            public void EnqueueResponse(byte[] data)
            {
                foreach (byte b in data)
                {
                    _wire.Enqueue(b);
                }
            }

            public IReadOnlyList<byte[]> GetSentData() => _sentData;

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                // 发送点必须立即克隆：真实传输用池化缓冲，后续请求会覆写同一块内存。
                _sentData.Add((byte[])data.Clone());
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                int count = Math.Min(_wire.Count, buffer.Length);
                for (int i = 0; i < count; i++)
                {
                    buffer.Span[i] = _wire.Dequeue();
                }

                return ValueTask.FromResult(count);
            }

            public ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
            {
                if (count == 0)
                {
                    return ValueTask.FromResult(0);
                }

                if (_wire.Count < count)
                {
                    throw new TransportException(ErrorCode.ConnectionLost,
                        $"EOF: wanted {count}, have {_wire.Count}");
                }

                for (int i = 0; i < count; i++)
                {
                    buffer.Span[i] = _wire.Dequeue();
                }

                return ValueTask.FromResult(count);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
