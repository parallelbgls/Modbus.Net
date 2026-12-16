using Transport.MSpec;

namespace Transport.MSpec.Tests.Codec
{
    /// <summary>
    ///     声明式成帧钩子的**宽度**（<c>FrameLengthFieldWidth</c> 1/2/4）语义锁定。
    ///
    ///     宽度 2 是生产路径（Modbus TCP 的 MBAP length）；宽度 1 / 4 的替身按上游
    ///     uint8（1 字节长度字段）与 uint32（4 字节长度字段 + 6 字节头）的形态取参，
    ///     锁定"钩子暂无生产用户也要有测试"的边界语义，防止它悄悄坏掉。
    ///
    ///     关键契约（与手写实现同规）：
    ///     - 声明长度 &gt; availableBytes 时**返回声明长度**而非 NeedMoreData
    ///       （FrameReader 的 ReceiveCapacity 上界校验依赖它）
    ///     - 宽度 4 按 **long** 无符号累加（上游 long 运算后收窄的教训），
    ///       总长超 int.MaxValue → Desynchronized（可表达性守卫）
    ///     - 长度字段一律按大端（BE）读取
    /// </summary>
    public class FrameLengthWidthHookTests
    {
        private const string MinimalMspec = """
            [type Packet
                [simple uint 8 kind]
                [simple uint 16 value]
            ]
            """;

        /// <summary>宽度 1（uint8）声明式 codec：长度字段 @1、adjustment +2（1 字节长度字段形态，首字节 0x68 只是占位）。</summary>
        private sealed class Width1Codec : MSpecProtocolCodec
        {
            public Width1Codec() : base(MinimalMspec, "Packet", "Width1") { }
            public override int MinimumHeaderSize => 2;
            protected override int FrameLengthOffset => 1;
            protected override int FrameLengthFieldWidth => 1;
            protected override int FrameLengthAdjustment => 2;
        }

        /// <summary>宽度 4（uint32 BE）但**无上界**：验证 totalLong &gt; int.MaxValue 的可表达性守卫。</summary>
        private sealed class Width4NoMaxCodec : MSpecProtocolCodec
        {
            public Width4NoMaxCodec() : base(MinimalMspec, "Packet", "Width4NoMax") { }
            public override int MinimumHeaderSize => 6;
            protected override int FrameLengthOffset => 2;
            protected override int FrameLengthFieldWidth => 4;
            protected override int FrameLengthAdjustment => 6;
        }

        // ---------- 宽度 1（uint8，1 字节长度字段形态） ----------

        [Fact]
        public void Width1_NormalFrame_ReturnsDeclaredPlusAdjustment()
        {
            Width1Codec codec = new();

            // 0x68 占位 + 长度字段 10 → 总长 12（上游 1 字节长度字段 + 头部 adjustment 的同式）
            byte[] frame = [0x68, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

            Assert.Equal(12, codec.GetFrameLength(frame, frame.Length));
        }

        [Fact]
        public void Width1_LengthFieldNotArrived_NeedMoreData()
        {
            Width1Codec codec = new();
            byte[] frame = [0x68];

            // 首字节到了、长度字段未到 → 算不出（门槛 MinimumHeaderSize=2）
            Assert.Equal(FrameFraming.NeedMoreData, codec.GetFrameLength(frame, 1));
        }

        [Fact]
        public void Width1_DeclaredLengthExceedsAvailable_ReturnsDeclaredNotNeedMoreData()
        {
            Width1Codec codec = new();

            // 长度字段 200 → 声明总长 202，但只到达 2 字节 —— 关键契约：返回 202
            byte[] frame = [0x68, 200];

            Assert.Equal(202, codec.GetFrameLength(frame, 2));
        }

        [Fact]
        public void Width1_MaxDeclared_IsBoundedBy255()
        {
            Width1Codec codec = new();

            // uint8 天然 ≤ 255 → 总长 ≤ 257，绝无负数（对标上游 signed-short 教训）
            byte[] frame = [0x68, 255];

            Assert.Equal(257, codec.GetFrameLength(frame, frame.Length));
        }

        // ---------- 宽度 4（uint32，长整数累加守卫） ----------

        [Fact]
        public void Width4NoMax_TotalExceedsIntMax_Desynchronized()
        {
            Width4NoMaxCodec codec = new();

            // 长度字段 0xFFFFFFFF → declared 4294967295 + 6 > int.MaxValue → 可表达性守卫判失步
            byte[] frame = [0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF];

            Assert.Equal(FrameFraming.Desynchronized, codec.GetFrameLength(frame, frame.Length));
        }

        // ---------- 宽度 2 默认路径回归钉（既有行为不变） ----------

        [Fact]
        public void Width2Default_BigEndian_BehaviorUnchanged()
        {
            Declared2BeCodec codec = new();

            // 长度字段 @0 BE = 00 08 → 8 + adjustment 4 = 12
            byte[] frame = [0x00, 0x08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

            Assert.Equal(12, codec.GetFrameLength(frame, frame.Length));
        }

        private sealed class Declared2BeCodec : MSpecProtocolCodec
        {
            public Declared2BeCodec() : base(MinimalMspec, "Packet", "D2Be") { }
            protected override int FrameLengthOffset => 0;
            protected override int FrameLengthAdjustment => 4;
        }
    }
}
