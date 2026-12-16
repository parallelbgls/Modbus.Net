using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using Transport;
using Transport.Modbus.Configuration;
using Transport.MSpec.Runtime;

// Stage 2+.1: Modbus TCP codec — fully engine-driven.
// The complete MBAP header + PDU is encoded/decoded by the MSpec runtime against
// the ModbusADU discriminated type (transactionIdentifier / protocolIdentifier const /
// implicit length / unitIdentifier / pdu), mirroring PLC4X's generated ModbusTcpADU.

#nullable enable

namespace Transport.Modbus.Codec
{
    /// <summary>
    ///     Modbus TCP codec：MBAP 头 + PDU，由编译式通道按 ModbusADU 判别类型编解码。
    /// </summary>
    public class ModbusTcpMSpecCodec : ModbusRtuMSpecCodec
    {
        private int _transactionId;

        public ModbusTcpMSpecCodec()
            : base("ModbusTcp")
        {
        }

        protected override string DriverTypeValue => "MODBUS_TCP";
        protected override string AduCaseName => "ModbusTcpADU";

        /// <summary>
        ///     MBAP 形态同时承载 TCP 与 UDP（UDP 数据报同样以 MBAP 头定帧，审计裁定这不是缺陷）。
        /// </summary>
        /// <param name="connectionType">设备配置声明的连接类型</param>
        /// <returns>Tcp / Udp 返回 true，其余 false</returns>
        public override bool SupportsConnectionType(ModbusConnectionType connectionType) =>
            connectionType is ModbusConnectionType.Tcp or ModbusConnectionType.Udp;

        protected override int MinFrameSize => 7;

        // ---- 成帧：语料帧长 ----
        // 上游双重印证（现状由 modbus.mspec 的 ModbusTcpFraming 表达）：
        //   ModbusTcpMessageCodec.getMinimumHeaderSize() = MODBUS_TCP_HEADER_SIZE = 6
        //   calculateTotalMessageSize() = 6 + length，length = MBAP header[4..5] BE
        //   ModbusPlcDiscoverer.MODBUS_TCP_MAX_ADU_SIZE = 260（PDU ≤ 253）
        // 判定帧长只需 6 字节 MBAP 头（比最小完整帧 7 少 1：unitId 之后才有意义），
        // 故 MinimumHeaderSize 仍是 6 —— 接收循环的"帧头补足"门槛，与帧长规则无关。
        public override int MinimumHeaderSize => 6;

        /// <summary>
        ///     语料帧长探针类型：<c>modbus.mspec</c> 的 <c>ModbusTcpFraming</c>。
        /// </summary>
        /// <remarks>
        ///     MBAP 总长 = length + 6，上界 260 / 下界 7，协议号必须为 0 —— 全部在语料里
        ///     （`(length + 6) >= 7 &amp;&amp; (length + 6) &lt;= 260 ? length + 6 : 0` + `[const protocolIdentifier 0x0000]`）。
        ///     迁移前这四条是 C# 侧的声明式帧长钩子（长度字段偏移 / 调整量 / 总长上下界），
        ///     已整组删除 —— 帧长规则现在只有语料一处事实源。
        ///     <para>
        ///         本类继承 <c>ModbusRtuMSpecCodec</c>，但**不再需要**覆写 <c>GetFrameLength</c>
        ///         去断开继承链错位：那套错位源于 RTU 把手写功能码表写进虚方法；现在两个变体
        ///         都只是各自声明一个语料类型名，基类的语料帧长通道按实例类型分派，天然正确。
        ///     </para>
        /// </remarks>
        protected override string? FrameLengthTypeName => "ModbusTcpFraming";

        public override byte[] Encode(ProtocolRequest request)
        {
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = AduCaseName,
                ["transactionIdentifier"] = (ushort)Interlocked.Increment(ref _transactionId),
                ["unitIdentifier"] = request.SlaveAddress,
                ["pdu"] = ModbusPduHelper.BuildPduValues(request, false)
            };

            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = DriverTypeValue,
                ["response"] = false
            };
            // 编译式通道只有一条路径：ModbusTcpADU 由生成代码编码，没有回退开关。
            return EncodeCompiled(values, parameters);
        }

        public override ProtocolResponse Decode(byte[] data)
        {
            if (data.Length < 9)
                return ModbusPduHelper.CreateError(1);

            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["driverType"] = DriverTypeValue,
                ["response"] = true
            };

            try
            {
                Dictionary<string, object?> result = DecodeCompiled(data, parameters);
                return DecodeAduResult(result);
            }
            catch (Exception ex)
            {
                return new ProtocolResponse { IsSuccess = false, ErrorCode = (byte)ErrorCode.UnknownError, Extensions = new Dictionary<string, object> { ["error"] = ex.Message } };
            }
        }

        /// <summary>
        ///     TCP 包装：MBAP 头（事务号 / 协议号 0 / 长度 = PDU+1 / unitId）+ PDU，无校验字段。
        ///     事务号与类型化 <see cref="Encode" /> 共用同一计数器，保证两条路径的配对号单调不重号。
        /// </summary>
        public override byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress)
        {
            ModbusRawFrame.ValidatePdu(pdu);

            ushort transactionId = (ushort)Interlocked.Increment(ref _transactionId);
            byte[] frame = new byte[pdu.Length + 7];
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0), transactionId);
            frame[2] = 0x00; // protocolIdentifier = 0（Modbus）
            frame[3] = 0x00;
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(pdu.Length + 1));
            frame[6] = slaveAddress;
            pdu.CopyTo(frame.AsSpan(7));
            return frame;
        }

        /// <summary>
        ///     TCP 剥壳：校验 MBAP 协议号 / 长度字段 / 事务号与 unitId 配对，返回响应 PDU。
        /// </summary>
        public override ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame)
        {
            if (responseFrame.Length < 9)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus TCP response frame is {responseFrame.Length} bytes, minimum is 9");
            }

            if (responseFrame[2] != 0x00 || responseFrame[3] != 0x00)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus TCP protocol identifier must be 0x0000, got 0x{responseFrame[2]:X2}{responseFrame[3]:X2}");
            }

            int declaredLength = (responseFrame[4] << 8) | responseFrame[5];
            if (declaredLength != responseFrame.Length - 6)
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus TCP MBAP length field is {declaredLength}, frame carries {responseFrame.Length - 6}");
            }

            if (requestFrame.Length >= 2)
            {
                int requestTransactionId = (requestFrame[0] << 8) | requestFrame[1];
                int responseTransactionId = (responseFrame[0] << 8) | responseFrame[1];
                if (requestTransactionId != responseTransactionId)
                {
                    throw new TransportException(ErrorCode.InvalidFrame,
                        $"Modbus TCP transaction identifier mismatch: response 0x{responseTransactionId:X4}, request 0x{requestTransactionId:X4}");
                }
            }

            if (requestFrame.Length >= 7 && responseFrame[6] != requestFrame[6])
            {
                throw new TransportException(ErrorCode.InvalidFrame,
                    $"Modbus TCP unit identifier mismatch: response 0x{responseFrame[6]:X2}, request 0x{requestFrame[6]:X2}");
            }

            return new ModbusRawResponse(responseFrame.ToArray(), responseFrame.Slice(7).ToArray());
        }
    }
}
