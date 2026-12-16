using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Transport.Modbus.Codec;
using Transport.MSpec;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     编译式通道能力锁：**根编码的隐含长度与实际写入的主体必须一致**。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         形态（<c>modbus.mspec</c> 的 <c>ModbusTcpADU</c>）：
    ///         <c>[implicit uint 16 length 'pdu.lengthInBytes + 1']</c>。生成代码曾把
    ///         <c>pdu.lengthInBytes</c> 求成 <c>MSpecCompiledOps.ToBytes(Len_ModbusPDU(GetDict(values, "pdu")))</c>
    ///         —— 即「不管 <c>pdu</c> 在不在值字典里，都按类型结构预计算一个长度」。
    ///         <c>values</c> 缺 <c>pdu</c> 时 <c>Len_ModbusPDU(null)</c> 仍返回 8 bit（两个判别字段）
    ///         ⇒ 1 字节，而主体一个字节都不写 ⇒ MBAP 声明 2 字节载荷、实际只有 <c>unitIdentifier</c> 1 字节。
    ///         这正是「帧长声明与实收不一致 ⇒ FrameReader 死等」缺陷形态。
    ///     </para>
    ///     <para>
    ///         🔴 引擎（权威面）的口径是 <c>MSpecExpressionEvaluator.EvaluateFieldAccess</c> 的
    ///         「目标不在变量表 / 不是字典 ⇒ <c>lengthInBytes</c> 取 <b>0</b>」（已删除的运行期求值引擎同判据）。
    ///         编译式通道必须逐字节相同 —— 本文件就是那条等价锁，**不是**「按实写字节事后回填」：
    ///         后者会把 <c>'lengthInBytes - 24'</c> / <c>'pdu.lengthInBytes + 1'</c> 这类**算术**隐含长度
    ///         全部算错，把已经绿的家族（EIP / UMAS / AB-ETH）打红。
    ///     </para>
    /// </remarks>
    public class CompiledImplicitLengthAbsenceTests
    {
        private const string Root = "ModbusADU";
        private const string TcpCase = "ModbusTcpADU";

        private static MSpecCompiledCodecDescriptor Descriptor()
        {
            // 生成代码的注册走 [ModuleInitializer]：测试宿主未必触发过本工程程序集的模块初始化。
            RuntimeHelpers.RunModuleConstructor(typeof(ModbusTcpMSpecCodec).Module.ModuleHandle);

            Assert.True(
                MSpecCompiledCodecs.TryGetCodec(Root, out MSpecCompiledCodecDescriptor? descriptor),
                $"{Root} 未注册编译式通道：module initializer 没跑，或 csproj 的 MSpecCompiledCodec 根列表漏了这一项");
            return descriptor!;
        }

        private static Dictionary<string, object> Parameters() => new()
        {
            ["driverType"] = "MODBUS_TCP",
            ["response"] = false,
        };

        /// <summary>MBAP 头的 <c>length</c> 字段（偏移 4，大端 uint16）。</summary>
        private static int DeclaredLength(byte[] frame) => (frame[4] << 8) | frame[5];

        // 1. 🔴 缺嵌套复杂字段：声明长度 == 实写字节数（编译式通道自洽）

        [Fact]
        public void Encode_MissingNestedPdu_DeclaredLengthMatchesWrittenBytes_CompiledChannel()
        {
            // values 里没有 "pdu"：主体只剩 unitIdentifier 一字节。
            Dictionary<string, object> values = new()
            {
                ["_type"] = TcpCase,
                ["transactionIdentifier"] = (ushort)0x1234,
                ["unitIdentifier"] = (byte)0x07,
            };

            byte[] frame = Descriptor().Encode(values, Parameters(), null)
                ?? throw new InvalidOperationException("编译式编码返回 null（通道未覆盖 driverType=MODBUS_TCP）");

            // MBAP = 2(TID) + 2(protocolId const) + 2(length) + 1(unitId)；pdu 缺席 ⇒ 0 字节。
            Assert.Equal(7, frame.Length);
            Assert.Equal(frame.Length - 6, DeclaredLength(frame));
            Assert.Equal(0x01, DeclaredLength(frame));
        }

        // 2. 🔴 同一形状下编译式 == 引擎（逐字节）

        [Fact]
        public void Encode_MissingNestedPdu_MatchesRuntimeEngine_ByteForByte()
        {
            Dictionary<string, object> values = new()
            {
                ["_type"] = TcpCase,
                ["transactionIdentifier"] = (ushort)0x1234,
                ["unitIdentifier"] = (byte)0x07,
            };
            Dictionary<string, object> parameters = Parameters();

            byte[] compiled = Descriptor().Encode(values, parameters, null)
                ?? throw new InvalidOperationException("编译式编码返回 null（通道未覆盖 driverType=MODBUS_TCP）");

            // 引擎对照（显式取引擎 ⇒ 本用例不参与「零引擎」锁）。
            CompiledCorpus engine = CompiledCorpus.FromCodec(new ModbusTcpMSpecCodec());
            byte[] fromEngine = engine.Encode(Root, new Dictionary<string, object>(values), parameters);

            Assert.Equal(fromEngine, compiled);
            Assert.Equal(fromEngine.Length, DeclaredLength(fromEngine) + 6);
        }

        // 3. 对照：pdu 存在时两条通道同样逐字节相等（修缺口不许动正常路径）

        [Fact]
        public void Encode_WithNestedPdu_MatchesRuntimeEngine_ByteForByte()
        {
            Dictionary<string, object> values = new()
            {
                ["_type"] = TcpCase,
                ["transactionIdentifier"] = (ushort)0x4321,
                ["unitIdentifier"] = (byte)0x01,
                ["pdu"] = new Dictionary<string, object>
                {
                    ["_type"] = "ModbusPDUReadHoldingRegistersRequest",
                    ["startingAddress"] = (ushort)0x0000,
                    ["quantity"] = (ushort)0x0001,
                },
            };
            Dictionary<string, object> parameters = Parameters();

            byte[] compiled = Descriptor().Encode(values, parameters, null)
                ?? throw new InvalidOperationException("编译式编码返回 null（通道未覆盖 driverType=MODBUS_TCP）");

            CompiledCorpus engine = CompiledCorpus.FromCodec(new ModbusTcpMSpecCodec());
            byte[] fromEngine = engine.Encode(Root, new Dictionary<string, object>(values), parameters);

            // 2+2+2+1 MBAP + 5 B PDU（FC03 + 起始地址 + 数量），length = 1 + 5 = 6。
            Assert.Equal(12, compiled.Length);
            Assert.Equal(6, DeclaredLength(compiled));
            Assert.Equal(fromEngine, compiled);
        }
    }
}
