using Microsoft.Extensions.Logging.Abstractions;
using Transport.Configuration;
using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests
{

    /// <summary>
    ///     请求侧数量守卫（位区 2000 / 寄存器区 125）+ 超限自动分片 + 寄存器分批长度旋钮。
    /// </summary>
    /// <remarks>
    ///     缺陷来源（审计 M-09）：改造前 `0X Bool count=2001` 会照发
    ///     <c>0001000000060101000007D1</c>（qty = 0x07D1 = 2001，规范非法），
    ///     `4X UInt16 count=126` 会照发 qty = 0x7E（FC03 &gt; 125，规范非法）——
    ///     `AutoAddressMerger` 的 125 窗口只作用于**跨描述符合并**，单个超量描述符永不裁剪。
    /// </remarks>
    public class ModbusReadQuantityGuardTests
    {
        // ──────────────────────────────────────────────
        //  默认口径：fail-fast，且不得发帧
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_Bits2001_WithoutSplitting_FailsFastAndSendsNoFrame()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = new()
            {
                Id = "coils", Area = "0X", Address = 0, Count = 2001, DataType = DataType.Bool
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Contains("2001", result.Error.Message);
            Assert.Contains("2000", result.Error.Message);
            // 反向护栏（改造前正是这里发的非法帧）：守卫拦下后一个字节都不许上线
            Assert.Empty(transport.GetSentData());
        }

        [Fact]
        public async Task ReadAsync_Registers126_WithoutSplitting_FailsFastAndSendsNoFrame()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 100, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Contains("126", result.Error.Message);
            Assert.Contains("125", result.Error.Message);
            Assert.Empty(transport.GetSentData());
        }

        [Fact]
        public async Task ReadAsync_SecondPlanOversized_FailsWholeReadWithoutPartialValues()
        {
            // 第一个计划合法（1 个寄存器）、第二个超量：整次读取失败，且不得把第一个计划的值漏出去
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, [0x00, 0x2A]));

            AddressDescriptor legal = new()
            {
                Id = "ok", Area = "4X", Address = 0, Count = 1, DataType = DataType.UInt16
            };
            AddressDescriptor oversized = new()
            {
                Id = "tooWide", Area = "4X", Address = 200, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([legal, oversized]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.InvalidParameter, result.Error!.Code);
            Assert.Empty(result.Values);
            Assert.Single(transport.GetSentData());   // 只发了合法的那一个计划
        }

        // ──────────────────────────────────────────────
        //  反向护栏：合法范围内帧逐字节不变
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_Bits2000_AtLimit_SendsSingleUnchangedFrame()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);
            byte[] payload = new byte[250];
            payload[0] = 0x01;                           // 线圈 0 = ON
            transport.EnqueueResponse(BuildResponse(0x0001, 0x01, payload));

            AddressDescriptor address = new()
            {
                Id = "coils", Area = "0X", Address = 0, Count = 2000, DataType = DataType.Bool
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x01, 0x00, 0x00, 0x07, 0xD0 },
                Assert.Single(transport.GetSentData()));

            bool[] bits = Assert.IsType<bool[]>(result.Values["coils"].RawValue);
            Assert.Equal(2000, bits.Length);
            Assert.True(bits[0]);
            Assert.False(bits[1999]);
        }

        [Fact]
        public async Task ReadAsync_Registers125_AtLimit_SendsSingleUnchangedFrame()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport);
            byte[] payload = new byte[250];
            payload[0] = 0x00;
            payload[1] = 0x2A;                           // 寄存器 100 = 42
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, payload));

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 100, Count = 125, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x64, 0x00, 0x7D },
                Assert.Single(transport.GetSentData()));

            ushort[] registers = Assert.IsType<ushort[]>(result.Values["regs"].RawValue);
            Assert.Equal(125, registers.Length);
            Assert.Equal((ushort)42, registers[0]);
        }

        [Fact]
        public async Task ReadAsync_AtLimit_WithSplittingEnabled_StillSendsSingleFrame()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true);
            byte[] payload = new byte[250];
            payload[0] = 0x00;
            payload[1] = 0x2A;
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, payload));

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 100, Count = 125, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 开关打开也不改变合法范围的报文形态：仍是单帧、逐字节相同
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x64, 0x00, 0x7D },
                Assert.Single(transport.GetSentData()));
        }

        // ──────────────────────────────────────────────
        //  分片路径：跨片拼接结果等值
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_Bits2001_WithSplitting_StitchesChunksInOrder()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true);

            byte[] firstPayload = new byte[250];
            firstPayload[0] = 0x01;                      // 线圈 0 = ON
            transport.EnqueueResponse(BuildResponse(0x0001, 0x01, firstPayload));
            transport.EnqueueResponse(BuildResponse(0x0002, 0x01, [0x01]));   // 线圈 2000 = ON

            AddressDescriptor address = new()
            {
                Id = "coils", Area = "0X", Address = 0, Count = 2001, DataType = DataType.Bool
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);

            // 两帧：2000 + 1（位区切片按 8 位对齐，片首地址随之前移）
            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x01, 0x00, 0x00, 0x07, 0xD0 },
                sent[0]);
            Assert.Equal(
                new byte[] { 0x00, 0x02, 0x00, 0x00, 0x00, 0x06, 0x01, 0x01, 0x07, 0xD0, 0x00, 0x01 },
                sent[1]);

            bool[] bits = Assert.IsType<bool[]>(result.Values["coils"].RawValue);
            Assert.Equal(2001, bits.Length);
            Assert.True(bits[0]);
            Assert.False(bits[1999]);
            Assert.True(bits[2000]);     // 落在第二片的首位 —— 拼接错位会读成 false
        }

        [Fact]
        public async Task ReadAsync_Registers126_WithSplitting_StitchesChunksInOrder()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true);

            byte[] firstPayload = new byte[250];
            firstPayload[0] = 0x11;                      // 寄存器 100 = 0x1111
            firstPayload[1] = 0x11;
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, firstPayload));
            transport.EnqueueResponse(BuildResponse(0x0002, 0x03, [0x22, 0x22]));  // 寄存器 225 = 0x2222

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 100, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);

            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x64, 0x00, 0x7D },
                sent[0]);
            Assert.Equal(
                new byte[] { 0x00, 0x02, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0xE1, 0x00, 0x01 },
                sent[1]);

            ushort[] registers = Assert.IsType<ushort[]>(result.Values["regs"].RawValue);
            Assert.Equal(126, registers.Length);
            Assert.Equal((ushort)0x1111, registers[0]);
            Assert.Equal((ushort)0x2222, registers[125]);
        }

        // ──────────────────────────────────────────────
        //  分片失败语义：整次失败 + 错误上浮带分片上下文
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_MiddleChunkDecodeFails_FailsWholeReadWithShardContext()
        {
            RecordingTransport transport = new();
            // 分批长度 50 ⇒ 126 个寄存器切成 50 / 50 / 26 三片，坏的是中间那片
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true, registerReadBatchLength: 50);

            byte[] firstPayload = new byte[100];
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, firstPayload));
            transport.EnqueueResponse(BuildExceptionResponse(0x0002, 0x03, 0x02));   // Illegal Data Address
            transport.EnqueueResponse(BuildResponse(0x0003, 0x03, new byte[52]));

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 0, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.ProtocolError, result.Error!.Code);
            Assert.Contains("分片 2/3", result.Error.Message);
            Assert.Contains("分片起址=50", result.Error.Message);
            // 部分成功不得外泄：整次读取失败时 Values 为空
            Assert.Empty(result.Values);
            Assert.Equal(2, transport.GetSentData().Count);   // 第三片不再发出
        }

        [Fact]
        public async Task ReadAsync_SecondChunkTransportFault_PropagatesUnderlyingErrorCode()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true);

            byte[] firstPayload = new byte[250];
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, firstPayload));
            transport.FailOnSendNumber = 2;               // 第二片发送即断链

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 100, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.ConnectionLost, result.Error!.Code);
            Assert.Contains("分片 2/2", result.Error.Message);
            Assert.NotNull(result.Error.InnerException);
            Assert.Empty(result.Values);
        }

        // ──────────────────────────────────────────────
        //  分批长度旋钮（HSL WordReadBatchLength 对等）
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_RegisterBatchLengthAboveSpecMax_ClampsTo125()
        {
            RecordingTransport transport = new();
            ModbusDevice device = CreateDevice(transport, splitOversizedReads: true, registerReadBatchLength: 500);

            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, new byte[250]));
            transport.EnqueueResponse(BuildResponse(0x0002, 0x03, new byte[2]));

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 0, Count = 126, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            // 旋钮只能收紧：500 被 clamp 到 125，仍切成 125 + 1，绝不发 qty=500 的非法帧
            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);
            Assert.Equal(0x00, sent[0][10]);
            Assert.Equal(0x7D, sent[0][11]);              // 125 = 0x007D
            Assert.Equal(0x01, sent[1][11]);
        }

        [Fact]
        public async Task ReadAsync_RegisterBatchLengthLowered_BatchesByKnobWithoutSplitFlag()
        {
            RecordingTransport transport = new();
            // 110 个寄存器在规范上限内（不触发守卫），但超过旋钮 100 ⇒ 按旋钮分批
            ModbusDevice device = CreateDevice(transport, registerReadBatchLength: 100);

            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, new byte[200]));
            transport.EnqueueResponse(BuildResponse(0x0002, 0x03, new byte[20]));

            AddressDescriptor address = new()
            {
                Id = "regs", Area = "4X", Address = 0, Count = 110, DataType = DataType.UInt16
            };

            ReadResult result = await device.ReadAsync([address]);

            Assert.True(result.IsSuccess, result.Error?.Message);
            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);
            Assert.Equal(0x00, sent[0][10]);
            Assert.Equal(0x64, sent[0][11]);              // 100
            Assert.Equal(0x00, sent[1][10]);
            Assert.Equal(0x0A, sent[1][11]);              // 10
        }

        // ──────────────────────────────────────────────
        //  多成员计划跨片切片（非标设备固定大区块的真实形态）
        // ──────────────────────────────────────────────

        [Fact]
        public async Task ReadAsync_FixedRegionPlan_WithSplitting_SlicesMembersAcrossChunks()
        {
            // FixedRegionMerger 声明的区域数量可以超过协议上限（非标设备固定大区块）
            // ⇒ 分片后成员落在不同片里，切片必须仍按**计划起址**算偏移
            RecordingTransport transport = new();
            FixedRegionMerger merger = new()
            {
                Regions = [new ReadRegion { Area = "4X", StartAddress = 0, Quantity = 200 }]
            };
            ModbusDevice device = new(
                "test", "TestDevice", transport, new ModbusTcpMSpecCodec(),
                NullLogger<ModbusDevice>.Instance, merger, 1, Endian.BigEndianLsb,
                splitOversizedReads: true, registerReadBatchLength: ModbusProtocolLimits.MaxRegisterReadQuantity);

            byte[] firstPayload = new byte[250];          // 寄存器 0..124
            WriteRegister(firstPayload, 0, 0x0001);
            WriteRegister(firstPayload, 124, 0x007C);
            transport.EnqueueResponse(BuildResponse(0x0001, 0x03, firstPayload));

            byte[] secondPayload = new byte[150];         // 寄存器 125..199
            WriteRegister(secondPayload, 0, 0x007D);
            WriteRegister(secondPayload, 74, 0x00C7);
            transport.EnqueueResponse(BuildResponse(0x0002, 0x03, secondPayload));

            AddressDescriptor p0 = new() { Id = "p0", Area = "4X", Address = 0, Count = 1, DataType = DataType.UInt16 };
            AddressDescriptor p124 = new() { Id = "p124", Area = "4X", Address = 124, Count = 1, DataType = DataType.UInt16 };
            AddressDescriptor p125 = new() { Id = "p125", Area = "4X", Address = 125, Count = 1, DataType = DataType.UInt16 };
            AddressDescriptor p199 = new() { Id = "p199", Area = "4X", Address = 199, Count = 1, DataType = DataType.UInt16 };

            ReadResult result = await device.ReadAsync([p0, p124, p125, p199]);

            Assert.True(result.IsSuccess, result.Error?.Message);

            IReadOnlyList<byte[]> sent = transport.GetSentData();
            Assert.Equal(2, sent.Count);
            Assert.Equal(0x00, sent[0][10]);
            Assert.Equal(0x7D, sent[0][11]);              // 片 1 = 0..124（125）
            Assert.Equal(0x00, sent[1][8]);
            Assert.Equal(0x7D, sent[1][9]);               // 片 2 起址 = 125
            Assert.Equal(0x00, sent[1][10]);
            Assert.Equal(0x4B, sent[1][11]);              // 片 2 数量 = 75

            Assert.Equal((ushort)0x0001, result.Values["p0"].RawValue);
            Assert.Equal((ushort)0x007C, result.Values["p124"].RawValue);
            Assert.Equal((ushort)0x007D, result.Values["p125"].RawValue);   // 片 2 首寄存器
            Assert.Equal((ushort)0x00C7, result.Values["p199"].RawValue);   // 片 2 末寄存器
        }

        // ──────────────────────────────────────────────
        //  上限常量（客户端守卫与服务端校验共用同一来源）
        // ──────────────────────────────────────────────

        [Theory]
        [InlineData("0X", 2000)]
        [InlineData("1X", 2000)]
        [InlineData("0x", 2000)]
        [InlineData("3X", 125)]
        [InlineData("4X", 125)]
        [InlineData("DB1", 125)]
        public void GetMaxReadQuantity_ResolvesPerArea(string area, int expected)
        {
            Assert.Equal(expected, ModbusProtocolLimits.GetMaxReadQuantity(area));
        }

        [Fact]
        public void MaxBitReadQuantity_IsByteAligned()
        {
            // 位区分片的拼接正确性依赖「除末片外每片宽度是 8 的倍数」——
            // 位区片宽 = MaxBitReadQuantity（2000 = 250 × 8）。改动该常量必须同时按 8 对齐。
            Assert.Equal(0, ModbusProtocolLimits.MaxBitReadQuantity % 8);
        }

        [Fact]
        public void MaxRegisterReadQuantity_MatchesModbusSpec()
        {
            Assert.Equal(2000, ModbusProtocolLimits.MaxBitReadQuantity);
            Assert.Equal(125, ModbusProtocolLimits.MaxRegisterReadQuantity);
        }

        // ──────────────────────────────────────────────
        //  辅助
        // ──────────────────────────────────────────────

        private static ModbusDevice CreateDevice(
            RecordingTransport transport,
            bool splitOversizedReads = false,
            int registerReadBatchLength = ModbusProtocolLimits.MaxRegisterReadQuantity)
        {
            return new ModbusDevice(
                "test",
                "TestDevice",
                transport,
                new ModbusTcpMSpecCodec(),
                NullLogger<ModbusDevice>.Instance,
                null,
                1,
                Endian.BigEndianLsb,
                splitOversizedReads,
                registerReadBatchLength);
        }

        /// <summary>
        ///     构造 FC01/FC03 响应帧：MBAP(7) + FC + ByteCount + Data。
        /// </summary>
        private static byte[] BuildResponse(ushort transactionId, byte functionCode, byte[] data)
        {
            // MBAP length = unitId(1) + FC(1) + byteCount(1) + data
            int length = data.Length + 3;

            List<byte> bytes =
            [
                (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
                0x00, 0x00,
                (byte)(length >> 8), (byte)(length & 0xFF),
                0x01,
                functionCode,
                (byte)data.Length
            ];
            bytes.AddRange(data);
            return bytes.ToArray();
        }

        /// <summary>
        ///     按寄存器序（大端）写入响应载荷，便于构造跨片断言的数据。
        /// </summary>
        private static void WriteRegister(byte[] payload, int registerIndex, ushort value)
        {
            payload[registerIndex * 2] = (byte)(value >> 8);
            payload[registerIndex * 2 + 1] = (byte)(value & 0xFF);
        }

        /// <summary>
        ///     构造异常响应帧：MBAP(7) + (FC | 0x80) + exceptionCode。
        /// </summary>
        private static byte[] BuildExceptionResponse(ushort transactionId, byte functionCode, byte exceptionCode)
        {
            return
            [
                (byte)(transactionId >> 8), (byte)(transactionId & 0xFF),
                0x00, 0x00, 0x00, 0x03, 0x01,
                (byte)(functionCode | 0x80), exceptionCode
            ];
        }

        /// <summary>
        ///     记录型传输替身：响应按字节队列增量供数（<c>ReadExactAsync</c> 主路径），
        ///     发送帧在 <c>SendAsync</c> 记录点**立即克隆**（池化缓冲会被后续写覆写 ⇒
        ///     不克隆会读到假帧）。<see cref="FailOnSendNumber" /> 可注入「第 N 次发送即断链」。
        /// </summary>
        private sealed class RecordingTransport : ITransport
        {
            private readonly Queue<byte> _wire = new();
            private readonly List<byte[]> _sentData = new();

            public string ConnectionToken => "mock://recording";
            public bool IsConnected => true;

            /// <summary>第 N 次发送（1 基）抛出 ConnectionLost；null = 不注入故障。</summary>
            public int? FailOnSendNumber { get; set; }

            public void EnqueueResponse(byte[] data)
            {
                foreach (byte value in data)
                {
                    _wire.Enqueue(value);
                }
            }

            public IReadOnlyList<byte[]> GetSentData() => _sentData.AsReadOnly();

            public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                _sentData.Add((byte[])data.Clone());
                if (FailOnSendNumber == _sentData.Count)
                {
                    throw new TransportException(ErrorCode.ConnectionLost,
                        $"Injected transport fault on send #{_sentData.Count}");
                }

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

            /// <summary>FrameReader 主路径：按需精确供数，队列不足 = EOF（与 TcpTransport 一致）。</summary>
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
