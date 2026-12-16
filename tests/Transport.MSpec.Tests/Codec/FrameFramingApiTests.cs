using Xunit;

namespace Transport.MSpec.Tests.Codec
{
    /// <summary>
    ///     三态成帧 API（对齐上游 PLC4X <c>MessageCodecBase.calculateTotalMessageSize</c>）。
    ///
    ///     上游语义（`plc4j/spi/drivers/.../MessageCodecBase.java` L64/L72/L128-212）：
    ///       <c>NEED_MORE_DATA = -1</c>  帧头不足以定长 → 等，**不消费任何字节**
    ///       <c>DESYNCHRONIZED = -2</c>  这些字节不构成消息开头 → 重同步
    ///       <c>&gt; 0</c>               整帧总长
    ///
    ///     契约（本文件锁定）：
    ///      1. **DIM 桥接**：只实现布尔 <c>CheckFrame</c> 的 codec 自动获得三态入口，映射为
    ///         Complete→availableBytes、Incomplete→NeedMoreData、Invalid→Desynchronized。
    ///         这是纯增量：21 个 <c>*InterfaceLockTests</c> 里的 <c>StubCodec</c> 零改动可编译。
    ///      2. **NeedMoreData 必须"不消费"**：返回值不携带任何长度信息，调用方据此原样保留缓冲。
    ///      3. <see cref="MSpecProtocolCodec" />：长度字段本身不够读 → NeedMoreData；
    ///         够读 → <c>FrameLengthAdjustment + declaredLen</c>；无长度字段 → availableBytes。
    ///      4. **无符号读取**（上游 bug 教训，`ModbusPlcDiscoverer.aduLength` L67-70 注释：
    ///         *"Read as a signed short ... a declared length near the top of the field came out
    ///         negative - and the next thing done with it was to allocate an array that long."*）
    ///         → declared = 0xFFFF 必须得正数，绝不为负。
    /// </summary>
    public class FrameFramingApiTests
    {
        // ============================================================
        // 测试替身
        // ============================================================

        /// <summary>只实现布尔 CheckFrame 的最小 codec —— 验证 DIM 桥接。</summary>
        private sealed class BoolOnlyCodec : IProtocolCodec
        {
            public FrameCheckResult Result { get; set; } = FrameCheckResult.Complete;

            /// <summary>CheckFrame 收到的 length（验证桥接传参正确）。</summary>
            public int LastLength { get; private set; }

            public string ProtocolName => "BoolOnly";

            public byte[] Encode(ProtocolRequest request) => [0x01];

            public ProtocolResponse Decode(byte[] data) => new() { IsSuccess = true, Data = data };

            public FrameCheckResult CheckFrame(byte[] buffer, int offset, int length)
            {
                LastLength = length;
                return Result;
            }
        }

        private const string MinimalMspec = """
            [type Packet
                [simple uint 8 kind]
                [simple uint 16 value]
            ]
            """;

        /// <summary>声明式长度字段 codec：offset 2 的 uint16 BE + adjustment 4（缓冲首两字节 AA 55 只是占位数据）。</summary>
        private sealed class LengthFieldCodec : MSpecProtocolCodec
        {
            public LengthFieldCodec() : base(MinimalMspec, "Packet", "LengthField")
            {
            }

            protected override int MinFrameSize => 4;
            protected override int FrameLengthOffset => 2;
            protected override int FrameLengthAdjustment => 4;
        }

        /// <summary>无长度字段的 codec（FrameLengthOffset 保持 -1）。</summary>
        private sealed class NoLengthFieldCodec : MSpecProtocolCodec
        {
            public NoLengthFieldCodec() : base(MinimalMspec, "Packet", "NoLengthField")
            {
            }

            protected override int MinFrameSize => 2;
        }

        // ============================================================
        // 1. 三态常量（对标 NEED_MORE_DATA / DESYNCHRONIZED）
        // ============================================================

        [Fact]
        public void FrameFraming_Constants_MatchUpstreamValues()
        {
            // 上游 MessageCodecBase L64/L72
            Assert.Equal(-1, FrameFraming.NeedMoreData);
            Assert.Equal(-2, FrameFraming.Desynchronized);
        }

        [Fact]
        public void FramingFailureMode_DefaultIsThrow_PerUserDecision()
        {
            // 用户决策第 3 项：「畸形即报错和失步重同步双模式，**默认畸形即报错**」。
            // 上游把 Resynchronize 硬编码为唯一行为，Transport 默认 Throw 是**有意的偏离**
            // （工控主站一问一答场景下静默重同步会掩盖接线/波特率/从站地址错误）。
            // default(FramingFailureMode) 必须是 Throw，否则新代码会意外继承上游语义。
            Assert.Equal(FramingFailureMode.Throw, default(FramingFailureMode));
            Assert.Equal(0, (int)FramingFailureMode.Throw);
            Assert.Equal(1, (int)FramingFailureMode.Resynchronize);
        }

        // ============================================================
        // 2. DIM 桥接：布尔 CheckFrame → 三态
        // ============================================================

        [Fact]
        public void GetFrameLength_DimBridge_Complete_ReturnsAvailableBytes()
        {
            BoolOnlyCodec codec = new() { Result = FrameCheckResult.Complete };
            IProtocolCodec via = codec; // DIM 只对接口引用可见
            byte[] buffer = new byte[16];

            int len = via.GetFrameLength(buffer, 10);

            Assert.Equal(10, len);
            Assert.Equal(10, codec.LastLength); // availableBytes 原样传入
        }

        [Fact]
        public void GetFrameLength_DimBridge_Incomplete_ReturnsNeedMoreData()
        {
            BoolOnlyCodec codec = new() { Result = FrameCheckResult.Incomplete };
            IProtocolCodec via = codec;

            Assert.Equal(FrameFraming.NeedMoreData, via.GetFrameLength(new byte[16], 10));
        }

        [Fact]
        public void GetFrameLength_DimBridge_Invalid_ReturnsDesynchronized()
        {
            BoolOnlyCodec codec = new() { Result = FrameCheckResult.Invalid };
            IProtocolCodec via = codec;

            Assert.Equal(FrameFraming.Desynchronized, via.GetFrameLength(new byte[16], 10));
        }

        [Fact]
        public void MinimumHeaderSize_DimDefault_IsOne()
        {
            // 无长度概念的 codec：1 字节即可交给 CheckFrame 判定
            BoolOnlyCodec codec = new();
            IProtocolCodec via = codec;

            Assert.Equal(1, via.MinimumHeaderSize);
        }

        // ============================================================
        // 3. MSpecProtocolCodec：声明式钩子的三态实现
        // ============================================================

        [Fact]
        public void GetFrameLength_LengthFieldNotFullyArrived_ReturnsNeedMoreData()
        {
            LengthFieldCodec codec = new();
            byte[] buffer = [0xAA, 0x55, 0x00]; // 长度字段在 offset 2..3，只到 1 字节

            Assert.Equal(FrameFraming.NeedMoreData, codec.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void GetFrameLength_DeclaredLengthSatisfied_ReturnsTotalLength()
        {
            LengthFieldCodec codec = new();
            // 前导 AA 55 占位 + declared 0x000A(=10) → total = adjustment 4 + 10 = 14
            byte[] buffer = [0xAA, 0x55, 0x00, 0x0A, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA];

            Assert.Equal(14, codec.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void GetFrameLength_DeclaredLengthExceedsAvailable_ReturnsDeclaredTotalNotNeedMoreData()
        {
            LengthFieldCodec codec = new();
            // 声明 14 字节，但只到了 6。
            //
            // **必须返回 14，而不是 NeedMoreData** —— 对齐上游 MessageCodecBase：
            //   calculateTotalMessageSize 只负责算长度，"够不够"由接收循环判断
            //   （L188 `if (availableBytes < totalMessageSize) return;`）。
            // 若把"长度已知但未齐"折叠成 NeedMoreData，调用方就永远拿不到声明的长度，
            // 也就无法做 getReceiveCapacity() 上界校验 —— 那正是上游
            // ("a length the transport can never hold is not worth waiting for") 修掉的
            // 静默永久等待：对端可以声称一个我方缓冲永远装不下的长度。
            byte[] buffer = [0xAA, 0x55, 0x00, 0x0A, 0x11, 0x22];

            Assert.Equal(14, codec.GetFrameLength(buffer, 6));
        }

        [Fact]
        public void GetFrameLength_NeedMoreData_OnlyWhenLengthItselfUnknown()
        {
            LengthFieldCodec codec = new();
            // NeedMoreData 的唯一合法含义：**长度字段本身还没到齐，算不出长度**。
            // 一旦能算出长度，无论数据够不够都返回该长度。
            byte[] headerOnly = [0xAA, 0x55, 0x00, 0x0A]; // 长度字段齐了，声明 14

            Assert.Equal(FrameFraming.NeedMoreData, codec.GetFrameLength([0xAA, 0x55, 0x00], 3));
            Assert.Equal(14, codec.GetFrameLength(headerOnly, 4));
        }

        [Fact]
        public void GetFrameLength_NoLengthField_ReturnsAvailableBytes()
        {
            NoLengthFieldCodec codec = new();
            byte[] buffer = [0x01, 0x02, 0x03, 0x04, 0x05];

            // 无长度字段 → 无法自行定长，把"当前可用"整体当一帧（与现有 CheckFrame 返回 Complete 一致）
            Assert.Equal(5, codec.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void GetFrameLength_BelowMinFrameSize_ReturnsNeedMoreData()
        {
            LengthFieldCodec codec = new();
            byte[] buffer = [0xAA, 0x55]; // MinFrameSize = 4

            Assert.Equal(FrameFraming.NeedMoreData, codec.GetFrameLength(buffer, 2));
        }

        [Fact]
        public void MinimumHeaderSize_MSpecDefault_EqualsMinFrameSize()
        {
            // 保守默认：未显式声明时沿用 MinFrameSize，保证既有协议行为不变
            LengthFieldCodec codec = new();

            Assert.Equal(4, codec.MinimumHeaderSize);
        }

        // ============================================================
        // 4. 无符号读取（上游 bug 教训）
        // ============================================================

        [Fact]
        public void GetFrameLength_DeclaredLengthTopOfField_StaysPositive()
        {
            LengthFieldCodec codec = new();
            // declared = 0xFFFF。若按 signed short 读会得 -1，+4 = 3 → 会"成帧"出 3 字节的垃圾。
            // 上游正是栽在这里（aduLength 注释），必须无符号。
            byte[] buffer = [0xAA, 0x55, 0xFF, 0xFF];

            int len = codec.GetFrameLength(buffer, buffer.Length);

            Assert.True(len > 0, $"declared 0xFFFF 必须得正帧长，实得 {len}");
            Assert.Equal(4 + 0xFFFF, len);
        }
    }
}
