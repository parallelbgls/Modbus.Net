using System;

namespace Transport.Modbus.Codec
{
    /// <summary>
    ///     Modbus ASCII 文本外壳（<c>':'</c> + 大写 hex + <c>CR LF</c>）的唯一实现。
    ///     <para>
    ///         ASCII 是**文本协议**：线上是 ASCII 十六进制串，内部是二进制 ADU
    ///         （<c>address + PDU + LRC</c>）。这一层外壳由客户端 codec
    ///         （<see cref="ModbusAsciiMSpecCodec" />）与从站服务端
    ///         （<c>Transport.Modbus.Server.ModbusAsciiServer</c>）共用 —— 与上游 PLC4X
    ///         <c>ModbusAsciiMessageCodec</c> 的分层相同：外壳只做 hex 折叠/展开，ADU 内所有
    ///         字段与 LRC 由 <c>modbus.mspec</c> + <c>历史引擎</c>
    ///         产出与校验。
    ///     </para>
    /// </summary>
    internal static class ModbusAsciiHexFraming
    {
        /// <summary>帧起始分隔符 <c>':'</c>（0x3A）。</summary>
        internal const byte StartMarker = 0x3A;

        /// <summary>回车符（CR，0x0D）。</summary>
        internal const byte Cr = 0x0D;

        /// <summary>换行符（LF，0x0A）。</summary>
        internal const byte Lf = 0x0A;

        /// <summary>
        ///     二进制 ADU → ASCII 文本帧：<c>':'</c> + 每字节两位大写 hex + <c>CR LF</c>。
        /// </summary>
        /// <param name="binaryAdu">二进制 ADU（<c>address + PDU + LRC</c>）</param>
        /// <returns>线上 ASCII 帧字节</returns>
        internal static byte[] Encode(ReadOnlySpan<byte> binaryAdu)
        {
            byte[] result = new byte[1 + binaryAdu.Length * 2 + 2];
            result[0] = StartMarker;
            int pos = 1;
            for (int i = 0; i < binaryAdu.Length; i++)
            {
                byte value = binaryAdu[i];
                result[pos++] = ToHexChar((byte)(value >> 4));
                result[pos++] = ToHexChar((byte)(value & 0x0F));
            }

            result[result.Length - 2] = Cr;
            result[result.Length - 1] = Lf;
            return result;
        }

        /// <summary>
        ///     ASCII 文本帧 → 二进制 ADU。只做字符展开，不校验 <c>':'</c>/<c>CR LF</c>
        ///     （调用方按自己的最小长度与分隔符判据先判）；hex 字符非法或长度不是
        ///     <c>1 + 2n + 2</c> 形态时返回 false。
        /// </summary>
        /// <param name="asciiFrame">完整 ASCII 帧（含 <c>':'</c> 与 <c>CR LF</c>）</param>
        /// <param name="binaryAdu">解出的二进制 ADU；失败时为 null</param>
        /// <returns>是否解出</returns>
        internal static bool TryDecode(ReadOnlySpan<byte> asciiFrame, out byte[]? binaryAdu)
        {
            binaryAdu = null;
            if (asciiFrame.Length < 4)
            {
                return false;
            }

            int hexLength = asciiFrame.Length - 3;
            if (hexLength % 2 != 0)
            {
                return false;
            }

            byte[] decoded = new byte[hexLength / 2];
            for (int i = 0; i < decoded.Length; i++)
            {
                int hi = FromHexChar(asciiFrame[1 + i * 2]);
                int lo = FromHexChar(asciiFrame[1 + i * 2 + 1]);
                if (hi < 0 || lo < 0)
                {
                    return false;
                }

                decoded[i] = (byte)((hi << 4) | lo);
            }

            binaryAdu = decoded;
            return true;
        }

        private static byte ToHexChar(byte nibble)
        {
            return (byte)(nibble < 10 ? '0' + nibble : 'A' + (nibble - 10));
        }

        private static int FromHexChar(byte value)
        {
            if (value >= (byte)'0' && value <= (byte)'9')
            {
                return value - (byte)'0';
            }

            if (value >= (byte)'A' && value <= (byte)'F')
            {
                return value - (byte)'A' + 10;
            }

            if (value >= (byte)'a' && value <= (byte)'f')
            {
                return value - (byte)'a' + 10;
            }

            return -1;
        }
    }
}
