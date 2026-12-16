using Transport.MSpec;
using Xunit;

namespace Transport.MSpec.Tests.Codec
{
    /// <summary>
    ///     <see cref="IProtocolCodec.SupportsLengthDrivenFraming" /> 基类的派生规则。
    ///
    ///     规则（mspec + 上游双重印证为准）：
    ///     - MSpecProtocolCodec：有声明式长度字段（FrameLengthOffset >= 0）→ true；无 → false
    ///     （RTU/ASCII 经继承链与显式覆写均为 true，见 Modbus 侧 codec。）
    /// </summary>
    public class FramingCapabilityBaseTests
    {
        private const string MinimalMspec = """
            [type Packet
                [simple uint 8 kind]
                [simple uint 16 value]
            ]
            """;

        private sealed class DeclaredLengthCodec : MSpecProtocolCodec
        {
            public DeclaredLengthCodec() : base(MinimalMspec, "Packet", "Declared") { }
            protected override int MinFrameSize => 4;
            protected override int FrameLengthOffset => 0;
        }

        private sealed class NoLengthCodec : MSpecProtocolCodec
        {
            public NoLengthCodec() : base(MinimalMspec, "Packet", "NoLength") { }
        }

        [Fact]
        public void MSpecCodec_WithDeclaredLengthField_IsTrue()
        {
            DeclaredLengthCodec codec = new();

            Assert.True(((IProtocolCodec)codec).SupportsLengthDrivenFraming);
        }

        [Fact]
        public void MSpecCodec_WithoutLengthField_IsFalse()
        {
            NoLengthCodec codec = new();

            // FrameLengthOffset = -1 → GetFrameLength 返回 availableBytes → 无真实帧边界
            Assert.False(((IProtocolCodec)codec).SupportsLengthDrivenFraming);
        }
    }
}
