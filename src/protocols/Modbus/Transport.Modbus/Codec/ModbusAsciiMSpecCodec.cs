using System;
using System.Collections.Generic;
using Transport;
using Transport.Modbus.Configuration;
using Transport.MSpec.Runtime;

// Stage 2+.1: Modbus ASCII codec — engine-driven ADU + thin hex transport layer.
// Mirrors PLC4X's ModbusAsciiMessageCodec: the ':' + hex + CRLF framing is validated
// and hex-decoded by the codec, then the binary ADU (address + pdu + LRC) is
// encoded/decoded by the MSpec runtime against the ModbusADU discriminated type.

#nullable enable

namespace Transport.Modbus.Codec
{
    /// <summary>
    ///     Modbus ASCII codec：把 ':' + hex + CRLF 的成帧与 LRC 校验放在编解码层。
    /// </summary>
    public class ModbusAsciiMSpecCodec : ModbusRtuMSpecCodec
    {
        public ModbusAsciiMSpecCodec()
            : base("ModbusAscii")
        {
        }

        protected override string DriverTypeValue => "MODBUS_ASCII";
        protected override string AduCaseName => "ModbusAsciiADU";

        /// <summary>ASCII 形态（':' + hex + LRC + CRLF）只承载 <see cref="ModbusConnectionType.Ascii" />。</summary>
        /// <param name="connectionType">设备配置声明的连接类型</param>
        /// <returns>仅 Ascii 返回 true</returns>
        public override bool SupportsConnectionType(ModbusConnectionType connectionType) =>
            connectionType == ModbusConnectionType.Ascii;

        protected override int MinFrameSize => 9;

        public override byte[] Encode(ProtocolRequest request)
        {
            // Engine produces the binary ADU: address + pdu + lrc
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = AduCaseName,
                ["address"] = request.SlaveAddress,
                ["pdu"] = ModbusPduHelper.BuildPduValues(request, false)
            };

            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = DriverTypeValue,
                ["response"] = false
            };
            byte[] binaryAdu = EncodeCompiled(values, parameters);
            return HexEncode(binaryAdu);
        }

        public override ProtocolResponse Decode(byte[] data)
        {
            if (data.Length < 9)
                return ModbusPduHelper.CreateError(1);

            if (data[0] != (byte)':')
                return ModbusPduHelper.CreateError(2);

            if (data[data.Length - 2] != 0x0D || data[data.Length - 1] != 0x0A)
                return ModbusPduHelper.CreateError(2);

            byte[]? binaryAdu = HexDecode(data);
            if (binaryAdu is null)
                return ModbusPduHelper.CreateError(2);

            return DecodeAduWithDirectionFallback(binaryAdu);
        }

        /// <summary>
        ///     语料帧长探针类型：<c>modbus.mspec</c> 的 <c>ModbusAsciiFraming</c>。
        /// </summary>
        /// <remarks>
        ///     ASCII 是**文本协议**（`:` + hex + CR LF），帧长规则与 RTU 的二进制功能码表无关：
        ///     语料侧 `[const byte startMark 0x3A]` + `[array byte body terminated STATIC_CALL("modbusAsciiFrameEnd", readBuffer)]`
        ///     + `[virtual uint 16 totalFrameLength 'curPos + 2']` —— 帧长 = 起始 ':' 到 CR LF **之后**的偏移
        ///     （含分隔符），否则下一轮会把 CR LF 当新帧头。
        ///     <para>
        ///         终止谓词要求 CR **和** LF 都到齐（peek-only，不消费）：只有 CR 时数组继续吃字节直到
        ///         缓冲耗尽 ⇒ BufferUnderrun ⇒ NeedMoreData，与现役手写扫描的「分隔符跨界必须等」同语义。
        ///     </para>
        ///     <para>
        ///         LRC 不在此校验：真实校验在 Decode → HexDecode → mspec checksum 字段
        ///         （asciiLrcCheck STATIC_CALL），与上游 "parseMessage validates checksum" 同构。
        ///     </para>
        /// </remarks>
        protected override string? FrameLengthTypeName => "ModbusAsciiFraming";

        /// <summary>
        ///     ASCII 包装：`:` + hex(addr + PDU + LRC) + CR LF（LRC = addr+PDU 各字节和的二补数）。
        /// </summary>
        public override byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
        {
            ModbusRawFrame.ValidatePdu(pdu);

            byte[] binaryAdu = new byte[pdu.Length + 2];
            binaryAdu[0] = slaveAddress;
            pdu.CopyTo(binaryAdu.AsSpan(1));

            byte sum = 0;
            for (int i = 0; i < binaryAdu.Length - 1; i++)
            {
                sum += binaryAdu[i];
            }

            binaryAdu[^1] = (byte)(-(sbyte)sum);
            return HexEncode(binaryAdu);
        }

        /// <summary>
        ///     ASCII 剥壳：校验 `:` / CR LF 包装、从站地址与 LRC，返回响应 PDU。
        /// </summary>
        public override ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
        {
            if (responseFrame.Length < 9)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus ASCII response frame is {responseFrame.Length} bytes, minimum is 9");
            }

            byte[] frame = responseFrame.ToArray();
            if (frame[0] != (byte)':')
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus ASCII frame must start with ':' (0x3A), got 0x{frame[0]:X2}");
            }

            if (frame[^2] != 0x0D || frame[^1] != 0x0A)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus ASCII frame must end with CR LF, got 0x{frame[^2]:X2}{frame[^1]:X2}");
            }

            byte[] binaryAdu = HexDecode(frame)
                ?? throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus ASCII frame carries non-hex characters: {Convert.ToHexString(frame)}");

            if (binaryAdu.Length < 3)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus ASCII frame decodes to {binaryAdu.Length} bytes, minimum is 3");
            }

            if (requestFrame.Length >= 2)
            {
                // ASCII 请求帧首字节是 ':'，从站地址在 hex 解码后的第 1 字节
                byte[]? requestAdu = HexDecode(requestFrame.ToArray());
                if (requestAdu is { Length: > 0 } && binaryAdu[0] != requestAdu[0])
                {
                    throw new TransportException(ErrorCode.InvalidFrame,
                        $"Modbus ASCII slave address mismatch: response 0x{binaryAdu[0]:X2}, request 0x{requestAdu[0]:X2}");
                }
            }

            byte sum = 0;
            for (int i = 0; i < binaryAdu.Length - 1; i++)
            {
                sum += binaryAdu[i];
            }

            byte expected = (byte)(-(sbyte)sum);
            if (binaryAdu[^1] != expected)
            {
                throw new TransportException(ErrorCode.ChecksumMismatch,
                    $"Modbus ASCII LRC mismatch: frame declares 0x{binaryAdu[^1]:X2}, computed 0x{expected:X2}");
            }

            return new ModbusRawResponse(frame, binaryAdu.AsSpan(1, binaryAdu.Length - 2).ToArray());
        }

        private static byte[] HexEncode(byte[] frame)
        {
            // 唯一实现在 ModbusAsciiHexFraming —— 服务端 ModbusAsciiServer 共用同一份。
            return ModbusAsciiHexFraming.Encode(frame);
        }

        private static byte[]? HexDecode(byte[] data)
        {
            return ModbusAsciiHexFraming.TryDecode(data, out byte[]? binaryAdu) ? binaryAdu : null;
        }
    }
}
