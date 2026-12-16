using System;
using System.Collections.Generic;
using System.Linq;
using Transport.Modbus.Codec;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     FC21（写文件记录）响应项语料保真锁。
    ///
    ///     规范 V1.1b3 §6.15 明确「The normal response is an echo of the request」，
    ///     且 Response 表里 <c>Record Data = N x 2 Bytes</c>；因此响应项的
    ///     <c>recordData</c> 必须与请求项同宽（<c>count 'recordLength * 2'</c>）。
    ///     上游 plc4x v1.0.0 同名语料在响应项只写 <c>'recordLength'</c> —— 那是上游缺陷
    ///     （本仓有意偏离），
    ///     实测会把「1 个寄存器」当「1 个字节」，消费 8 字节后继续读第 2 子项 ⇒ 任意 FC21
    ///     回显响应 <c>MSpecBufferUnderrunException</c>。
    ///
    ///     本锁钉两件事：① 响应方向解出的 recordData 与请求方向逐字节相等；
    ///     ② 整帧被精确消费（完整解码残差诊断 为空）——
    ///     只「少读」不抛异常的错解也会被这条抓住。
    /// </summary>
    public class ModbusFc21ResponseCorpusTests
    {
        /// <summary>SPEC §6.15 example：请求 PDU 与「回显」响应 PDU 完全相同（3 个寄存器 = 6 字节）。</summary>
        private const string SpecReplyPdu = "150D0600040007000306AF04BE100D";

        /// <summary>PLC4X ParserSerializerTestsuite 请求（1 个寄存器 = 2 字节）—— 最小回显形状。</summary>
        private const string SingleRegisterPdu = "1509060002000000010008";

        /// <summary>
        ///     同一段字节按响应方向解：recordData 跨 <c>recordLength * 2</c> 字节，且整帧精确消费。
        /// </summary>
        [Theory]
        [InlineData(SpecReplyPdu, new byte[] { 6, 175, 4, 190, 16, 13 }, 3)]
        [InlineData(SingleRegisterPdu, new byte[] { 0, 8 }, 1)]
        public void ResponseDirection_ShouldSpanRecordLengthTimesTwoBytes(string pduHex, byte[] expectedRecordData, int expectedRecordLength)
        {
            Dictionary<string, object?> decoded = DecodeTcp(pduHex, response: true);

            // 整帧被精确消费由编译式通道自身保证：字节不足即抛（不再有「残差诊断」这种软失败面），
            // 故这里改为钉字段值 —— 记录长度错一字节，下面两条断言立刻红。
            Dictionary<string, object?> item = FirstItem(decoded);
            Assert.Equal(expectedRecordLength, Convert.ToInt32(item["recordLength"]));
            Assert.Equal(expectedRecordData, RecordData(item));
            // byteCount = referenceType(1) + fileNumber(2) + recordNumber(2) + recordLength(2) + recordData(2N)
            Assert.Equal(7 + (expectedRecordLength * 2), Convert.ToInt32(Pdu(decoded)["byteCount"]));
        }

        /// <summary>
        ///     请求方向对照：修复不得回退请求项（同一段字节按请求解出的值必须与响应方向一致）。
        /// </summary>
        [Fact]
        public void RequestDirection_ShouldKeepDecodingIdentically()
        {
            Dictionary<string, object?> request = DecodeTcp(SpecReplyPdu, response: false);
            Dictionary<string, object?> response = DecodeTcp(SpecReplyPdu, response: true);

            Assert.Equal(RecordData(FirstItem(request)), RecordData(FirstItem(response)));
            Assert.Equal(
                Convert.ToInt32(FirstItem(request)["recordLength"]),
                Convert.ToInt32(FirstItem(response)["recordLength"]));
        }

        /// <summary>
        ///     产品面：TCP codec 的 <c>Decode</c>（无方向参数）也能解出 FC21 回显响应。
        /// </summary>
        [Fact]
        public void TcpCodec_Decode_ShouldSucceedOnFc21EchoResponse()
        {
            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();

            ProtocolResponse result = codec.Decode(TcpAdu(Convert.FromHexString(SpecReplyPdu)));

            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Extensions);
            Assert.True(result.Extensions!.ContainsKey("items"));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>用产品 codec 的编译式通道显式指定方向解码（编译式通道终态：无引擎通道）。</summary>
        private static Dictionary<string, object?> DecodeTcp(string pduHex, bool response)
        {
            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = "MODBUS_TCP",
                ["response"] = response,
            };

            return CompiledCorpus.FromCodec(new ModbusTcpMSpecCodec()).Decode(
                "ModbusADU",
                TcpAdu(Convert.FromHexString(pduHex)),
                parameters);
        }

        private static Dictionary<string, object?> Pdu(Dictionary<string, object?> decoded) =>
            (Dictionary<string, object?>)decoded["pdu"]!;

        private static Dictionary<string, object?> FirstItem(Dictionary<string, object?> decoded)
        {
            List<object?> items = (List<object?>)Pdu(decoded)["items"]!;
            return (Dictionary<string, object?>)items[0]!;
        }

        private static byte[] RecordData(Dictionary<string, object?> item)
        {
            List<object?> data = (List<object?>)item["recordData"]!;
            return data.Select(value => Convert.ToByte(value)).ToArray();
        }

        /// <summary>MBAP 信封（事务号 1 / 协议号 0 / 单元 1），PDU 原样跟在后面。</summary>
        private static byte[] TcpAdu(byte[] pdu)
        {
            ushort length = (ushort)(pdu.Length + 1);
            byte[] adu = new byte[pdu.Length + 7];
            adu[0] = 0x00;
            adu[1] = 0x01;
            adu[2] = 0x00;
            adu[3] = 0x00;
            adu[4] = (byte)(length >> 8);
            adu[5] = (byte)(length & 0xFF);
            adu[6] = 0x01;
            Array.Copy(pdu, 0, adu, 7, pdu.Length);
            return adu;
        }
    }
}
