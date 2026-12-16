using System;
using System.Collections.Generic;
using Transport.MSpec.Ast;

namespace Transport.MSpec
{
    /// <summary>
    ///     帧面原语的属性词表与形状判据（口径：**属性式语法、零 <c>.g4</c> 改动**）：
    ///     <list type="bullet">
    ///         <item><c>stuff='0x10'</c> —— 被填充（escape）的字节值；承载面 = 复杂类型的
    ///             <c>[simple]</c> 字段，即「这个字段的字节段整体按 DLE 双写规则上线」。</item>
    ///         <item><c>stuffTerminator='"10 03"'</c> —— 该填充段在**解码方向**的终止字节序列
    ///             （扫描时空格分隔的十六进制；成对的 <c>stuff</c> 字节不参与终止符匹配）。
    ///             填充是可逆但对齐敏感的变换，段尾必须由语料说清楚 —— 靠「帧长减去固定尾巴」
    ///             在规范改一版尾巴长度后就静默错位。</item>
    ///         <item><c>verify='false'</c> —— <c>[checksum]</c> 字段「只算不验」：编码方向按表达式
    ///             生成值，解码方向照读不比对。上游实现本身不校验（Vigor HSL
    ///             CheckResponseContent 只判 status 与长度），语料若强行校验就是发明上游没有的拒绝。</item>
    ///     </list>
    ///
    ///     校验和表达式的额外作用域（两侧一致）：<c>frame</c> = 本帧逻辑字节（未填充，
    ///     **本校验和字段自身字节恒为 0**，所以整帧求和不会把自己算进去）、<c>wireBytes</c> =
    ///     真正上线的字节、<c>curPos</c> = 本字段在所属类型内的字节偏移、<c>frame.length</c>。
    ///
    ///     解析期校验（<c>MSpecFramePlaneValidator</c>）与生成代码消费（<c>MSpecCompiledOps</c>）
    ///     共用这一份定义，堵住「校验说合法、消费侧不认」的两口径漂移。
    ///
    ///     落点（引擎缺口不是豁免，是工单）—— 信封 head/tail/填充/整帧校验
    ///     在 Codec 里手拼一律出界，正解是把这两项原语补进运行时，再让语料写死。
    /// </summary>
    public static class MSpecFramePlane
    {
        /// <summary>被填充（escape）的字节值：该字节在段内每出现一次，线上就再补一个。</summary>
        public const string StuffAttributeName = "stuff";

        /// <summary>填充段在解码方向的终止字节序列（十六进制文本，空格分隔）。</summary>
        public const string StuffTerminatorAttributeName = "stuffTerminator";

        /// <summary><c>[checksum]</c> 的校验开关（<c>verify='false'</c> = 只算不验）。</summary>
        public const string VerifyAttributeName = "verify";

        /// <summary>族内合法属性名（族 = 同一面原语的合法拼写集合）。</summary>
        public static readonly string[] AttributeFamily =
        [
            StuffAttributeName,
            StuffTerminatorAttributeName,
            VerifyAttributeName
        ];

        /// <summary>字段属性表里是否有 <paramref name="name"/>（同 <see cref="Find"/> 的逐条比对）。</summary>
        public static bool HasAttribute(List<Ast.Attribute> attributes, string name)
        {
            return Find(attributes, name) is not null;
        }

        /// <summary>属性名是否属于本族。</summary>
        public static bool IsFamilyAttributeName(string name)
        {
            foreach (string familyName in AttributeFamily)
            {
                if (string.Equals(name, familyName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>族内兄弟名拼错探测（阈值：单编辑距离）。</summary>
        public static bool IsNearMissAttributeName(string name)
        {
            if (IsFamilyAttributeName(name) || name.Length < 4)
            {
                return false;
            }

            string lowered = name.ToLowerInvariant();
            foreach (string familyName in AttributeFamily)
            {
                if (EditDistance(lowered, familyName.ToLowerInvariant()) == 1)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     填充段的唯一合法承载面：**复杂类型**的 <c>[simple]</c> 字段
        ///     （段 = 该字段按引用类型序列化出的整字节块）。标量没有「字节段」概念 ——
        ///     拒绝，不做「顺带填充几个字节」的静默折中。枚举引用在解析期 validator 里
        ///     用类型表另行排除（此处没有类型表，只看形状）。
        /// </summary>
        public static bool IsStuffedSegmentField(SimpleField field) => field.Type.IsComplex;

        /// <summary>属性值必须是十六进制/整数字面量，且落在 1..255（0 起不到分隔作用，拒收）。</summary>
        public static bool TryGetEscapeByte(Expression expression, out byte escape)
        {
            escape = 0;
            if (expression is not LiteralExpression literal)
            {
                return false;
            }

            switch (literal.Kind)
            {
                case LiteralKind.Hex:
                case LiteralKind.Integer:
                    long raw = Convert.ToInt64(literal.Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (raw is < 1 or > 255)
                    {
                        return false;
                    }

                    escape = (byte)raw;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        ///     终止符文本 → 字节序列：<c>"10 03"</c> 这类空格分隔的十六进制对。
        ///     容忍逗号与连续空格；其它字符一律拒收（终止符是要逐字节比对的，含混写法不能猜）。
        /// </summary>
        public static bool TryParseHexBytes(string text, out byte[] bytes)
        {
            bytes = [];
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string[] parts = text.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return false;
            }

            byte[] parsed = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out parsed[i]))
                {
                    return false;
                }
            }

            bytes = parsed;
            return true;
        }

        /// <summary>属性值必须是字符串字面量（终止符要能静态展开成字节序列）。</summary>
        public static bool TryGetStringLiteral(Expression expression, out string value)
        {
            if (expression is LiteralExpression { Kind: LiteralKind.String } literal)
            {
                value = (string)literal.Value;
                return true;
            }

            value = "";
            return false;
        }

        /// <summary>属性值必须是布尔字面量（<c>verify</c> 的开关形态）。</summary>
        public static bool TryGetBooleanLiteral(Expression expression, out bool value)
        {
            if (expression is LiteralExpression { Kind: LiteralKind.Boolean } literal)
            {
                value = (bool)literal.Value;
                return true;
            }

            value = false;
            return false;
        }

        /// <summary>按字段名找属性（逐条比对、返回首个命中）。</summary>
        public static Ast.Attribute? Find(List<Ast.Attribute> attributes, string name)
        {
            foreach (Ast.Attribute attribute in attributes)
            {
                if (string.Equals(attribute.Name, name, StringComparison.Ordinal))
                {
                    return attribute;
                }
            }

            return null;
        }

        /// <summary>
        ///     Levenshtein 编辑距离（逐字符插入/删除/替换计数），只服务于「属性名拼错」的近似提示。
        /// </summary>
        /// <remarks>
        ///     词表的拼错提示要能给出「你想写的是哪个属性名」，这里就地给一份最小实现：
        ///     该提示是纯诊断信息，不值得为它引入一条跨项目依赖。
        /// </remarks>
        /// <param name="left">待判定的名字（调用方已转小写）。</param>
        /// <param name="right">族内合法名字（调用方已转小写）。</param>
        /// <returns>把 <paramref name="left"/> 变成 <paramref name="right"/> 所需的最少单字符操作数。</returns>
        internal static int EditDistance(string left, string right)
        {
            if (left.Length == 0)
            {
                return right.Length;
            }

            if (right.Length == 0)
            {
                return left.Length;
            }

            int[] previous = new int[right.Length + 1];
            int[] current = new int[right.Length + 1];
            for (int j = 0; j <= right.Length; j++)
            {
                previous[j] = j;
            }

            for (int i = 1; i <= left.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= right.Length; j++)
                {
                    int cost = left[i - 1] == right[j - 1] ? 0 : 1;
                    int deletion = previous[j] + 1;
                    int insertion = current[j - 1] + 1;
                    int substitution = previous[j - 1] + cost;
                    current[j] = Math.Min(Math.Min(deletion, insertion), substitution);
                }

                (previous, current) = (current, previous);
            }

            return previous[right.Length];
        }
    }
}
