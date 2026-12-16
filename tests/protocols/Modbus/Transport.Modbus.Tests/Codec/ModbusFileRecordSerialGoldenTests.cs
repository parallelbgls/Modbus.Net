using System;
using System.Collections.Generic;
using System.Linq;
using Transport;
using Transport.Modbus.Codec;
using Transport.MSpec;
using Transport.MSpec.TestHelpers;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     FC20 / FC21（文件记录）串口金帧回归锁。
    ///     <para>
    ///         缺陷：引擎 <c>ARRAY_SIZE_IN_BYTES</c> 对复杂数组按**元素个数**计（每个 Dictionary 记 1 字节），
    ///         而串口校验和是 <c>STATIC_CALL("rtuCrcCheck"/"asciiLrcCheck", address, pdu)</c>，
    ///         处理器把**已解码 PDU 重编码**后再算 CRC/LRC ⇒ <c>byteCount</c> 一错，合法帧一律 checksum 失败。
    ///         TCP 没有 checksum 字段，所以该缺陷在 TCP 面完全不可见。
    ///     </para>
    ///     <para>
    ///         金帧出处（一手）：
    ///         —— SPEC V1.1b3 §6.14/§6.15 与上游 plc4x <c>ParserSerializerTestsuite.xml</c>；
    ///         帧为**离线金帧**（非真机抓包：上游 pcapng 的 3030 段里只有 FC03）。
    ///     </para>
    ///     <para>
    ///         为什么金帧解码统一走「引擎 + 显式方向」：产品面 <c>codec.Decode()</c> 的方向是猜出来的
    ///         （响应先试、只有 <c>MSpecChecksumException</c> 才回首试请求）。FC21 请求字节按**响应**类型解时，
    ///         只读语料的响应项 <c>recordData count 'recordLength'</c> 少一个 <c>*2</c>（F-6 报告 R2）
    ///         ⇒ 先撞 <c>MSpecBufferUnderrunException</c>，而回退链不接这个异常 —— 那条与本卡的
    ///         ARRAY_SIZE 缺陷无关。显式方向锁的正是本卡缺陷：修复前同一调用抛
    ///         <c>MSpecChecksumException</c>（expected 55815 / got 54795）。
    ///     </para>
    /// </summary>
    public class ModbusFileRecordSerialGoldenTests
    {
        private const string RtuDriver = "MODBUS_RTU";
        private const string AsciiDriver = "MODBUS_ASCII";

        private readonly ModbusRtuMSpecCodec _rtu = new();
        private readonly ModbusAsciiMSpecCodec _ascii = new();

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static long Long(object? value) => Transport.MSpec.Runtime.MSpecExpressionEvaluator.ToLong(value);

        private static Dictionary<string, object?> DecodeAdu(
            MSpecProtocolCodec codec, string driverType, string aduHex, bool response)
        {
            Dictionary<string, object?> decoded = CompiledCorpus.FromCodec(codec).Decode(
                "ModbusADU",
                Hex(aduHex),
                new Dictionary<string, object> { ["driverType"] = driverType, ["response"] = response });

            return (Dictionary<string, object?>)decoded["pdu"]!;
        }

        private static List<Dictionary<string, object?>> Items(Dictionary<string, object?> pdu) =>
            pdu["items"] is List<object> list
                ? list.Cast<Dictionary<string, object?>>().ToList()
                : throw new Xunit.Sdk.XunitException("decoded 'items' is not a list of element dictionaries");

        private static byte[] ToBytes(object? value) => value switch
        {
            byte[] bytes => bytes,
            List<object> list => list.Select(item => (byte)Long(item)).ToArray(),
            _ => throw new Xunit.Sdk.XunitException(
                $"decoded byte array has unexpected shape: {value?.GetType().Name ?? "null"}")
        };

        // 解码面（引擎 + 显式方向）：4 条金帧 × RTU/ASCII
        // 修复前 4 条全部抛 MSpecChecksumException（重编码的 byteCount 与线上不符）

        [Theory]
        // S20-REQ：SPEC §6.14 请求（2 子请求）
        [InlineData(false, "01140e0600040001000206000300090002f4fd", 0x14, 14, 2)]
        // S20-RESP：SPEC §6.14 响应（byteCount 0x0C）
        [InlineData(true, "01140c05060dfe0020050633cd004079a1", 0x14, 12, 2)]
        // G20-RESP：plc4x ParserSerializerTestsuite 响应（byteCount 0x18）
        [InlineData(true, "0114180506000000001106000000000000000000000000000000002426", 0x14, 24, 2)]
        // S21-REQ：SPEC §6.15 请求（1 子请求，3 个寄存器）
        [InlineData(false, "01150d0600040007000306af04be100dd60b", 0x15, 13, 1)]
        public void Rtu_EngineDecode_FileRecordGoldenFrame_Succeeds(
            bool response, string aduHex, int functionCode, long byteCount, int itemCount)
        {
            Dictionary<string, object?> pdu = DecodeAdu(_rtu, RtuDriver, aduHex, response);

            Assert.Equal((byte)functionCode, (byte)Long(pdu["functionFlag"]));
            Assert.Equal(byteCount, Long(pdu["byteCount"]));
            Assert.Equal(itemCount, Items(pdu).Count);
        }

        [Theory]
        // S20-REQ
        [InlineData(false, "3a3031313430453036303030343030303130303032303630303033303030393030303242430d0a", 0x14, 14, 2)]
        // S20-RESP
        [InlineData(true, "3a30313134304330353036304446453030323030353036333343443030343035450d0a", 0x14, 12, 2)]
        // G20-RESP
        [InlineData(true, "3a30313134313830353036303030303030303031313036303030303030303030303030303030303030303030303030303030303030303042310d0a", 0x14, 24, 2)]
        // S21-REQ
        [InlineData(false, "3a303131353044303630303034303030373030303330364146303442453130304433350d0a", 0x15, 13, 1)]
        public void Ascii_EngineDecode_FileRecordGoldenFrame_Succeeds(
            bool response, string aduHex, int functionCode, long byteCount, int itemCount)
        {
            // ASCII 金帧是文本壳（':' + hex + CR LF），剥壳后的二进制 ADU 才喂引擎。
            Dictionary<string, object?> pdu = DecodeAdu(_ascii, AsciiDriver, BinaryAduHex(aduHex), response);

            Assert.Equal((byte)functionCode, (byte)Long(pdu["functionFlag"]));
            Assert.Equal(byteCount, Long(pdu["byteCount"]));
            Assert.Equal(itemCount, Items(pdu).Count);
        }

        [Fact]
        public void Rtu_EngineDecode_Fc20Response_GoldenFrame_KeepsPerItemFieldValues()
        {
            List<Dictionary<string, object?>> items = Items(DecodeAdu(_rtu, RtuDriver, "01140c05060dfe0020050633cd004079a1", response: true));

            Assert.Equal(6L, Long(items[0]["referenceType"]));
            Assert.Equal(5L, Long(items[0]["dataLength"]));
            Assert.Equal(new byte[] { 0x0D, 0xFE, 0x00, 0x20 }, ToBytes(items[0]["data"]));
            Assert.Equal(6L, Long(items[1]["referenceType"]));
            Assert.Equal(new byte[] { 0x33, 0xCD, 0x00, 0x40 }, ToBytes(items[1]["data"]));
        }

        [Fact]
        public void Rtu_EngineDecode_Fc21Request_GoldenFrame_KeepsRecordData()
        {
            Dictionary<string, object?> item = Items(DecodeAdu(_rtu, RtuDriver, "01150d0600040007000306af04be100dd60b", response: false))[0];

            Assert.Equal(6L, Long(item["referenceType"]));
            Assert.Equal(4L, Long(item["fileNumber"]));
            Assert.Equal(7L, Long(item["recordNumber"]));
            Assert.Equal(3L, Long(item["recordLength"]));
            Assert.Equal(new byte[] { 0x06, 0xAF, 0x04, 0xBE, 0x10, 0x0D }, ToBytes(item["recordData"]));
        }

        // 解码面（产品面 codec.Decode，方向靠猜）：方向可自洽的 3 条金帧

        [Theory]
        [InlineData("01140e0600040001000206000300090002f4fd", 0x14, 14, 2)]
        [InlineData("01140c05060dfe0020050633cd004079a1", 0x14, 12, 2)]
        [InlineData("0114180506000000001106000000000000000000000000000000002426", 0x14, 24, 2)]
        public void Rtu_Decode_FileRecordGoldenFrame_Succeeds(string aduHex, int functionCode, long byteCount, int itemCount)
        {
            ProtocolResponse response = _rtu.Decode(Hex(aduHex));

            Assert.True(response.IsSuccess, $"RTU 金帧解码失败: {aduHex} (ErrorCode={response.ErrorCode})");
            Assert.Equal((byte)functionCode, (byte)Long(response.Extensions!["functionFlag"]));
            Assert.Equal(byteCount, Long(response.Extensions!["byteCount"]));
            Assert.Equal(itemCount, ((List<object>)response.Extensions!["items"]).Count);
        }

        [Theory]
        [InlineData("3a3031313430453036303030343030303130303032303630303033303030393030303242430d0a", 0x14, 14, 2)]
        [InlineData("3a30313134304330353036304446453030323030353036333343443030343035450d0a", 0x14, 12, 2)]
        [InlineData("3a30313134313830353036303030303030303031313036303030303030303030303030303030303030303030303030303030303030303042310d0a", 0x14, 24, 2)]
        public void Ascii_Decode_FileRecordGoldenFrame_Succeeds(string aduHex, int functionCode, long byteCount, int itemCount)
        {
            ProtocolResponse response = _ascii.Decode(Hex(aduHex));

            Assert.True(response.IsSuccess, $"ASCII 金帧解码失败: {aduHex} (ErrorCode={response.ErrorCode})");
            Assert.Equal((byte)functionCode, (byte)Long(response.Extensions!["functionFlag"]));
            Assert.Equal(byteCount, Long(response.Extensions!["byteCount"]));
            Assert.Equal(itemCount, ((List<object>)response.Extensions!["items"]).Count);
        }

        // 编码面：类型化 items（List<Dictionary>）定长断言，不依赖回显
        // 修复前 FC20 → byteCount 0x02（元素个数），FC21 → byteCount 0x01

        [Fact]
        public void Rtu_Encode_Fc20Request_TypedItems_MatchesSpecGoldenAdu()
        {
            Assert.Equal(Hex("01140e0600040001000206000300090002f4fd"), _rtu.Encode(Fc20Request()));
        }

        [Fact]
        public void Ascii_Encode_Fc20Request_TypedItems_MatchesSpecGoldenFrame()
        {
            Assert.Equal(
                Hex("3a3031313430453036303030343030303130303032303630303033303030393030303242430d0a"),
                _ascii.Encode(Fc20Request()));
        }

        [Fact]
        public void Rtu_Encode_Fc21Request_TypedItems_MatchesSpecGoldenAdu()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x15,
                Extensions = new Dictionary<string, object>
                {
                    ["items"] = new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["referenceType"] = 6L,
                            ["fileNumber"] = 4L,
                            ["recordNumber"] = 7L,
                            ["recordData"] = new byte[] { 0x06, 0xAF, 0x04, 0xBE, 0x10, 0x0D }
                        }
                    }
                }
            };

            Assert.Equal(Hex("01150d0600040007000306af04be100dd60b"), _rtu.Encode(request));
        }

        // 对照：COUNT 型隐式字段不得回归（FC03 响应 / FC43 响应）

        [Theory]
        [InlineData("010304002a000b9a3c")]
        [InlineData("012b0e01010000030016436f6d70616e79206964656e74696669636174696f6e010f50726f6475637420636f6465205858020556322e3131fc21")]
        public void Rtu_Decode_CountBasedImplicitControls_StillSucceed(string aduHex)
        {
            ProtocolResponse response = _rtu.Decode(Hex(aduHex));

            Assert.True(response.IsSuccess, $"对照帧解码失败: {aduHex} (ErrorCode={response.ErrorCode})");
        }

        [Theory]
        [InlineData("3a303130333034303032413030304243330d0a")]
        public void Ascii_Decode_CountBasedImplicitControl_StillSucceeds(string aduHex)
        {
            ProtocolResponse response = _ascii.Decode(Hex(aduHex));

            Assert.True(response.IsSuccess, $"对照帧解码失败: {aduHex} (ErrorCode={response.ErrorCode})");
        }

        [Fact]
        public void Rtu_Decode_Fc03Response_NoRegression()
        {
            ProtocolResponse response = _rtu.Decode(Hex("010304002a000b9a3c"));

            Assert.True(response.IsSuccess);
            Assert.Equal(4L, Long(response.Extensions!["byteCount"]));
        }

        private static ProtocolRequest Fc20Request() => new()
        {
            SlaveAddress = 1,
            FunctionCode = 0x14,
            Extensions = new Dictionary<string, object>
            {
                ["items"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["referenceType"] = 6L, ["fileNumber"] = 4L, ["recordNumber"] = 1L, ["recordLength"] = 2L
                    },
                    new Dictionary<string, object>
                    {
                        ["referenceType"] = 6L, ["fileNumber"] = 3L, ["recordNumber"] = 9L, ["recordLength"] = 2L
                    }
                }
            }
        };

        /// <summary>
        ///     ASCII ADU（<c>':' + hex + CR LF</c>）→ 引擎吃的二进制 ADU 的 hex 串。
        ///     语义等同 <c>ModbusAsciiMSpecCodec.Decode</c> 的文本壳剥离，这里只取二进制 ADU。
        /// </summary>
        private static string BinaryAduHex(string asciiAduHex)
        {
            string text = System.Text.Encoding.ASCII.GetString(Hex(asciiAduHex));
            Assert.StartsWith(":", text);
            Assert.EndsWith("\r\n", text);
            return text[1..^2];
        }
    }
}
