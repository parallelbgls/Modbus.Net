using System;
using System.Collections.Generic;
using Transport.MSpec.Compiled;

namespace Transport.Modbus.Codec
{
    /// <summary>
    ///     Modbus 家族的**编译式通道**入口 —— 客户端 codec 与服务端 PDU 处理器共用这一处分发，
    ///     取代此前直调运行期引擎（<c>历史引擎.Decode/Encode</c>）的调用面。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         通道事实：<c>modbus.mspec</c> 由 <c>Transport.MSpec.CodeGen</c> 编译成
    ///         <c>ModbusCompiledCodec</c>（根 <see cref="AduRootTypeName" />），进程启动时经
    ///         <c>[ModuleInitializer]</c> 自注册进 <see cref="MSpecCompiledCodecs" />。注册键 = 根类型名。
    ///     </para>
    ///     <para>
    ///         🔴 **不回落引擎**：未注册 / 参数组合不受覆盖即显式抛。纪律是「编译式算一半
    ///         再重跑引擎会把两套语义的差异藏起来」，服务端在缺通道时必须 fail-fast 而不是静默降级。
    ///     </para>
    ///     <para>
    ///         校验和处理器（RTU CRC / ASCII LRC）需要把 PDU 序列化成字节，走生成代码的
    ///         <c>EncodeType</c> 通道 —— 构造顺序要求先把 descriptor 取到再绑定，故处理器是惰性的。
    ///     </para>
    /// </remarks>
    internal static class ModbusCompiledChannel
    {
        /// <summary>语料根类型名（<c>modbus.mspec</c> 的 ADU 判别类型，注册键同此）。</summary>
        internal const string AduRootTypeName = "ModbusADU";

        /// <summary>PDU 层语料类型名（ADU 的嵌套判别类型）。</summary>
        internal const string PduTypeName = "ModbusPDU";

        /// <summary>TCP 外壳的 case 名（服务端「只有 PDU」的入口要把帧包成这种外壳）。</summary>
        internal const string TcpAduCaseName = "ModbusTcpADU";

        private static readonly Lazy<MSpecCompiledCodecDescriptor> _codec = new(ResolveCodec);
        private static readonly Lazy<Func<string, object?[], object?>> _staticCallHandler = new(CreateStaticCallHandler);

        /// <summary>本家族的编译式 codec 描述（未注册即抛）。</summary>
        internal static MSpecCompiledCodecDescriptor Codec => _codec.Value;

        /// <summary>语料 <c>STATIC_CALL</c> 处理器（校验和），已绑定生成代码的 <c>EncodeType</c> 通道。</summary>
        internal static Func<string, object?[], object?> StaticCallHandler => _staticCallHandler.Value;

        /// <summary>解一条完整请求 ADU（<c>response=false</c> 方向）。</summary>
        /// <param name="frame">完整 ADU 帧字节（TCP=MBAP+PDU；RTU/ASCII=address+PDU+checksum）。</param>
        /// <param name="driverType">语料判别值 <c>MODBUS_TCP</c> / <c>MODBUS_RTU</c> / <c>MODBUS_ASCII</c>。</param>
        internal static Dictionary<string, object?> DecodeAdu(byte[] frame, string driverType) =>
            Codec.Decode(frame, Parameters(driverType, false), StaticCallHandler)
            ?? throw new NotSupportedException(
                "the compiled modbus codec does not cover ADU decoding for driverType '" + driverType + "'");

        /// <summary>编一条响应 ADU（<c>response=true</c> 方向）。</summary>
        /// <param name="values">ADU 值树（<c>_type</c> + 传输层字段 + <c>pdu</c>）。</param>
        /// <param name="driverType">语料判别值（与请求同一驱动器，响应帧的外壳形状由它决定）。</param>
        internal static byte[] EncodeAdu(Dictionary<string, object> values, string driverType) =>
            Codec.Encode(values, Parameters(driverType, true), StaticCallHandler)
            ?? throw new NotSupportedException(
                "the compiled modbus codec does not cover ADU encoding for driverType '" + driverType + "'");

        /// <summary>
        ///     编一条**请求** ADU（<c>response=false</c> 方向）。
        /// </summary>
        /// <remarks>
        ///     仅服务端「只有 PDU、没有外壳」的入口用（<c>ModbusPduHandler.HandlePdu</c>）：它需要一帧完整 ADU
        ///     才能走声明面（应答模板要回显外壳字段）。外壳字节由语料产出，调用方不拼字节。
        /// </remarks>
        /// <param name="values">ADU 值树（<c>_type</c> + 传输层字段 + <c>pdu</c>）。</param>
        /// <param name="driverType">语料判别值（与随后要解的方向同一驱动器）。</param>
        internal static byte[] EncodeRequestAdu(Dictionary<string, object> values, string driverType) =>
            Codec.Encode(values, Parameters(driverType, false), StaticCallHandler)
            ?? throw new NotSupportedException(
                "the compiled modbus codec does not cover ADU request encoding for driverType '" + driverType + "'");

        /// <summary>解一条**响应** ADU（<c>response=true</c> 方向；服务端只读应答里的异常码等字段）。</summary>
        /// <param name="frame">完整响应 ADU 帧字节。</param>
        /// <param name="driverType">语料判别值。</param>
        internal static Dictionary<string, object?> DecodeResponseAdu(byte[] frame, string driverType) =>
            Codec.Decode(frame, Parameters(driverType, true), StaticCallHandler)
            ?? throw new NotSupportedException(
                "the compiled modbus codec does not cover ADU response decoding for driverType '" + driverType + "'");
        /// <summary>解一段请求 PDU（<c>response=false</c> 方向；ADU 层已解出嵌套字典时不必再走这里）。</summary>
        /// <param name="pdu">PDU 字节（首字节为功能码）。</param>
        internal static Dictionary<string, object?> DecodePdu(byte[] pdu) =>
            Codec.DecodeType(PduTypeName, pdu, Parameters(null, false), StaticCallHandler)
            ?? throw new NotSupportedException("the compiled modbus codec does not cover PDU decoding");

        /// <summary>编一段响应 PDU（<c>response=true</c> 方向）。</summary>
        /// <param name="values">PDU 值树（<c>_type</c> 必填，由调用方归一化）。</param>
        internal static byte[] EncodePdu(Dictionary<string, object> values) =>
            Codec.EncodeType(PduTypeName, values, Parameters(null, true), StaticCallHandler)
            ?? throw new NotSupportedException("the compiled modbus codec does not cover PDU encoding");

        /// <summary>方向 + 驱动器判别参数（服务端两条方向固定：请求 false / 响应 true）。</summary>
        private static Dictionary<string, object> Parameters(string? driverType, bool response)
        {
            Dictionary<string, object> parameters = new()
            {
                ["response"] = response
            };

            if (driverType is not null)
            {
                parameters["driverType"] = driverType;
            }

            return parameters;
        }

        private static MSpecCompiledCodecDescriptor ResolveCodec()
        {
            if (MSpecCompiledCodecs.TryGetCodec(AduRootTypeName, out MSpecCompiledCodecDescriptor codec))
            {
                return codec;
            }

            throw new NotSupportedException(
                "the compiled modbus codec ('" + AduRootTypeName + "') is not registered: "
                + "this project must reference Transport.MSpec.CodeGen as an analyzer with the "
                + "MSpecCompiledCodec property set (falling back to the runtime engine is not an option)");
        }

        private static Func<string, object?[], object?> CreateStaticCallHandler()
        {
            Func<string, object?[], object?> handler = ModbusStaticHelper.CreateHandler(out Action<MSpecCompiledTypeEncoder?> bindEncoder);
            // 校验和要把 PDU 序列化成字节：绑定生成代码的类型编码通道（不是引擎）。
            bindEncoder(Codec.EncodeType);
            return handler;
        }
    }
}
