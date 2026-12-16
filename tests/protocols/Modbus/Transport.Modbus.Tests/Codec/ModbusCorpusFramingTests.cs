using System;
using System.Collections.Generic;
using System.Reflection;
using Transport;
using Transport.Modbus.Codec;
using Transport.MSpec;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     「成帧规则入语料」试点：Modbus 三变体的语料帧长通道与两条锁。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         本类只锁**语料路线特有**的性质，逐功能码的数值表仍由
    ///         <see cref="ModbusRtuAsciiFramingTests" /> / <see cref="ModbusRtuFramingGapTests" /> /
    ///         <see cref="ModbusTcpFramingTests" /> 锁定（迁移前后断言一字未改 ⇒ 行为等价的证据）。
    ///     </para>
    ///     <para>
    ///         锁 A（缺键失步）：表外功能码必须返回 <see cref="FrameFraming.Desynchronized" />，
    ///         **绝不返回 0 或正数**。理由是探针 P9a 的实测：<c>typeSwitch</c> 无匹配 case 时引擎
    ///         静默跳过、返回字典里根本没有帧长键；拿 0 当帧长会静默切错帧，比抛异常更危险。
    ///         语料侧的兜底 case 显式产出 0，codec 侧「缺键 ⇒ 失步」+「0 ⇒ 失步」是两道独立的闸。
    ///     </para>
    /// </remarks>
    public class ModbusCorpusFramingTests
    {
        private readonly ModbusTcpMSpecCodec _tcp = new();
        private readonly ModbusRtuMSpecCodec _rtu = new();
        private readonly ModbusAsciiMSpecCodec _ascii = new();

        // ============================================================
        // 锁 A —— 表外功能码：失步，不返回 0/正数
        // ============================================================

        /// <summary>
        ///     表外功能码（0x0A/0x60/0x64/0x7F 都不在任何响应表里，且 bit7=0 ⇒ 不是异常响应）。
        /// </summary>
        [Theory]
        [InlineData(0x09)] // 未定义的“空位”
        [InlineData(0x0A)] // 未定义
        [InlineData(0x60)]
        [InlineData(0x64)]
        [InlineData(0x7F)]
        public void Rtu_UnlistedFunctionCode_IsDesynchronized_NeverZeroOrPositive(byte functionCode)
        {
            // 缓冲给足 8 字节：不是"字节不够"，而是"这串字节不是本协议响应"
            byte[] buffer = [0x01, functionCode, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

            int length = _rtu.GetFrameLength(buffer, buffer.Length);

            Assert.Equal(FrameFraming.Desynchronized, length);
            Assert.True(length <= FrameFraming.Desynchronized,
                $"帧长只能是三态哨兵或正数；表外功能码实得 {length}（0 会被静默当空帧切走）");
        }

        /// <summary>
        ///     语料兜底 case 显式产出 0 ⇒ codec 必须把它翻成失步（0 不是合法帧长）。
        /// </summary>
        [Fact]
        public void Rtu_FallbackCase_ZeroSignal_IsNotAFrameLength()
        {
            byte[] buffer = [0x01, 0x64, 0x02, 0x00, 0x00];

            int length = _rtu.GetFrameLength(buffer, buffer.Length);

            Assert.NotEqual(0, length);
            Assert.Equal(FrameFraming.Desynchronized, length);
        }

        // 三变体都走语料通道：协议工程不再覆写 GetFrameLength

        public static TheoryData<Type> ModbusCodecTypes() => new()
        {
            typeof(ModbusTcpMSpecCodec),
            typeof(ModbusRtuMSpecCodec),
            typeof(ModbusAsciiMSpecCodec)
        };

        [Theory]
        [MemberData(nameof(ModbusCodecTypes))]
        public void Codec_DoesNotOverride_GetFrameLength(Type codecType)
        {
            MethodInfo method = codecType.GetMethod(nameof(IProtocolCodec.GetFrameLength))!;

            Assert.Equal(typeof(MSpecProtocolCodec).FullName, method.GetBaseDefinition().DeclaringType!.FullName);
        }

        [Theory]
        [MemberData(nameof(ModbusCodecTypes))]
        public void Codec_DeclaresLengthDrivenFraming(Type codecType)
        {
            IProtocolCodec codec = (IProtocolCodec)Activator.CreateInstance(codecType)!;

            Assert.True(codec.SupportsLengthDrivenFraming);
        }

        // 异常响应 —— 三变体（ASCII 走 CRLF，TCP 走 MBAP 声明长度）

        [Fact]
        public void Tcp_ExceptionResponse_FramesByDeclaredLength()
        {
            // MBAP: tid=1, pid=0, length=3（unit 1 + fc 0x83 + exc 0x02）⇒ 总长 9
            byte[] buffer = [0x00, 0x01, 0x00, 0x00, 0x00, 0x03, 0x01, 0x83, 0x02];

            Assert.Equal(9, _tcp.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Rtu_ExceptionResponse_IsFiveBytes()
        {
            byte[] buffer = [0x01, 0x83, 0x02, 0xAA, 0xBB];

            Assert.Equal(5, _rtu.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Ascii_ExceptionResponse_FramesByCrlf()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":0183025A\r\n");

            Assert.Equal(buffer.Length, _ascii.GetFrameLength(buffer, buffer.Length));
        }

        // 截断帧 —— 三变体各自的三态（长度可定 ⇒ 报长度；不可定 ⇒ 等）

        [Fact]
        public void Tcp_TruncatedHeader_ReturnsNeedMoreData()
        {
            byte[] buffer = [0x00, 0x01, 0x00, 0x00, 0x00]; // 少 1 字节 length

            Assert.Equal(FrameFraming.NeedMoreData, _tcp.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Rtu_TruncatedAfterByteCount_StillReportsDeclaredLength()
        {
            byte[] buffer = [0x01, 0x03, 0x04]; // byteCount=4 已到，数据未到

            Assert.Equal(9, _rtu.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Ascii_TruncatedBeforeCrlf_ReturnsNeedMoreData()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":0103001000");

            Assert.Equal(FrameFraming.NeedMoreData, _ascii.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Ascii_SingleCrAtEnd_IsNotAFrameEnd()
        {
            // CR 到达但 LF 未到 ⇒ 分隔符跨界，必须等（不得把 CR 当帧尾）
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":010300100002\r");

            Assert.Equal(FrameFraming.NeedMoreData, _ascii.GetFrameLength(buffer, buffer.Length));
        }

        // 超长缓冲 —— 池化缓冲的脏尾巴不得参与判定

        [Fact]
        public void Tcp_DirtyTailBeyondDeclaredFrame_IsIgnored()
        {
            byte[] buffer = new byte[4096];
            Array.Fill(buffer, (byte)0xEE);
            buffer[0] = 0x00; buffer[1] = 0x01;                    // tid
            buffer[2] = 0x00; buffer[3] = 0x00;                    // pid
            buffer[4] = 0x00; buffer[5] = 0x0A;                    // length = 10 ⇒ 总长 16
            buffer[6] = 0x01; buffer[7] = 0x03; buffer[8] = 0x06;

            Assert.Equal(16, _tcp.GetFrameLength(buffer.AsSpan(0, 32), 32));
        }

        [Fact]
        public void Rtu_DirtyTailBeyondFrame_IsIgnored()
        {
            byte[] buffer = new byte[512];
            Array.Fill(buffer, (byte)0xEE);
            byte[] frame = [0x01, 0x03, 0x04, 0x00, 0x0A, 0x00, 0x14];
            frame.CopyTo(buffer, 0);

            Assert.Equal(9, _rtu.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void Ascii_DirtyTailWithStrayCrlf_StillDeliversFirstFrameOnly()
        {
            // 帧后跟脏尾巴（其中含 CR LF）：判定必须在**第一个** CR LF 处收尾
            byte[] frame = System.Text.Encoding.ASCII.GetBytes(":010300100002\r\n");
            byte[] buffer = new byte[64];
            Array.Fill(buffer, (byte)0xEE);
            frame.CopyTo(buffer, 0);

            Assert.Equal(frame.Length, _ascii.GetFrameLength(buffer, buffer.Length));
        }

        // 已知帧长表覆盖：语料 case 与现役功能码表逐条对应（抽查集）

        [Theory]
        [InlineData(0x01, 6)]   // Read Coils
        [InlineData(0x02, 6)]   // Read Discrete Inputs
        [InlineData(0x03, 4)]   // Read Holding Registers
        [InlineData(0x04, 8)]   // Read Input Registers
        [InlineData(0x0C, 8)]   // Get Comm Event Log（byteCount = 6 固定头 + events）
        [InlineData(0x11, 3)]   // Report Server ID（byteCount = serverId 字节数）
        [InlineData(0x14, 6)]   // Read File Record
        [InlineData(0x15, 6)]   // Write File Record
        [InlineData(0x17, 6)]   // Read/Write Multiple
        public void Rtu_ReadClassFamily_IsFivePlusByteCount(byte functionCode, byte byteCount)
        {
            // 只到 byteCount 字节：声明长度必须已可算（数据不必到齐）
            byte[] buffer = [0x01, functionCode, byteCount];

            Assert.Equal(5 + byteCount, _rtu.GetFrameLength(buffer, buffer.Length));
        }
    }
}
