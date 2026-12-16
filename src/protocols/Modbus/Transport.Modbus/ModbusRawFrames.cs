using System;

namespace Transport.Modbus
{

    /// <summary>
    ///     任意 PDU 的框架层：把一条原始 PDU 包成完整 ADU，再从响应 ADU 里剥出 PDU。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Device 层对高频功能码提供类型化入口（读 0x01-0x04 / 写 0x05/0x06/0x0F/0x10，
    ///         另有 <c>MaskWriteRegisterAsync</c> / <c>ReadWriteMultipleRegistersAsync</c>），
    ///         其余功能码（FC07/08/0B/0C/11/12/17/20/21/24/2B 等）一律走
    ///         <see cref="ModbusDevice.TransceiveRawAsync" /> 的 raw 通道：调用方自带 PDU，
    ///         本接口只负责加/剥 TCP 的 MBAP、RTU 的 CRC16、ASCII 的 LRC 与 hex 包装。
    ///     </para>
    ///     <para>
    ///         🔴 raw 通道**不经过 MSpec 解码**，响应 PDU 原样返回。这既是对「引擎/上游语料尚未
    ///         覆盖的响应形状」（如 FC21 写文件记录响应，上游语料 recordData 缺 <c>*2</c>）
    ///         的逃生通道，也让帧校验不依赖引擎的「重编码后算校验」路径。
    ///     </para>
    /// </remarks>
    public interface IModbusRawFrameCodec
    {
        /// <summary>
        ///     把一条原始 PDU 包成完整 ADU（不含解码/编码语义）。
        /// </summary>
        /// <param name="pdu">功能码起始的 PDU 字节（1..253 字节）</param>
        /// <param name="slaveAddress">从站地址（TCP 为 unitIdentifier）</param>
        /// <returns>可直接写入传输层的完整 ADU</returns>
        /// <exception cref="TransportException"><see cref="ErrorCode.InvalidParameter" />：PDU 长度非法</exception>
        byte[] WrapPdu(ReadOnlySpan<byte> pdu, byte slaveAddress);

        /// <summary>
        ///     校验并剥出响应 ADU 里的 PDU（RTU/ASCII 校验 CRC/LRC，TCP 校验 MBAP 与事务号配对）。
        /// </summary>
        /// <param name="requestFrame">本次请求的完整 ADU（用于地址/事务号配对）</param>
        /// <param name="responseFrame">收到的完整 ADU</param>
        /// <returns>响应 PDU（含功能码字节，可能带异常位 0x80）</returns>
        /// <exception cref="TransportException">
        ///     <see cref="ErrorCode.InvalidFrame" />：帧结构不符；
        ///     <see cref="ErrorCode.ChecksumMismatch" />：CRC/LRC 失配
        /// </exception>
        ModbusRawResponse UnwrapPdu(ReadOnlySpan<byte> requestFrame, ReadOnlySpan<byte> responseFrame);
    }

    /// <summary>
    ///     raw 通道的响应：完整 ADU + 剥出的 PDU。
    /// </summary>
    public sealed class ModbusRawResponse
    {
        /// <summary>
        ///     构造 raw 响应（一般只由 codec 的 <see cref="IModbusRawFrameCodec.UnwrapPdu" /> 调用）。
        /// </summary>
        /// <param name="frame">完整响应 ADU（owned 副本）</param>
        /// <param name="pdu">响应 PDU（owned 副本，首字节为功能码）</param>
        public ModbusRawResponse(byte[] frame, byte[] pdu)
        {
            ArgumentNullException.ThrowIfNull(frame);
            ArgumentNullException.ThrowIfNull(pdu);
            if (pdu.Length == 0)
            {
                throw new ArgumentException("response PDU must contain at least the function code", nameof(pdu));
            }

            Frame = frame;
            Pdu = pdu;
            IsException = (pdu[0] & 0x80) != 0;
            FunctionCode = (byte)(pdu[0] & 0x7F);
            ExceptionCode = IsException && pdu.Length > 1 ? pdu[1] : (byte)0;
        }

        /// <summary>完整响应 ADU（线上原样字节）。</summary>
        public byte[] Frame { get; }

        /// <summary>响应 PDU（首字节为功能码，异常响应带 0x80 位）。</summary>
        public byte[] Pdu { get; }

        /// <summary>去掉异常位后的功能码。</summary>
        public byte FunctionCode { get; }

        /// <summary>是否为 Modbus 异常响应（功能码 ≥ 0x80）。</summary>
        public bool IsException { get; }

        /// <summary>异常码（仅 <see cref="IsException" /> 为 true 时有效，否则为 0）。</summary>
        public byte ExceptionCode { get; }
    }

    /// <summary>
    ///     raw 帧的公共约束与校验。
    /// </summary>
    internal static class ModbusRawFrame
    {
        /// <summary>PDU 上限：ADU ≤ 256 字节且串行/TCP 头 ≥ 3 字节 ⇒ PDU ≤ 253（V1.1b3 §4.1）。</summary>
        public const int MaxPduSize = 253;

        /// <summary>ADU 上限（V1.1b3 §4.1：RTU ADU ≤ 256 字节）。</summary>
        public const int MaxAduSize = 256;

        /// <summary>校验调用方给的 PDU 长度（功能码 1 字节 + 数据 0..252）。</summary>
        public static void ValidatePdu(ReadOnlySpan<byte> pdu)
        {
            if (pdu.Length == 0)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    "raw Modbus PDU must contain at least the function code (1 byte)");
            }

            if (pdu.Length > MaxPduSize)
            {
                throw new TransportException(ErrorCode.InvalidParameter,
                    $"raw Modbus PDU is {pdu.Length} bytes, maximum is {MaxPduSize}");
            }
        }
    }
}
