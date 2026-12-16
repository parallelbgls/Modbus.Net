using System;
using System.Collections.Generic;
using System.Linq;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;

namespace Transport.Modbus.Codec
{
    /// <summary>
    /// STATIC_CALL handler for Modbus protocol checksums.
    /// Directly modelled on PLC4J's <c>org.apache.plc4x.java.modbus.readwrite.utils.StaticHelper</c>.
    /// </summary>
    /// <remarks>
    /// Byte-order note (verified against PLC4J by computing 2000 random frames):
    /// <c>StaticHelper.rtuCrcCheck</c> uses the PI-MBUS-300 table loop with the Hi/Lo
    /// register roles swapped, so it returns the CANONICAL CRC-16/MODBUS value with its
    /// two bytes swapped. That swapped value is exactly what a big-endian read of the
    /// RTU wire bytes (low byte first per the Modbus spec) yields — which is why the
    /// generated PLC4X code can read the CRC field as <c>uint 16</c> big-endian and
    /// compare it directly against <c>rtuCrcCheck(...)</c> without any extra swapping.
    /// This handler therefore byte-swaps the canonical value computed by
    /// <see cref="Crc16Helper"/> before returning it.
    /// </remarks>
    internal static class ModbusStaticHelper
    {
        /// <summary>
        /// Create a STATIC_CALL handler plus the binding action that hands it the **compiled**
        /// sub-type encoder.
        /// </summary>
        /// <remarks>
        ///     4c 收口：校验和处理器原先回调运行期引擎（<c>engine.EncodeToBytes("ModbusPDU", …)</c>）
        ///     才能把 PDU 序列化成字节 —— 那是 Modbus 家族内最后一处运行期引擎求值。现在改用生成代码
        ///     自带的 <c>EncodeType</c> 通道（<see cref="MSpecCompiledTypeEncoder" />），处理器不需要引擎。
        ///     <para>
        ///         绑定必须在 codec 构造体内完成（<c>bindEncoder(CompiledCodec?.EncodeType)</c>）：
        ///         处理器在 <c>base(...)</c> 实参里就创建了，那时 <c>this</c> 还不存在，拿不到 descriptor。
        ///         未绑定时算校验**立刻显式失败**，不回落引擎（回落会把两套语义的差异藏起来）。
        ///     </para>
        /// </remarks>
        public static Func<string, object?[], object?> CreateHandler(out Action<MSpecCompiledTypeEncoder?> bindEncoder)
        {
            MSpecCompiledTypeEncoder? encodeType = null;
            bindEncoder = (e) => encodeType = e;

            return (name, args) =>
            {
                return name switch
                {
                    "rtuCrcCheck" => ComputeRtuCrc(encodeType, args),
                    "asciiLrcCheck" => ComputeAsciiLrc(encodeType, args),
                    "modbusAsciiFrameEnd" => IsAsciiFrameEnd(args),
                    "modbusRtuDeviceIdFrameEnd" => IsRtuDeviceIdFrameEnd(args),
                    _ => throw new NotSupportedException($"STATIC_CALL '{name}' not supported")
                };
            };
        }

        /// <summary>
        ///     编译式成帧通道的终止谓词处理器（span 版，零分配）—— 与
        ///     <see cref="CreatePredicateHandler" /> 覆盖**同一套**判定语义，只是不经过
        ///     <see cref="ParseContext" />（那是运行期引擎的每帧分配对象）。
        /// </summary>
        /// <remarks>
        ///     生成代码按 <c>(name, buffer, position, typeStart, arguments)</c> 调用；<c>buffer</c> 的长度
        ///     严格等于 <c>availableBytes</c>（池化缓冲的脏尾不进判定域）。
        /// </remarks>
        public static MSpecCompiledTerminator CreateCompiledTerminator()
        {
            return (name, buffer, position, typeStart, arguments) => name switch
            {
                "modbusAsciiFrameEnd" => IsAsciiFrameEndSpan(buffer, position),
                "modbusRtuDeviceIdFrameEnd" => IsRtuDeviceIdFrameEndSpan(buffer, position, typeStart, arguments),
                _ => throw new NotSupportedException($"STATIC_CALL '{name}' has no compiled terminator")
            };
        }

        /// <summary>
        ///     布尔谓词的免装箱通道（<c>[array … terminated 'STATIC_CALL(…)']</c> 逐元素求值用）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         与 <see cref="CreateHandler" /> 覆盖**同一份**判定代码（同两个私有方法），差别只在返回值：
        ///         这条通道返回 <see cref="bool?" />，省掉通用通道 <c>object?</c> 返回值的每元素装箱
        ///         （实测 21.8 B/元素，253B 分隔符帧的轮询形状约 0.8 MB）。
        ///     </para>
        ///     <para>未覆盖的名字返回 <c>null</c> ⇒ 调用方退回通用通道（语义不变，只是装箱）。</para>
        /// </remarks>
        public static Func<string, object?[], bool?> CreatePredicateHandler()
        {
            return (name, args) => name switch
            {
                "modbusAsciiFrameEnd" => IsAsciiFrameEnd(args),
                "modbusRtuDeviceIdFrameEnd" => IsRtuDeviceIdFrameEnd(args),
                _ => null
            };
        }

        /// <summary>
        ///     ASCII 成帧终止谓词（语料 <c>ModbusAsciiFraming</c> 的 <c>terminated</c>）。
        /// </summary>
        /// <remarks>
        ///     要求 CR **和** LF 都已在缓冲里：只有 CR（LF 未到）时不算帧尾 —— 数组继续按元素吃字节，
        ///     缓冲耗尽即 <see cref="MSpecBufferUnderrunException" /> ⇒ NeedMoreData，与现役手写扫描的
        ///     「分隔符跨界必须等」同语义。peek-only：本谓词只看不消费，故 <c>curPos</c> 停在 CR 上，
        ///     语料的 <c>curPos + 2</c> 才是含 CR LF 的整帧长度。
        ///     ⚠️ 语料必须给本谓词 <c>readBuffer</c> 实参（漏了会越界，探针 P3 首轮实测）。
        /// </remarks>
        private static bool IsAsciiFrameEnd(object?[] args)
        {
            if (args.Length < 1 || args[0] is not ParseContext context)
            {
                throw new ArgumentException(
                    "STATIC_CALL 'modbusAsciiFrameEnd' requires the readBuffer argument");
            }

            ReadOnlySpan<byte> buffer = context.Buffer.Span;
            int position = context.Position;
            return position + 1 < buffer.Length
                && buffer[position] == 0x0D
                && buffer[position + 1] == 0x0A;
        }

        /// <summary>
        ///     FC2B（读设备识别）响应对象表的终止谓词（语料 <c>ModbusRtuFraming</c> 的 <c>terminated</c>）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         FC2B 响应**没有长度字段**：对象数在线上（numberOfObjects），每个对象的长度又在各自
        ///         头部（objectLength），帧长只能由「逐个头部累加」的扫描得出。语料能用
        ///         <c>[array … terminated]</c> 表达「正文走到哪里结束」，但走多远这件事本身是扫描，
        ///         故按同一先例把它收敛成**一个纯判定谓词**（帧长算术仍在语料：<c>curPos + 2</c>）。
        ///     </para>
        ///     <para>
        ///         谓词语义（peek-only，不消费）：
        ///         <list type="bullet">
        ///             <item>对象表还没走完（下一个对象头未到齐）→ false ⇒ 数组继续吃字节；</item>
        ///             <item>对象表声明长度超出 ADU 上界 → 抛解析异常 ⇒ 失步
        ///                 （自相矛盾的对象表不是本协议的响应）；</item>
        ///             <item>当前读位置恰好落在对象表末尾 → true ⇒ 数组终止。</item>
        ///         </list>
        ///     </para>
        ///     <para>
        ///         表起点固定为类型起点 + 8：addr(1) + fc(1) + meiType/readDeviceIdCode/conformityLevel/
        ///         moreFollows/nextObjectId/numberOfObjects(6)。这八个字段由语料逐个声明，本谓词只依赖
        ///         它们的**宽度**（与语料 case 的字段表一一对应）。
        ///     </para>
        /// </remarks>
        private static bool IsRtuDeviceIdFrameEnd(object?[] args)
        {
            if (args.Length < 2 || args[0] is not ParseContext context)
            {
                throw new ArgumentException(
                    "STATIC_CALL 'modbusRtuDeviceIdFrameEnd' requires (readBuffer, numberOfObjects)");
            }

            const int ObjectTableOffset = 8;
            int objectCount = (int)MSpecExpressionEvaluator.ToLong(args[1]);
            ReadOnlySpan<byte> buffer = context.Buffer.Span;
            int offset = context.CurrentTypeStart + ObjectTableOffset;

            for (int i = 0; i < objectCount; i++)
            {
                if (offset + 2 > buffer.Length)
                {
                    return false; // 下一个对象的 id/length 还没到齐
                }

                offset += 2 + buffer[offset + 1];
                if (offset + 2 > ModbusRawFrame.MaxAduSize)
                {
                    // 对象表自相矛盾（帧长越过 ADU 上界）⇒ 不是本协议的响应
                    throw new InvalidOperationException(
                        $"Modbus RTU FC2B object table declares {offset + 2} bytes, above the {ModbusRawFrame.MaxAduSize}-byte ADU cap");
                }
            }

            return context.Position == offset;
        }

        private static bool IsAsciiFrameEndSpan(ReadOnlySpan<byte> buffer, int position)
        {
            return position + 1 < buffer.Length
                && buffer[position] == 0x0D
                && buffer[position + 1] == 0x0A;
        }

        /// <summary>
        ///     FC2B 对象表终止谓词的 span 版 —— 与 <see cref="IsRtuDeviceIdFrameEnd" /> 逐条同语义
        ///     （同一个 <see cref="ModbusRawFrame.MaxAduSize" /> 上界、同样的 peek-only 判据）。
        /// </summary>
        private static bool IsRtuDeviceIdFrameEndSpan(
            ReadOnlySpan<byte> buffer,
            int position,
            int typeStart,
            ReadOnlySpan<long> arguments)
        {
            if (arguments.Length < 1)
            {
                throw new ArgumentException(
                    "STATIC_CALL 'modbusRtuDeviceIdFrameEnd' requires (readBuffer, numberOfObjects)");
            }

            const int ObjectTableOffset = 8;
            int objectCount = (int)arguments[0];
            int offset = typeStart + ObjectTableOffset;

            for (int i = 0; i < objectCount; i++)
            {
                if (offset + 2 > buffer.Length)
                {
                    return false; // 下一个对象的 id/length 还没到齐
                }

                offset += 2 + buffer[offset + 1];
                if (offset + 2 > ModbusRawFrame.MaxAduSize)
                {
                    throw new InvalidOperationException(
                        $"Modbus RTU FC2B object table declares {offset + 2} bytes, above the {ModbusRawFrame.MaxAduSize}-byte ADU cap");
                }
            }

            return position == offset;
        }

        private static ushort ComputeRtuCrc(MSpecCompiledTypeEncoder? encodeType, object?[] args)
        {
            byte address = (byte)MSpecExpressionEvaluator.ToLong(args[0]);
            byte[] raw = SerializeAddressAndPdu(encodeType, address, args[1]);
            ushort canonical = Crc16Helper.Calculate(raw, 0, raw.Length);
            // Byte-swap to match the big-endian wire read (see type remarks).
            return (ushort)((canonical >> 8) | ((canonical & 0xFF) << 8));
        }

        private static byte ComputeAsciiLrc(MSpecCompiledTypeEncoder? encodeType, object?[] args)
        {
            byte address = (byte)MSpecExpressionEvaluator.ToLong(args[0]);
            byte[] raw = SerializeAddressAndPdu(encodeType, address, args[1]);
            byte lrc = 0;
            foreach (byte b in raw) lrc += b;
            return (byte)(-(sbyte)lrc);
        }

        private static byte[] SerializeAddressAndPdu(MSpecCompiledTypeEncoder? encodeType, byte address, object? pduValue)
        {
            if (encodeType is null)
            {
                throw new InvalidOperationException(
                    "Modbus RTU/ASCII checksum requires the compiled codec's EncodeType channel, but no compiled " +
                    "codec is registered for 'ModbusADU'. The 4c收口 removed the runtime-engine fallback on purpose: " +
                    "a silent fallback would hide semantic drift between the two paths.");
            }

            Dictionary<string, object> pduDict = NormalizeToEncodeDict(pduValue);
            // Encode selection is driven by the '_type' entry in the values dictionary,
            // so the response parameter does not change the serialized shape; pass a
            // fixed value for parity with PLC4J's StaticHelper usage.
            Dictionary<string, object> pduParams = new Dictionary<string, object> { ["response"] = true };
            byte[]? pduBytes = encodeType("ModbusPDU", pduDict, pduParams, null);
            if (pduBytes is null)
            {
                throw new InvalidOperationException(
                    "the compiled codec does not cover type 'ModbusPDU' for this parameter combination");
            }

            byte[] raw = new byte[1 + pduBytes.Length];
            raw[0] = address;
            Array.Copy(pduBytes, 0, raw, 1, pduBytes.Length);
            return raw;
        }

        /// <summary>
        /// Normalize a decoded/encoded PDU value dictionary into the exact shape the
        /// runtime engine's Encode path consumes:
        /// <c>Dictionary&lt;string, object&gt;</c> values where byte arrays are <c>byte[]</c>
        /// (decode produces <c>Dictionary&lt;string, object?&gt;</c> with <c>List&lt;object?&gt;</c> arrays).
        /// </summary>
        private static Dictionary<string, object> NormalizeToEncodeDict(object? value)
        {
            // Nullable annotations are erased at runtime: this pattern matches both
            // Dictionary<string, object> and Dictionary<string, object?>.
            if (value is Dictionary<string, object?> dict)
            {
                Dictionary<string, object> copy = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object?> kvp in dict)
                {
                    if (kvp.Value is not null)
                    {
                        copy[kvp.Key] = NormalizeValue(kvp.Value);
                    }
                }
                return copy;
            }

            throw new ArgumentException(
                $"STATIC_CALL checksum argument must be a decoded PDU dictionary, got {value?.GetType().Name ?? "null"}");
        }

        private static object NormalizeValue(object value)
        {
            return value switch
            {
                Dictionary<string, object?> nested => NormalizeToEncodeDict(nested),
                List<object?> list => NormalizeList(list),
                _ => value
            };
        }

        private static object NormalizeList(List<object?> list)
        {
            // Numeric element lists are byte-array fields (e.g. ReadCoilsResponse.value)
            if (list.Count > 0 && list.All(e => e is byte or int or long))
            {
                byte[] bytes = new byte[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    bytes[i] = (byte)MSpecExpressionEvaluator.ToLong(list[i]);
                }
                return bytes;
            }

            // Complex element lists (e.g. file record items)
            List<object> result = new List<object>();
            foreach (object? item in list)
            {
                if (item is not null)
                {
                    result.Add(NormalizeValue(item));
                }
            }
            return result;
        }
    }
}
