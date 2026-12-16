using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Transport.MSpec.Runtime
{
    /// <summary>
    ///     声明面**值变换**的封闭枚举：<b>唯一实现点</b>。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         右值前三态（字面量 / <c>@请求路径</c> / <c>$data</c>）都只做「取值」，不做**形态转换**。
    ///         真实协议里有一类形状落不进去：值字节与文本形态互为表示（hexASCII、BCD …）。本枚举就是
    ///         这一类变换的**封闭名单** —— 语料只写名字，语义只在这里实现一次（C# 与语料各写一份是不允许的）。
    ///     </para>
    ///     <para>
    ///         🔴 名单**必须逐一枚举**：新增一名 = 改本枚举 + 改对应名单，不允许语料自己发明名字
    ///         （表外名字在声明面构建期报错）。放成「任意函数」就等于在声明面里长出第二套表达式语言。
    ///     </para>
    /// </remarks>
    public enum MSpecValueCodec
    {
        /// <summary>
        ///     值字节 ↔ 2 字符大写 hexASCII 文本（<c>0x11</c> ↔ <c>"11"</c>）。
        ///     写侧（应答模板）产文本，读侧（<c>valueCodec</c>）还原字节。
        /// </summary>
        HexAscii
    }

    /// <summary>
    ///     值变换的**产出形状**：由落点字段的声明形状决定（构建期定好，运行期不再猜）。
    /// </summary>
    public enum MSpecValueCodecOutputKind
    {
        /// <summary>落点是文本字段（<c>[simple string N]</c>）⇒ 产出 <see cref="string" />。</summary>
        Text,

        /// <summary>
        ///     落点是字节数组字段（<c>[array byte …]</c>）⇒ 产出元素列表（每个元素 = 一个 ASCII 码）。
        ///     ASCII 文本在二进制封套里的实际形状就是「一串字节」，直接给字符串会被数组编码器逐字符当数值写。
        /// </summary>
        TextBytes
    }

    /// <summary>
    ///     值变换失败（非法输入）——**必须抛**，不允许静默丢弃/截断（非法 hex 静默跳过等于把错值写进对端）。
    /// </summary>
    public sealed class MSpecValueCodecException : Exception
    {
        /// <summary>创建异常。</summary>
        /// <param name="message">诊断文本。</param>
        public MSpecValueCodecException(string message)
            : base(message)
        {
        }

        /// <summary>创建异常（带内因）。</summary>
        /// <param name="message">诊断文本。</param>
        /// <param name="innerException">内因。</param>
        public MSpecValueCodecException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    ///     值变换的注册表与实现（第四态；<c>MSpecServerRuntime</c> 与
    ///     <see cref="MSpecExpressionEvaluator" /> 共用这一份，不得各写一遍）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <b>方向由位置定，不由猜测定</b>：
    ///         <list type="bullet">
    ///             <item>应答模板的 <c>hexASCII(&lt;base&gt;)</c>：**前向**（值字节 → 文本，写线上）；</item>
    ///             <item><c>range-write</c> 的 <c>valueCodec</c>：**反向**（文本 → 值字节，读线上）；</item>
    ///             <item>语料表达式里的 <c>HEX_ASCII(x)</c>：**只做前向**（文本 → 字节的反向只在
    ///             「消费线上值」的位置成立，表达式里没有那个位置，语义就只留一种）。</item>
    ///         </list>
    ///     </para>
    ///     <para>
    ///         <b>名字比较</b>忽略大小写与下划线：求值器把函数名规范成大写（<c>HEX_ASCII</c>），
    ///         声明面按原样写（<c>hexASCII</c>），两处指同一个变换 —— 但不给第二个名字（避免「一名两义」）。
    ///     </para>
    ///     <para>
    ///         🔴 <b>反向是严格解析</b>：奇数长度、非 hex 字符、越界字符一律抛
    ///         <see cref="MSpecValueCodecException" />。**不**复制 HSL
    ///         <c>SoftBasic.HexStringToBytes</c> 的「相邻两字符都合法才产一字节、否则跳 1」容错扫描 ——
    ///         那会把残缺载荷静默变成「少几个字节的值」，服务端再拿去写数据源就是错值。
    ///     </para>
    /// </remarks>
    public static class MSpecValueCodecs
    {
        /// <summary><see cref="MSpecValueCodec.HexAscii" /> 的规范拼写（语料写这个）。</summary>
        public const string HexAsciiName = "hexASCII";

        /// <summary>封闭名单的全部规范名字（顺序 = 枚举顺序）。</summary>
        public static IReadOnlyList<string> Names { get; } = [HexAsciiName];

        /// <summary>枚举值 → 规范名字。</summary>
        /// <param name="codec">变换。</param>
        /// <returns>规范名字（写进诊断文本）。</returns>
        public static string Name(MSpecValueCodec codec)
        {
            if (codec == MSpecValueCodec.HexAscii)
            {
                return HexAsciiName;
            }

            throw new ArgumentOutOfRangeException(nameof(codec), codec, "未知的值变换（ADR-0015 §2 的名单只有 hexASCII）。");
        }

        /// <summary>名字 → 变换（忽略大小写与下划线；表外名字返回 <c>false</c>）。</summary>
        /// <param name="name">语料里写的名字。</param>
        /// <param name="codec">解析结果。</param>
        /// <returns>是否是名单内成员。</returns>
        public static bool TryResolve(string? name, out MSpecValueCodec codec)
        {
            codec = MSpecValueCodec.HexAscii;
            if (name is null)
            {
                return false;
            }

            string normalized = Normalize(name);
            if (normalized.Length == 0)
            {
                return false;
            }

            if (string.Equals(normalized, Normalize(HexAsciiName), StringComparison.Ordinal))
            {
                codec = MSpecValueCodec.HexAscii;
                return true;
            }

            return false;
        }

        /// <summary>名单文本（诊断里逐个点名，例如 <c>hexASCII</c>）。</summary>
        /// <returns>以 <c>|</c> 分隔的名字表。</returns>
        public static string ListNames()
        {
            StringBuilder sb = new();
            foreach (string name in Names)
            {
                if (sb.Length > 0)
                {
                    sb.Append('|');
                }

                sb.Append(name);
            }

            return sb.ToString();
        }

        /// <summary>
        ///     应用一个变换（写方向 = 前向，产出形状按落点字段的声明形状给）。
        /// </summary>
        /// <param name="codec">变换。</param>
        /// <param name="value">前三态之一解出的值。</param>
        /// <param name="output">产出形状。</param>
        /// <returns>变换结果（<see cref="MSpecValueCodecOutputKind.Text" /> ⇒ <see cref="string" />；否则元素列表）。</returns>
        public static object Apply(MSpecValueCodec codec, object? value, MSpecValueCodecOutputKind output)
        {
            if (codec == MSpecValueCodec.HexAscii)
            {
                return output == MSpecValueCodecOutputKind.TextBytes
                    ? EncodeToTextElements(value)
                    : EncodeToText(value);
            }

            throw new ArgumentOutOfRangeException(nameof(codec), codec, "未知的值变换（ADR-0015 §2 的名单只有 hexASCII）。");
        }

        /// <summary>前向：值字节 → 2 字符大写 hexASCII 文本（多字节直接拼接）。</summary>
        /// <param name="value">单个字节（整数 0..255）或字节序列。</param>
        /// <returns>hexASCII 文本（每个字节 2 个字符，大写）。</returns>
        public static string EncodeToText(object? value)
        {
            List<byte> bytes = CollectBytes(value, "hexASCII 前向");
            StringBuilder sb = new(bytes.Count * 2);
            foreach (byte item in bytes)
            {
                sb.Append(item.ToString("X2", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        /// <summary>前向：值字节 → ASCII 元素的列表（落点是 <c>[array byte]</c> 时的形状）。</summary>
        /// <param name="value">单个字节（整数 0..255）或字节序列。</param>
        /// <returns>元素列表（每个元素 = 一个 ASCII 码，<see cref="int" />）。</returns>
        public static List<object?> EncodeToTextElements(object? value)
        {
            string text = EncodeToText(value);
            List<object?> elements = new(text.Length);
            foreach (char ch in text)
            {
                elements.Add((int)ch);
            }

            return elements;
        }

        /// <summary>
        ///     反向：hexASCII 文本 → 值字节（**严格**：奇数长度 / 非 hex 字符 / 越界字符一律抛）。
        /// </summary>
        /// <param name="textLike">文本（<see cref="string" />）或 ASCII 元素序列（<c>[array byte]</c> 的解码产物）。</param>
        /// <returns>值字节列表（每个元素 = <see cref="int" />，值域 [0, 255]）。</returns>
        public static List<object?> DecodeToValues(object? textLike)
        {
            List<byte> ascii = CollectAscii(textLike);
            if (ascii.Count % 2 != 0)
            {
                throw new MSpecValueCodecException(
                    "hexASCII 反向：文本长度 " + ascii.Count.ToString(CultureInfo.InvariantCulture)
                    + " 是奇数（每个值字节必须 2 个 hex 字符）。");
            }

            List<object?> values = new(ascii.Count / 2);
            for (int index = 0; index < ascii.Count; index += 2)
            {
                int high = HexNibble(ascii[index], index);
                int low = HexNibble(ascii[index + 1], index + 1);
                values.Add((high << 4) | low);
            }

            return values;
        }

        private static string Normalize(string name)
        {
            StringBuilder sb = new(name.Length);
            foreach (char ch in name.Trim())
            {
                if (ch == '_')
                {
                    continue;
                }

                sb.Append(char.ToUpperInvariant(ch));
            }

            return sb.ToString();
        }

        /// <summary>前向输入归一：单整数 / 整数序列 ⇒ 字节列表；字符串与 bool 不是「值字节」。</summary>
        private static List<byte> CollectBytes(object? value, string context)
        {
            if (value is null)
            {
                throw new MSpecValueCodecException(context + "：值是 null（空值没有 hex 文本形态，不按空串兜底）。");
            }

            if (value is string text)
            {
                throw new MSpecValueCodecException(
                    context + "：输入是文本 '" + text + "'，而前向只吃**值字节**（文本 → 字节是反向，"
                    + "只能出现在 range-write 的 valueCodec 位置）。");
            }

            if (value is bool)
            {
                throw new MSpecValueCodecException(context + "：布尔不是值字节（先按语料声明转成 0/1 整数）。");
            }

            List<byte> bytes = [];
            if (value is System.Collections.IEnumerable sequence)
            {
                int position = 0;
                foreach (object? item in sequence)
                {
                    bytes.Add(ToByte(item, context + " 第 " + position.ToString(CultureInfo.InvariantCulture) + " 个元素"));
                    position++;
                }

                return bytes;
            }

            bytes.Add(ToByte(value, context));
            return bytes;
        }

        /// <summary>反向输入归一：文本字符 / ASCII 元素序列 ⇒ ASCII 码列表。</summary>
        private static List<byte> CollectAscii(object? textLike)
        {
            if (textLike is null)
            {
                throw new MSpecValueCodecException("hexASCII 反向：值是 null（没有文本可解）。");
            }

            List<byte> ascii = [];
            if (textLike is string text)
            {
                foreach (char ch in text)
                {
                    if (ch > 0xFF)
                    {
                        throw new MSpecValueCodecException(
                            "hexASCII 反向：文本含非 ASCII 字符 U+"
                            + ((int)ch).ToString("X4", CultureInfo.InvariantCulture) + "。");
                    }

                    ascii.Add((byte)ch);
                }

                return ascii;
            }

            if (textLike is bool)
            {
                throw new MSpecValueCodecException("hexASCII 反向：布尔不是文本字符。");
            }

            if (textLike is System.Collections.IEnumerable sequence)
            {
                int position = 0;
                foreach (object? item in sequence)
                {
                    ascii.Add(ToByte(item, "hexASCII 反向第 " + position.ToString(CultureInfo.InvariantCulture) + " 个字符"));
                    position++;
                }

                return ascii;
            }

            throw new MSpecValueCodecException(
                "hexASCII 反向：输入形状是 " + textLike.GetType().Name
                + "（要文本或 ASCII 元素序列）。");
        }

        private static byte ToByte(object? value, string context)
        {
            if (value is null)
            {
                throw new MSpecValueCodecException(context + " 是 null（不是字节）。");
            }

            long numeric;
            switch (value)
            {
                case long asLong:
                    numeric = asLong;
                    break;
                case int asInt:
                    numeric = asInt;
                    break;
                case short asShort:
                    numeric = asShort;
                    break;
                case byte asByte:
                    numeric = asByte;
                    break;
                case uint asUInt:
                    numeric = asUInt;
                    break;
                case ulong asULong:
                    numeric = unchecked((long)asULong);
                    break;
                case sbyte asSByte:
                    numeric = asSByte;
                    break;
                case ushort asUShort:
                    numeric = asUShort;
                    break;
                case double asDouble:
                    numeric = (long)asDouble;
                    break;
                case float asFloat:
                    numeric = (long)asFloat;
                    break;
                default:
                    throw new MSpecValueCodecException(
                        context + " 不是整数（实际 " + value.GetType().Name + "）。");
            }

            if (numeric < 0 || numeric > 0xFF)
            {
                throw new MSpecValueCodecException(
                    context + " 的值 " + numeric.ToString(CultureInfo.InvariantCulture)
                    + " 不是字节（值域 [0, 255]）。");
            }

            return (byte)numeric;
        }

        private static int HexNibble(byte value, int position)
        {
            if (value >= (byte)'0' && value <= (byte)'9')
            {
                return value - '0';
            }

            if (value >= (byte)'A' && value <= (byte)'F')
            {
                return value - 'A' + 10;
            }

            if (value >= (byte)'a' && value <= (byte)'f')
            {
                return value - 'a' + 10;
            }

            string shown = value >= 0x20 && value < 0x7F
                ? "'" + (char)value + "'"
                : "0x" + value.ToString("X2", CultureInfo.InvariantCulture);
            throw new MSpecValueCodecException(
                "hexASCII 反向：第 " + position.ToString(CultureInfo.InvariantCulture) + " 个字符 "
                + shown + " 不是 hex 字符（允许 0-9 / A-F / a-f）。");
        }
    }
}
