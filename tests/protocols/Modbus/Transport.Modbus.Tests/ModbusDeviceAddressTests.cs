using Microsoft.Extensions.Logging.Abstractions;
using Transport.Configuration;
using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests
{

    /// <summary>
    ///     地址面（Area 词法 / BitAddress / 位读写 / 0-1 基址）字节级用例。
    /// </summary>
    /// <remarks>
    ///     每条用例都断言**发出的完整帧**（<see cref="Convert.ToHexString(ReadOnlySpan{byte})" />）而不只是结果，
    ///     这样「功能码 / 地址 / 数量 / 载荷」任何一格漂移都会红。
    /// </remarks>
    public class ModbusDeviceAddressTests
    {

        // ---------- ① Area 词法白名单：未知区名 fail-fast，且不上线路 ----------

        [Theory]
        [InlineData("COIL")]
        [InlineData("coil")]
        [InlineData("Coils")]
        [InlineData("HR")]
        [InlineData("holdingRegisters")]
        [InlineData("0L")]
        [InlineData("")]
        public async Task ReadAsync_UnknownArea_FailsFastWithoutWireTraffic(string area)
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address(area, 0, DataType.UInt16)]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Contains("Unsupported Modbus area", result.Error.Message);
            Assert.Empty(transport.GetSentData()); // 🔴 静默错读的判据：一帧都不许发
        }

        [Theory]
        [InlineData("COIL")]
        [InlineData("HR")]
        [InlineData("holdingRegisters")]
        public async Task WriteAsync_UnknownArea_FailsFastWithoutWireTraffic(string area)
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            WriteResult result = await device.WriteAsync([new WriteRequest(Address(area, 0, DataType.Bool), true)]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Contains("Unsupported Modbus area", result.Error.Message);
            Assert.Empty(transport.GetSentData());
        }

        [Theory]
        [InlineData("1X")]
        [InlineData("3X")]
        public async Task WriteAsync_ReadOnlyArea_FailsWithWriteNotAllowed(string area)
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            WriteResult result = await device.WriteAsync([new WriteRequest(Address(area, 0, DataType.UInt16), (ushort)1)]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.WriteNotAllowed, result.Error!.Code);
            Assert.Empty(transport.GetSentData());
        }

        [Fact]
        public async Task ReadAsync_LowercaseArea_IsNormalizedToSameFrame()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03, 0x00, 0x2A));
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address("4x", 7, DataType.UInt16)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010300070001");
            Assert.Equal((ushort)42, result.Values["a"].RawValue);
        }

        // ---------- ② 位读：FC01 / FC02 / FC04 / FC03 逐位提取 ----------

        [Fact]
        public async Task ReadAsync_Coil_SendsFc01AndExtractsRequestedBit()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x01, 0x01)); // 起始地址 5 = 返回字节的位 0
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address("0X", 5, DataType.Bool)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010100050001");
            Assert.Equal(true, result.Values["a"].RawValue);
        }

        [Fact]
        public async Task ReadAsync_DiscreteInputs_SendsFc02AndExtractsBitArray()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x02, 0x0A)); // 位 1 与位 3
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address("1X", 2, DataType.Bool, count: 4)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010200020004");
            Assert.Equal(new[] { false, true, false, true }, Assert.IsType<bool[]>(result.Values["a"].RawValue));
        }

        [Theory]
        [InlineData(3, 0x0008, true)]   // 寄存器值 0x0008，第 3 位 = 1
        [InlineData(3, 0xFFF7, false)]  // 除第 3 位外全 1 ⇒ 第 3 位 = 0
        [InlineData(15, 0x8000, true)]  // 最高位
        [InlineData(0, 0x0001, true)]   // 最低位（BitAddress = 0 同样按位读，不再退化成「首字节 != 0」）
        public async Task ReadAsync_HoldingRegisterBit_SendsFc03AndExtractsBitAddress(int bit, ushort registerValue, bool expected)
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03,
                (byte)(registerValue >> 8), (byte)(registerValue & 0xFF)));
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.Bool);
            address.BitAddress = bit;

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010300140001");
            Assert.Equal(expected, result.Values["a"].RawValue);
        }

        [Fact]
        public async Task ReadAsync_InputRegisterBit_SendsFc04AndExtractsBitAddress()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x04, 0x00, 0x04));
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("3X", 7, DataType.Bool);
            address.BitAddress = 2;

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010400070001");
            Assert.Equal(true, result.Values["a"].RawValue);
        }

        // ---------- ③ 位写：FC05（线圈）/ FC03+FC16（寄存器读-改-写） ----------

        [Theory]
        [InlineData(true, "00010000000601050005FF00")]
        [InlineData(false, "000100000006010500050000")]
        public async Task WriteAsync_SingleCoil_SendsFc05(bool value, string expectedFrame)
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(EchoResponse(0x0001, 0x05, 5, value ? (ushort)0xFF00 : (ushort)0x0000));
            ModbusDevice device = CreateDevice(transport);

            WriteResult result = await device.WriteAsync([new WriteRequest(Address("0X", 5, DataType.Bool), value)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], expectedFrame);
        }

        [Fact]
        public async Task WriteAsync_CoilArray_SendsFc0F()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(EchoResponse(0x0001, 0x0F, 0, 3));
            ModbusDevice device = CreateDevice(transport);

            WriteResult result = await device.WriteAsync(
                [new WriteRequest(Address("0X", 0, DataType.Bool, count: 3), new[] { true, false, true })]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000008010F000000030105");
        }

        [Fact]
        public async Task WriteAsync_HoldingRegisterBit_SetsBitViaReadModifyWriteFc16()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03, 0x00, 0x00)); // 现寄存器 = 0x0000
            transport.EnqueueResponse(EchoResponse(0x0002, 0x10, 20, 1));
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.Bool);
            address.BitAddress = 3;

            WriteResult result = await device.WriteAsync([new WriteRequest(address, true)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.True(result.ItemResults["a"]);

            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);                                        // 读 + 写，两次往返
            AssertFrame(sent[0], "000100000006010300140001");                   // FC03 读回该寄存器
            AssertFrame(sent[1], "000200000009011000140001020008");             // FC16 写回 0x0008
        }

        [Fact]
        public async Task WriteAsync_HoldingRegisterBit_ClearsBitViaReadModifyWriteFc16()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03, 0xFF, 0xFF)); // 现寄存器 = 0xFFFF
            transport.EnqueueResponse(EchoResponse(0x0002, 0x10, 20, 1));
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.Bool);
            address.BitAddress = 3;

            WriteResult result = await device.WriteAsync([new WriteRequest(address, false)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[1], "00020000000901100014000102FFF7"); // 只清第 3 位
        }

        [Fact]
        public async Task WriteAsync_HoldingRegisterBit_ReadBackFailure_DoesNotWrite()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ExceptionResponse(0x0001, 0x03, 0x02));
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.Bool);
            address.BitAddress = 3;

            WriteResult result = await device.WriteAsync([new WriteRequest(address, true)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.False(result.ItemResults["a"]);            // 该项写失败
            Assert.Single(transport.GetSentData());           // 读失败就不许盲写
        }

        // ---------- ④ BitAddress 非法用法：一律 fail-fast，不静默忽略 ----------

        [Fact]
        public async Task ReadAsync_BitAddressOnBitArea_FailsFast()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("0X", 5, DataType.Bool);
            address.BitAddress = 3;

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Contains("BitAddress", result.Error.Message);
            Assert.Empty(transport.GetSentData());
        }

        [Theory]
        [InlineData(16)]
        [InlineData(-1)]
        public async Task ReadAsync_BitAddressOutOfRange_FailsFast(int bitAddress)
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.Bool);
            address.BitAddress = bitAddress;

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.AddressOutOfRange, result.Error!.Code);
            Assert.Empty(transport.GetSentData());
        }

        [Fact]
        public async Task ReadAsync_BitAddressOnNonBool_FailsFast()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = Address("4X", 20, DataType.UInt16);
            address.BitAddress = 3;

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.DataTypeNotSupported, result.Error!.Code);
            Assert.Empty(transport.GetSentData());
        }

        // ---------- ⑤ 0/1 基址（HSL AddressStartWithZero 同构） ----------

        [Fact]
        public async Task ReadAsync_ZeroBasedIsDefault_AddressGoesOnWireUnchanged()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03, 0x00, 0x01));
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address("4X", 5, DataType.UInt16)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010300050001");
        }

        [Fact]
        public async Task ReadAsync_OneBasedAddress_SubtractsOneOnWire()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(ReadResponse(0x0001, 0x03, 0x00, 0x01));
            ModbusDevice device = CreateDevice(transport, addressStartWithZero: false);

            ReadResult result = await device.ReadAsync([Address("4X", 5, DataType.UInt16)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010300040001"); // 逻辑 5 → 线上 4
        }

        [Fact]
        public async Task WriteAsync_OneBasedAddress_SubtractsOneOnWire()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(EchoResponse(0x0001, 0x06, 0, 0x3039));
            ModbusDevice device = CreateDevice(transport, addressStartWithZero: false);

            WriteResult result = await device.WriteAsync(
                [new WriteRequest(Address("4X", 1, DataType.UInt16), (ushort)12345)]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "000100000006010600003039"); // 逻辑 1 → 线上 0
        }

        [Fact]
        public async Task ReadAsync_OneBasedAddressZero_FailsFast()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, addressStartWithZero: false);

            ReadResult result = await device.ReadAsync([Address("4X", 0, DataType.UInt16)]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.AddressOutOfRange, result.Error!.Code);
            Assert.Empty(transport.GetSentData());
        }

        [Fact]
        public async Task ReadAsync_AddressBeyondUInt16_FailsFast()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            ReadResult result = await device.ReadAsync([Address("4X", 0x10000, DataType.UInt16)]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.AddressOutOfRange, result.Error!.Code);
            Assert.Empty(transport.GetSentData());
        }

        // ---------- ⑥ 反向护栏：既有区/既有形态的帧逐字节不变 ----------

        [Theory]
        [InlineData("4X", DataType.UInt16, false, "000100000006010300640001")]  // FC03 读保持寄存器
        [InlineData("3X", DataType.UInt16, false, "000100000006010400640001")]  // FC04 读输入寄存器
        [InlineData("0X", DataType.Bool, false, "000100000006010100640001")]    // FC01 读线圈
        [InlineData("1X", DataType.Bool, false, "000100000006010200640001")]    // FC02 读离散输入
        [InlineData("4X", DataType.UInt16, true, "0001000000060106006403E8")]   // FC06 写单寄存器（1000）
        public async Task ReverseGuard_SingleAddressFrames_ByteIdentical(
            string area, DataType dataType, bool isWrite, string expectedFrame)
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            if (isWrite)
            {
                transport.EnqueueResponse(EchoResponse(0x0001, 0x06, 0x64, 1000));
                WriteResult writeResult = await device.WriteAsync([new WriteRequest(Address(area, 100, dataType), (ushort)1000)]);
                Assert.True(writeResult.IsSuccess, writeResult.Error?.Message);
            }
            else
            {
                transport.EnqueueResponse(area is "0X" or "1X"
                    ? ReadResponse(0x0001, area == "0X" ? (byte)0x01 : (byte)0x02, 0x01)
                    : ReadResponse(0x0001, area == "3X" ? (byte)0x04 : (byte)0x03, 0x03, 0xE8));
                ReadResult readResult = await device.ReadAsync([Address(area, 100, dataType)]);
                Assert.True(readResult.IsSuccess, readResult.Error?.Message);
            }

            AssertFrame(transport.GetSentData()[0], expectedFrame);
        }

        [Fact]
        public async Task ReverseGuard_WriteMultipleRegistersFrame_ByteIdentical()
        {
            RecordingTransport transport = new();
            transport.EnqueueResponse(EchoResponse(0x0001, 0x10, 0, 2));
            ModbusDevice device = CreateDevice(transport);

            WriteResult result = await device.WriteAsync(
                [new WriteRequest(Address("4X", 0, DataType.UInt16, count: 2), new ushort[] { 100, 200 })]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            AssertFrame(transport.GetSentData()[0], "00010000000B01100000000204006400C8");
        }

        // ---------- 测试脚手架 ----------

        private static ModbusDevice CreateDevice(RecordingTransport transport, bool addressStartWithZero = true)
        {
            return new ModbusDevice("test", "TestDevice", transport, new ModbusTcpMSpecCodec(),
                NullLogger<ModbusDevice>.Instance, null, 1, Endian.BigEndianLsb,
                addressStartWithZero: addressStartWithZero);
        }

        private static AddressDescriptor Address(string area, int address, DataType dataType, int count = 1)
        {
            return new AddressDescriptor
            {
                Id = "a",
                Name = area,
                Area = area,
                Address = address,
                Count = count,
                DataType = dataType
            };
        }

        private static void AssertFrame(byte[] actual, string expectedHex)
        {
            Assert.Equal(expectedHex, Convert.ToHexString(actual));
        }

        /// <summary>读响应帧：MBAP + FC + byteCount + payload。</summary>
        private static byte[] ReadResponse(ushort transactionId, byte functionCode, params byte[] payload)
        {
            int length = payload.Length + 3; // unitId + fc + byteCount + payload
            List<byte> bytes =
            [
                (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
                0x00, 0x00,
                (byte)(length >> 8), (byte)(length & 0xFF),
                0x01,
                functionCode,
                (byte)payload.Length
            ];
            bytes.AddRange(payload);
            return bytes.ToArray();
        }

        /// <summary>写响应帧（FC05/FC06/FC0F/FC10 回显 地址 + 值/数量）。</summary>
        private static byte[] EchoResponse(ushort transactionId, byte functionCode, ushort address, ushort value)
        {
            return
            [
                (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
                0x00, 0x00,
                0x00, 0x06,
                0x01,
                functionCode,
                (byte)(address >> 8), (byte)(address & 0xFF),
                (byte)(value >> 8), (byte)(value & 0xFF)
            ];
        }

        /// <summary>异常响应帧：FC | 0x80 + 异常码。</summary>
        private static byte[] ExceptionResponse(ushort transactionId, byte functionCode, byte exceptionCode)
        {
            return
            [
                (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
                0x00, 0x00,
                0x00, 0x03,
                0x01,
                (byte)(functionCode | 0x80),
                exceptionCode
            ];
        }

        /// <summary>
        ///     记录型传输替身：入站字节队列（<see cref="ITransport.ReadExactAsync" /> 精确供数）+ 出站帧登记表。
        /// </summary>
        private class RecordingTransport : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly List<byte[]> _sentData = [];

            public string ConnectionToken => "mock://recording";
            public bool IsConnected => true;

            public void EnqueueResponse(byte[] data)
            {
                foreach (byte b in data)
                {
                    _wire.Enqueue(b);
                }
            }

            public IReadOnlyList<byte[]> GetSentData() => _sentData.AsReadOnly();

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _sentData.Add(data);
                return Task.CompletedTask;
            }

            public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                int count = Math.Min(_wire.Count, buffer.Length);
                for (int i = 0; i < count; i++)
                {
                    buffer.Span[i] = _wire.Dequeue();
                }
                return count;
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
