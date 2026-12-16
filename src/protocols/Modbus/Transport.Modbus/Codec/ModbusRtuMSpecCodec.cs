using System;
using System.Collections.Generic;
using Transport;
using Transport.Modbus.Configuration;
using Transport.MSpec;
using Transport.MSpec.Compiled;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;

// Stage 2+.1: Modbus RTU codec — fully engine-driven.
// The complete ADU (address + PDU + CRC) is encoded/decoded by the MSpec runtime
// against the ModbusADU discriminated type, mirroring PLC4X's generated
// ModbusRtuADU parse/serialize path (CRC validated via the mspec checksum field).

#nullable enable

namespace Transport.Modbus.Codec
{
    /// <summary>
    ///     Modbus RTU codec：ADU = 从站地址 + PDU + CRC，CRC 由语料 checksum 字段现算。
    /// </summary>
    public class ModbusRtuMSpecCodec : MSpecProtocolCodec, IModbusRawFrameCodec
    {
        protected ModbusRtuMSpecCodec(string protocolName)
            : base(
                new MSpecParser().Parse(MSpecResources.ModbusMspec),
                "ModbusADU",
                protocolName,
                ModbusStaticHelper.CreateHandler(out Action<MSpecCompiledTypeEncoder?>? bindEncoder),
                ModbusStaticHelper.CreatePredicateHandler())
        {
            // 4c 收口：Modbus 家族的校验和（CRC/LRC）改由生成代码的 EncodeType 通道序列化 PDU，
            // 本家族从此**不物化运行期引擎**（构造函数里不再有 wireEngine(Engine) 这一句）。
            bindEncoder(CompiledCodec?.EncodeType);
        }

        /// <summary>
        ///     编译式成帧通道的终止谓词（ASCII CR LF / RTU FC2B 对象表）—— 与运行期谓词同语义的
        ///     span 版，供生成代码的成帧探针零分配调用。
        /// </summary>
        protected override MSpecCompiledTerminator? CompiledTerminator => ModbusStaticHelper.CreateCompiledTerminator();

        public ModbusRtuMSpecCodec()
            : this("ModbusRtu")
        {
        }

        /// <summary>DriverType discriminator value for this transport variant.</summary>
        protected virtual string DriverTypeValue => "MODBUS_RTU";

        /// <summary>ModbusADU typeSwitch case name for this transport variant.</summary>
        protected virtual string AduCaseName => "ModbusRtuADU";

        protected override int MinFrameSize => 4;

        public override byte[] Encode(ProtocolRequest request)
        {
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = AduCaseName,
                ["pdu"] = ModbusPduHelper.BuildPduValues(request, false)
            };
            PopulateAduValues(request, values);

            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = DriverTypeValue,
                ["response"] = false
            };
            return EncodeCompiled(values, parameters);
        }

        /// <summary>
        /// Decode a binary Modbus ADU. The generic <c>Decode</c> contract does not carry
        /// direction information (PLC4X connection layers know it; this codec does not),
        /// so direction is disambiguated via the checksum field: the response direction is
        /// tried first, and on a checksum mismatch the request direction is retried.
        /// Error PDUs (function code ≥ 0x80) have identical wire shape in both directions.
        /// </summary>
        protected ProtocolResponse DecodeAduWithDirectionFallback(byte[] data)
        {
            try
            {
                return DecodeAduOneDirection(data, response: true);
            }
            catch (MSpecChecksumException)
            {
                // Response direction rejected by the checksum field. Retry as a request
                // frame; any failure of the second direction (checksum mismatch or buffer
                // underflow from a request shape needing more bytes than available) means
                // the frame is invalid.
                try
                {
                    return DecodeAduOneDirection(data, response: false);
                }
                catch
                {
                    return ModbusPduHelper.CreateError(2);
                }
            }
            catch (Exception ex)
            {
                return new ProtocolResponse { IsSuccess = false, ErrorCode = (byte)ErrorCode.UnknownError, Extensions = new Dictionary<string, object> { ["error"] = ex.Message } };
            }
        }

        private ProtocolResponse DecodeAduOneDirection(byte[] data, bool response)
        {
            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = DriverTypeValue,
                ["response"] = response
            };
            Dictionary<string, object?> result = DecodeCompiled(data, parameters);
            return DecodeAduResult(result);
        }

        public override ProtocolResponse Decode(byte[] data)
        {
            if (data.Length < MinFrameSize)
                return ModbusPduHelper.CreateError(1);

            return DecodeAduWithDirectionFallback(data);
        }

        /// <summary>
        ///     语料帧长探针类型：<c>modbus.mspec</c> 的 <c>ModbusRtuFraming</c>。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         帧长规则**全部在语料**：功能码表（异常 5 / 读类 5+byteCount / 回显 8 /
        ///         0x07 5 / 0x08·0x0B 8 / 0x0C 5+byteCount / 0x16 10 / 0x18 6+uint16 / 0x2B 对象表扫描）、
        ///         未知功能码兜底 case、FC2B 的 ADU 上界判定全部由 <c>ModbusRtuFraming</c> 表达。
        ///     </para>
        ///     <para>
        ///         迁移前的三层手写与该语料 typeSwitch **逐条 case 对应**，行为等价由
        ///         <c>ModbusRtuAsciiFramingTests</c> + <c>ModbusRtuFramingGapTests</c> 锁定：
        ///         上游 <c>ModbusRtuMessageCodec.calculateTotalMessageSize</c> L84-101 的
        ///         exception/reads/write-echo 三分表，加上本仓按 V1.1b3 响应几何补齐的 8 个功能码
        ///         （0x07/0x08/0x0B/0x0C/0x11/0x16/0x18/0x2B）——它们缺表时在长度驱动路径上会被判失步，
        ///         即使 Device 层能发出请求也永远收不到响应。
        ///     </para>
        ///     <para>
        ///         CRC 不在成帧阶段校验：真实校验在 Decode → Engine → mspec checksum 字段
        ///         （rtuCrcCheck STATIC_CALL），与上游 "parseMessage validates CRC" 同构。
        ///     </para>
        /// </remarks>
        protected override string? FrameLengthTypeName => "ModbusRtuFraming";

        /// <summary>
        ///     RTU 包装：addr + pdu + CRC16/MODBUS（低字节先发）。
        /// </summary>
        public virtual byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
        {
            ModbusRawFrame.ValidatePdu(pdu);

            byte[] frame = new byte[pdu.Length + 3];
            frame[0] = slaveAddress;
            pdu.CopyTo(frame.AsSpan(1));
            ushort crc = Crc16Helper.Calculate(frame, 0, pdu.Length + 1);
            frame[^2] = (byte)(crc & 0xFF);
            frame[^1] = (byte)(crc >> 8);
            return frame;
        }

        /// <summary>
        ///     RTU 剥壳：校验从站地址与 CRC16，返回响应 PDU（不经引擎解码）。
        /// </summary>
        public virtual ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
        {
            if (responseFrame.Length < 4)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus RTU response frame is {responseFrame.Length} bytes, minimum is 4");
            }

            if (responseFrame.Length > ModbusRawFrame.MaxAduSize)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus RTU response frame is {responseFrame.Length} bytes, maximum is {ModbusRawFrame.MaxAduSize}");
            }

            byte[] frame = responseFrame.ToArray();

            if (requestFrame.Length >= 1 && frame[0] != requestFrame[0])
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus RTU slave address mismatch: response 0x{frame[0]:X2}, request 0x{requestFrame[0]:X2}");
            }

            ushort crc = Crc16Helper.Calculate(frame, 0, frame.Length - 2);
            if (frame[^2] != (byte)(crc & 0xFF) || frame[^1] != (byte)(crc >> 8))
            {
                throw new TransportException(ErrorCode.ChecksumMismatch,
                    $"Modbus RTU CRC mismatch: frame declares 0x{frame[^1]:X2}{frame[^2]:X2}, computed 0x{crc:X4} over {Convert.ToHexString(frame, 0, frame.Length - 2)}");
            }

            return new ModbusRawResponse(frame, frame.AsSpan(1, frame.Length - 3).ToArray());
        }

        /// <summary>
        ///     codec 形态可承载的连接类型判定 ——「类型即形态」：与 HSL 侧
        ///     <c>ModbusRtu</c> / <c>ModbusTcpNet</c> / <c>ModbusAscii</c> 各自只发自己帧型同构。
        /// </summary>
        /// <remarks>
        ///     本类（RTU 形态：从站地址 + PDU + CRC）只接受 <see cref="ModbusConnectionType.Rtu" />；
        ///     <see cref="ModbusTcpMSpecCodec" /> 覆写为 Tcp/Udp（UDP 与 TCP 同走 MBAP），
        ///     <see cref="ModbusAsciiMSpecCodec" /> 覆写为 Ascii。
        ///     DI 设备创建入口据此 fail-fast，杜绝「串口上发 MBAP 帧」这类静默错帧型。
        /// </remarks>
        /// <param name="connectionType">设备配置声明的连接类型</param>
        /// <returns>该 codec 能否承载此连接类型</returns>
        public virtual bool SupportsConnectionType(ModbusConnectionType connectionType) =>
            connectionType == ModbusConnectionType.Rtu;

        /// <summary>Populate transport-variant ADU-level fields (address / unitIdentifier / ...).</summary>
        protected virtual void PopulateAduValues(ProtocolRequest request, Dictionary<string, object> values)
        {
            values["address"] = request.SlaveAddress;
        }

        /// <summary>Extract the decoded PDU dictionary from an ADU decode result and build the response.</summary>
        /// <remarks>
        ///     4c 收口：不再把引擎传进响应构造（错误码解析走 <see cref="ModbusPduHelper.ResolveErrorCode(string)" />
        ///     的静态表，该表与语料 <c>ModbusErrorCode</c> 逐成员相等由
        ///     <c>ModbusPduHelperLockTests</c> 锁定）—— 解码路径上因此不再需要引擎实例。
        /// </remarks>
        protected ProtocolResponse DecodeAduResult(Dictionary<string, object?> result)
        {
            if (result.TryGetValue("pdu", out object? pduObj) && pduObj is Dictionary<string, object?> pdu)
            {
                return ModbusPduHelper.BuildPduResponseFromDict(pdu);
            }
            return ModbusPduHelper.CreateError(1);
        }
    }
}
