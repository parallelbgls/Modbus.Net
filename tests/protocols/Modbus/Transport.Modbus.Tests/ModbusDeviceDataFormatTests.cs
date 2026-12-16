using Microsoft.Extensions.Logging.Abstractions;
using Transport.Configuration;
using Transport.Modbus.Codec;
using Transport.Modbus.Configuration;

namespace Transport.Modbus.Tests
{
    /// <summary>
    ///     多寄存器数值字序四模式（ABCD / BADC / CDAB / DCBA）的读写用例。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         期望字节由**独立位模式推导**后硬编码：按 HSL
    ///         <c>RegularByteTransform.ByteTransDataFormat2/4/8</c> 的三段排列（字序 × 字内字节序）
    ///         用 Python 对同一批值算出，不从被测实现派生 —— 避免「实现自己证明自己」。
    ///     </para>
    ///     <para>
    ///         写侧一律走**数组值**（<c>isArray → FC16</c> 多寄存器写）：多寄存器负载在这条路径上是完整的，
    ///         而单标量写入今天仍被 FC06 截成 1 个寄存器（另一张卡的修复范围）。数组写与将来的标量写
    ///         共用 <c>ConvertToBytes → ConvertSingleToBytes</c> 这一条折算路径，故读写两向只有一套字序逻辑。
    ///     </para>
    ///     <para>
    ///         读侧 Count 语义沿用现状（寄存器区 Count = 元素个数），数组用例用
    ///         <see cref="FixedRegionMerger" /> 显式声明读取区间，使请求数量与元素字节数自洽。
    ///     </para>
    /// </remarks>
    public class ModbusDeviceDataFormatTests
    {
        // ------------------------------------------------------------------ 读侧表
        // 规范大端字节（值 → BE 位模式）：
        //   Int32   -123456789           = F8 A4 32 EB
        //   UInt32  0xDEADBEEF           = DE AD BE EF
        //   Float32 3.14159f             = 40 49 0F D0
        //   Int64   -1234567890123456789 = EE DD EF 0B 82 16 7E EB
        //   Float64 2.718281828459045    = 40 05 BF 0A 8B 14 57 69
        // 各模式对应的 wire 字节由上述 BE 串按「字序 × 字内字节序」推出。
        public static TheoryData<ModbusDataFormat, DataType, byte[], object> ReadCases => new()
        {
            // ---- Int32 -123456789 ----
            { ModbusDataFormat.BigEndian, DataType.Int32, [0xF8, 0xA4, 0x32, 0xEB], -123456789 },
            { ModbusDataFormat.MidBigEndian, DataType.Int32, [0xA4, 0xF8, 0xEB, 0x32], -123456789 },
            { ModbusDataFormat.MidLittleEndian, DataType.Int32, [0x32, 0xEB, 0xF8, 0xA4], -123456789 },
            { ModbusDataFormat.LittleEndian, DataType.Int32, [0xEB, 0x32, 0xA4, 0xF8], -123456789 },

            // ---- UInt32 0xDEADBEEF ----
            { ModbusDataFormat.BigEndian, DataType.UInt32, [0xDE, 0xAD, 0xBE, 0xEF], 0xDEADBEEFu },
            { ModbusDataFormat.MidBigEndian, DataType.UInt32, [0xAD, 0xDE, 0xEF, 0xBE], 0xDEADBEEFu },
            { ModbusDataFormat.MidLittleEndian, DataType.UInt32, [0xBE, 0xEF, 0xDE, 0xAD], 0xDEADBEEFu },
            { ModbusDataFormat.LittleEndian, DataType.UInt32, [0xEF, 0xBE, 0xAD, 0xDE], 0xDEADBEEFu },

            // ---- Float32 3.14159f ----
            { ModbusDataFormat.BigEndian, DataType.Float32, [0x40, 0x49, 0x0F, 0xD0], 3.14159f },
            { ModbusDataFormat.MidBigEndian, DataType.Float32, [0x49, 0x40, 0xD0, 0x0F], 3.14159f },
            { ModbusDataFormat.MidLittleEndian, DataType.Float32, [0x0F, 0xD0, 0x40, 0x49], 3.14159f },
            { ModbusDataFormat.LittleEndian, DataType.Float32, [0xD0, 0x0F, 0x49, 0x40], 3.14159f },

            // ---- Int64 -1234567890123456789 ----
            { ModbusDataFormat.BigEndian, DataType.Int64, [0xEE, 0xDD, 0xEF, 0x0B, 0x82, 0x16, 0x7E, 0xEB], -1234567890123456789L },
            { ModbusDataFormat.MidBigEndian, DataType.Int64, [0xDD, 0xEE, 0x0B, 0xEF, 0x16, 0x82, 0xEB, 0x7E], -1234567890123456789L },
            { ModbusDataFormat.MidLittleEndian, DataType.Int64, [0x7E, 0xEB, 0x82, 0x16, 0xEF, 0x0B, 0xEE, 0xDD], -1234567890123456789L },
            { ModbusDataFormat.LittleEndian, DataType.Int64, [0xEB, 0x7E, 0x16, 0x82, 0x0B, 0xEF, 0xDD, 0xEE], -1234567890123456789L },

            // ---- Float64 2.718281828459045 ----
            { ModbusDataFormat.BigEndian, DataType.Float64, [0x40, 0x05, 0xBF, 0x0A, 0x8B, 0x14, 0x57, 0x69], 2.718281828459045 },
            { ModbusDataFormat.MidBigEndian, DataType.Float64, [0x05, 0x40, 0x0A, 0xBF, 0x14, 0x8B, 0x69, 0x57], 2.718281828459045 },
            { ModbusDataFormat.MidLittleEndian, DataType.Float64, [0x57, 0x69, 0x8B, 0x14, 0xBF, 0x0A, 0x40, 0x05], 2.718281828459045 },
            { ModbusDataFormat.LittleEndian, DataType.Float64, [0x69, 0x57, 0x14, 0x8B, 0x0A, 0xBF, 0x05, 0x40], 2.718281828459045 },
        };

        // ------------------------------------------------------------------ 写侧表
        // 值以单元素数组承载 ⇒ isArray ⇒ FC16；字节为目标模式下的 wire 序。
        public static TheoryData<ModbusDataFormat, DataType, object, byte[]> WriteCases => new()
        {
            { ModbusDataFormat.BigEndian, DataType.Int32, new[] { -123456789 }, [0xF8, 0xA4, 0x32, 0xEB] },
            { ModbusDataFormat.MidBigEndian, DataType.Int32, new[] { -123456789 }, [0xA4, 0xF8, 0xEB, 0x32] },
            { ModbusDataFormat.MidLittleEndian, DataType.Int32, new[] { -123456789 }, [0x32, 0xEB, 0xF8, 0xA4] },
            { ModbusDataFormat.LittleEndian, DataType.Int32, new[] { -123456789 }, [0xEB, 0x32, 0xA4, 0xF8] },

            { ModbusDataFormat.BigEndian, DataType.UInt32, new[] { 0xDEADBEEFu }, [0xDE, 0xAD, 0xBE, 0xEF] },
            { ModbusDataFormat.MidBigEndian, DataType.UInt32, new[] { 0xDEADBEEFu }, [0xAD, 0xDE, 0xEF, 0xBE] },
            { ModbusDataFormat.MidLittleEndian, DataType.UInt32, new[] { 0xDEADBEEFu }, [0xBE, 0xEF, 0xDE, 0xAD] },
            { ModbusDataFormat.LittleEndian, DataType.UInt32, new[] { 0xDEADBEEFu }, [0xEF, 0xBE, 0xAD, 0xDE] },

            { ModbusDataFormat.BigEndian, DataType.Float32, new[] { 3.14159f }, [0x40, 0x49, 0x0F, 0xD0] },
            { ModbusDataFormat.MidBigEndian, DataType.Float32, new[] { 3.14159f }, [0x49, 0x40, 0xD0, 0x0F] },
            { ModbusDataFormat.MidLittleEndian, DataType.Float32, new[] { 3.14159f }, [0x0F, 0xD0, 0x40, 0x49] },
            { ModbusDataFormat.LittleEndian, DataType.Float32, new[] { 3.14159f }, [0xD0, 0x0F, 0x49, 0x40] },

            { ModbusDataFormat.BigEndian, DataType.Int64, new[] { -1234567890123456789L }, [0xEE, 0xDD, 0xEF, 0x0B, 0x82, 0x16, 0x7E, 0xEB] },
            { ModbusDataFormat.MidBigEndian, DataType.Int64, new[] { -1234567890123456789L }, [0xDD, 0xEE, 0x0B, 0xEF, 0x16, 0x82, 0xEB, 0x7E] },
            { ModbusDataFormat.MidLittleEndian, DataType.Int64, new[] { -1234567890123456789L }, [0x7E, 0xEB, 0x82, 0x16, 0xEF, 0x0B, 0xEE, 0xDD] },
            { ModbusDataFormat.LittleEndian, DataType.Int64, new[] { -1234567890123456789L }, [0xEB, 0x7E, 0x16, 0x82, 0x0B, 0xEF, 0xDD, 0xEE] },

            { ModbusDataFormat.BigEndian, DataType.Float64, new[] { 2.718281828459045 }, [0x40, 0x05, 0xBF, 0x0A, 0x8B, 0x14, 0x57, 0x69] },
            { ModbusDataFormat.MidBigEndian, DataType.Float64, new[] { 2.718281828459045 }, [0x05, 0x40, 0x0A, 0xBF, 0x14, 0x8B, 0x69, 0x57] },
            { ModbusDataFormat.MidLittleEndian, DataType.Float64, new[] { 2.718281828459045 }, [0x57, 0x69, 0x8B, 0x14, 0xBF, 0x0A, 0x40, 0x05] },
            { ModbusDataFormat.LittleEndian, DataType.Float64, new[] { 2.718281828459045 }, [0x69, 0x57, 0x14, 0x8B, 0x0A, 0xBF, 0x05, 0x40] },
        };

        [Theory]
        [MemberData(nameof(ReadCases))]
        public async Task Read_MultiRegisterValue_UsesConfiguredDataFormat(
            ModbusDataFormat format, DataType dataType, byte[] wireBytes, object expected)
        {
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: Endian.BigEndianLsb, dataFormat: format);

            AddressDescriptor address = new()
            {
                Id = "v",
                Name = "Value",
                Area = "4X",
                Address = 0,
                Count = 1,
                DataType = dataType
            };

            // 首帧 tid = 1（codec 自增），unit = 1，FC03 响应携带目标模式的 wire 字节
            transport.EnqueueResponse(BuildReadResponse(0x0001, wireBytes));

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, $"Read failed: {result.Error?.Message}");
            Assert.Equal(expected, result.Values["v"].RawValue);
        }

        [Theory]
        [MemberData(nameof(WriteCases))]
        public async Task Write_MultiRegisterArray_UsesConfiguredDataFormat(
            ModbusDataFormat format, DataType dataType, object value, byte[] expectedWire)
        {
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: Endian.BigEndianLsb, dataFormat: format);

            ushort registers = (ushort)(expectedWire.Length / 2);
            AddressDescriptor address = new()
            {
                Id = "v",
                Name = "Value",
                Area = "4X",
                Address = 2,
                Count = registers,
                DataType = dataType
            };

            // FC16 回显：tid = 1、unit = 1、起始 2、数量 = 寄存器数
            transport.EnqueueResponse(
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01,
                0x10, 0x00, 0x02, (byte)(registers >> 8), (byte)registers
            ]);

            WriteResult result = await device.WriteAsync([new WriteRequest(address, value)]);

            Assert.True(result.IsSuccess, $"Write failed: {result.Error?.Message}");
            Assert.True(result.ItemResults["v"], "写入项被解码为失败");

            byte[] sent = Assert.Single(transport.SentFrames);
            Assert.Equal(0x10, sent[7]);                              // FC16 多寄存器写
            Assert.Equal(0x00, sent[8]);                              // 起始地址高
            Assert.Equal(0x02, sent[9]);                              // 起始地址低
            Assert.Equal((byte)(registers >> 8), sent[10]);           // 数量高
            Assert.Equal((byte)registers, sent[11]);                  // 数量低
            Assert.Equal((byte)expectedWire.Length, sent[12]);        // byteCount
            Assert.Equal(expectedWire, sent[13..]);                   // 字序排列后的负载
        }

        [Theory]
        [InlineData(ModbusDataFormat.MidBigEndian)]
        [InlineData(ModbusDataFormat.MidLittleEndian)]
        public async Task Read_Int32Array_PermutesPerElement(ModbusDataFormat format)
        {
            // 两个元素各自独立折算（证明步长是元素宽度，不是整块倒序）：
            //   0x11223344 / 0x55667788 规范大端 = 11 22 33 44 / 55 66 77 88
            //   BADC → 22 11 44 33 / 66 55 88 77；CDAB → 33 44 11 22 / 77 88 55 66
            byte[] wire = format == ModbusDataFormat.MidBigEndian
                ? [0x22, 0x11, 0x44, 0x33, 0x66, 0x55, 0x88, 0x77]
                : [0x33, 0x44, 0x11, 0x22, 0x77, 0x88, 0x55, 0x66];

            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            FixedRegionMerger merger = new()
            {
                Regions = [new ReadRegion { Area = "4X", StartAddress = 0, Quantity = 4 }]
            };
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                merger, slaveAddress: 1, endian: Endian.BigEndianLsb, dataFormat: format);

            AddressDescriptor address = new()
            {
                Id = "arr",
                Name = "Array",
                Area = "4X",
                Address = 0,
                Count = 2,
                DataType = DataType.Int32
            };

            transport.EnqueueResponse(BuildReadResponse(0x0001, wire));

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, $"Read failed: {result.Error?.Message}");
            Assert.Equal(new[] { 0x11223344, 0x55667788 }, result.Values["arr"].RawValue);
        }

        [Fact]
        public async Task Write_Int32Array_EmitsPerElementBytes()
        {
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: Endian.BigEndianLsb,
                dataFormat: ModbusDataFormat.MidLittleEndian);

            AddressDescriptor address = new()
            {
                Id = "arr",
                Name = "Array",
                Area = "4X",
                Address = 0,
                Count = 4,
                DataType = DataType.Int32
            };

            transport.EnqueueResponse(
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01,
                0x10, 0x00, 0x00, 0x00, 0x04
            ]);

            WriteResult result = await device.WriteAsync([new WriteRequest(address, new[] { 0x11223344, 0x55667788 })]);

            Assert.True(result.IsSuccess, $"Write failed: {result.Error?.Message}");

            byte[] sent = Assert.Single(transport.SentFrames);
            Assert.Equal(0x10, sent[7]);
            Assert.Equal(0x08, sent[12]);                                    // 4 寄存器 = 8 字节
            Assert.Equal(new byte[] { 0x33, 0x44, 0x11, 0x22, 0x77, 0x88, 0x55, 0x66 }, sent[13..]);
        }

        // ---------------------------------------------------------------- 反向护栏
        // 不传 dataFormat 时，遗留 Endian 的四值仍折叠成两态，且逐字节等价于 ABCD / DCBA。
        public static TheoryData<Endian, int> LegacyEndianReadCases => new()
        {
            { Endian.BigEndianLsb, 0x11223344 },
            { Endian.BigEndianMsb, 0x11223344 },
            { Endian.LittleEndianLsb, 0x44332211 },
            { Endian.LittleEndianMsb, 0x44332211 },
        };

        [Theory]
        [MemberData(nameof(LegacyEndianReadCases))]
        public async Task Read_LegacyEndian_FoldsToAbcdOrDcba(Endian endian, int expected)
        {
            // wire 恒为 ABCD 序 11 22 33 44
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("legacy", "LegacyDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: endian);

            AddressDescriptor address = new()
            {
                Id = "v",
                Name = "Value",
                Area = "4X",
                Address = 0,
                Count = 1,
                DataType = DataType.Int32
            };

            transport.EnqueueResponse(BuildReadResponse(0x0001, [0x11, 0x22, 0x33, 0x44]));

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, $"Read failed: {result.Error?.Message}");
            Assert.Equal(expected, result.Values["v"].RawValue);
        }

        public static TheoryData<Endian, byte[]> LegacyEndianWriteCases => new()
        {
            { Endian.BigEndianLsb, [0x11, 0x22, 0x33, 0x44] },
            { Endian.BigEndianMsb, [0x11, 0x22, 0x33, 0x44] },
            { Endian.LittleEndianLsb, [0x44, 0x33, 0x22, 0x11] },
            { Endian.LittleEndianMsb, [0x44, 0x33, 0x22, 0x11] },
        };

        [Theory]
        [MemberData(nameof(LegacyEndianWriteCases))]
        public async Task Write_LegacyEndian_FoldsToAbcdOrDcba(Endian endian, byte[] expectedWire)
        {
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("legacy", "LegacyDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: endian);

            AddressDescriptor address = new()
            {
                Id = "v",
                Name = "Value",
                Area = "4X",
                Address = 0,
                Count = 2,
                DataType = DataType.Int32
            };

            transport.EnqueueResponse(
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01,
                0x10, 0x00, 0x00, 0x00, 0x02
            ]);

            WriteResult result = await device.WriteAsync([new WriteRequest(address, new[] { 0x11223344 })]);

            Assert.True(result.IsSuccess, $"Write failed: {result.Error?.Message}");

            byte[] sent = Assert.Single(transport.SentFrames);
            Assert.Equal(expectedWire, sent[13..]);
        }

        [Fact]
        public async Task Write_SingleByte_IsNotPermutedByDataFormat()
        {
            // 1 字节值没有字序可言：仍按「寄存器高字节 + 0x00 填充」上线（与读侧取 data[0] 对称），
            // 整体倒序模式（DCBA）不得把它搬到低字节。
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: Endian.BigEndianLsb,
                dataFormat: ModbusDataFormat.LittleEndian);

            AddressDescriptor address = new()
            {
                Id = "b",
                Name = "Byte",
                Area = "4X",
                Address = 10,
                Count = 1,
                DataType = DataType.UInt8
            };

            transport.EnqueueResponse(
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01,
                0x06, 0x00, 0x0A, 0x2A, 0x00
            ]);

            WriteResult result = await device.WriteAsync([new WriteRequest(address, (byte)42)]);

            Assert.True(result.IsSuccess, $"Write failed: {result.Error?.Message}");

            byte[] sent = Assert.Single(transport.SentFrames);
            Assert.Equal(0x06, sent[7]);       // FC06 单寄存器写（1 字节值的历史路径）
            Assert.Equal(0x2A, sent[10]);      // 高字节 = 42
            Assert.Equal(0x00, sent[11]);      // 低字节填充
        }

        [Fact]
        public async Task Read_Int16_PermutesOnlyWithinTheWord()
        {
            // 16 位只有一级规则：BigEndian/MidLittleEndian 同为 AB；MidBigEndian/LittleEndian 同为 BA。
            ScriptedTransport transport = new();
            ModbusTcpMSpecCodec codec = new();
            ModbusDevice device = new("fmt", "FormatDevice", transport, codec, NullLogger<ModbusDevice>.Instance,
                addressMerger: null, slaveAddress: 1, endian: Endian.BigEndianLsb,
                dataFormat: ModbusDataFormat.MidBigEndian);

            AddressDescriptor address = new()
            {
                Id = "w",
                Name = "Word",
                Area = "4X",
                Address = 0,
                Count = 1,
                DataType = DataType.UInt16
            };

            transport.EnqueueResponse(BuildReadResponse(0x0001, [0x34, 0x12]));

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, $"Read failed: {result.Error?.Message}");
            Assert.Equal((ushort)0x1234, result.Values["w"].RawValue);
        }

        private static byte[] BuildReadResponse(ushort transactionId, byte[] payload) =>
        [
            (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
            0x00, 0x00,
            (byte)((payload.Length + 3) >> 8), (byte)((payload.Length + 3) & 0xFF),
            0x01,                       // UnitId
            0x03,                       // FC03 Read Holding Registers
            (byte)payload.Length,       // ByteCount
            .. payload
        ];

        /// <summary>
        ///     Modbus TCP 字节流替身：响应字节进队列，<c>ReadExactAsync</c> 按需精确供数（与
        ///     <see cref="FrameReader" /> 的「读满帧头 → 算总长 → 读满剩余」语义一致）；记录发出的每一帧。
        /// </summary>
        private sealed class ScriptedTransport : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly List<byte[]> _sentFrames = new();

            public string ConnectionToken => "mock://scripted";

            public bool IsConnected => true;

            public IReadOnlyList<byte[]> SentFrames => _sentFrames;

            public void EnqueueResponse(byte[] data)
            {
                foreach (byte b in data)
                {
                    _wire.Enqueue(b);
                }
            }

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _sentFrames.Add(data);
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
