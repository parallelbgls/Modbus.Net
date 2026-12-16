using System.Collections;
using System.Globalization;
using System.Text;

namespace Transport.MSpec.TestHelpers.Plc4x
{
    /// <summary>比对选项 —— 忽略键清单只能在这里显式登记，不允许在比对循环里悄悄放过。</summary>
    public sealed class Plc4xCompareOptions
    {
        /// <summary>缺省选项：无 decode 省略字段、忽略编译式后端的分层 <c>_type.</c> 键。</summary>
        public static Plc4xCompareOptions Default { get; } = new();

        /// <summary>
        ///     XML 期望树里有、decode 输出里**有意不出现**的字段名。
        /// </summary>
        /// <remarks>
        ///     目前只有两种**静默占位**形态属于这一类：<c>[reserved]</c>（<c>ReservedField</c> 在 AST 里
        ///     没有 Name，decode 只核对线上值）与 <c>[padding]</c>（<c>PaddingField</c> 只消费 padding 字节、
        ///     不写结果键）—— 两者的引擎与编译式通道**都不产出键**，而 plc4x 期望树会写
        ///     <c>&lt;reserved&gt;</c> / <c>&lt;padding isList="true"&gt;</c> 元素。
        ///     按套件显式登记（例如 s7 的 <c>reserved</c> + <c>padding</c>），不做通配。
        /// </remarks>
        public ISet<string> DecodeOmittedFields { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        ///     XML 期望树里没有、而我们的 decode 会写出一个**显式 <c>null</c> 键**的字段名。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语料 <c>[optional …]</c> 的条件为假时，引擎与编译式通道**都**把字段写成
        ///         <c>null</c> 占位（<c>d["payload"] = null</c>）；plc4x 的期望树则不写这个元素。
        ///         两侧模型对「不存在」的表达不同，不是缺陷。
        ///     </para>
        ///     <para>
        ///         🔴 放宽条件有两道闸：① 字段名在本清单里；② 实际值确实是 <c>null</c>。
        ///         同名键一旦是非 <c>null</c> 的意外多写，仍照常报 <see cref="Plc4xMismatch" />。
        ///     </para>
        /// </remarks>
        public ISet<string> DecodeExplicitNullFields { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        ///     XML 期望树里没有、我们的 decode 却写出**非 null** 值的字段路径模式（逐条显式登记）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         模式按字段路径匹配，<c>[*]</c> 匹配任意数组下标，例如
        ///         <c>TPKTPacket.payload.payload.parameter.items[*].address.code</c>。
        ///         典型来源：语料声明形式本身多产出一个键（<c>[enum TransportSize transportSize code]</c>
        ///         同时解出 <c>transportSize</c> 与 <c>code</c>，引擎与编译式同口径）。
        ///     </para>
        ///     <para>
        ///         只允许**逐条路径**，不做通配、不按字段名放行 —— 否则真缺陷（漏写/多写字段）
        ///         会被悄悄吞掉。
        ///     </para>
        /// </remarks>
        public IReadOnlyList<string> UnexpectedDecodedKeyPaths { get; init; } = [];

        /// <summary>
        ///     编译式后端的内部键前缀（嵌套 <c>typeSwitch</c> 的分层键 <c>_type.&lt;discriminator&gt;</c>），
        ///     XML 期望树里不存在。裸 <c>_type</c> **不在此列**：它要和 case 名逐一比对。
        /// </summary>
        public IReadOnlyList<string> IgnoredBackendKeyPrefixes { get; init; } = ["_type."];

        /// <summary>
        ///     期望树的 case 名允许命中**嵌套判别层**：期望 <c>_type</c> 与我方裸 <c>_type</c> 不等时，
        ///     再到分层键（<c>_type.&lt;discriminator&gt;</c>）的值里找同名。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         plc4x 的 XML 把嵌套 case 层**平铺在同一对象**上（<c>&lt;ExtensionObjectWithMask&gt;</c>
        ///         里再套 <c>&lt;BinaryExtensionObjectWithMask&gt;</c>），归一化时"最后一层胜出"，
        ///         于是期望 <c>_type</c> 是最内层 case 名；而我方（N38 分层键）把**最外层** case 名放
        ///         <c>_type</c>、内层放 <c>_type.&lt;判别字段&gt;</c> —— 两个名字都真实存在，只是键位不同。
        ///     </para>
        ///     <para>
        ///         🔴 默认 <c>false</c>：只有确实存在嵌套判别层的套件才显式开启（本项一旦开启，
        ///         "期望的 case 名在分层键里存在"即视为命中；分层键**不是**新放行面，
        ///         它们原本就被 <see cref="IgnoredBackendKeyPrefixes" /> 排除在键集比对之外）。
        ///         非嵌套套件不受影响。
        ///     </para>
        /// </remarks>
        public bool MatchNestedCaseNames { get; init; }
    }

    /// <summary>一处不一致。</summary>
    public sealed class Plc4xMismatch
    {
        /// <summary>字段路径（<c>ModbusADU.ModbusTcpADU.length</c> / <c>…items[0].fileNumber</c>）。</summary>
        public string Path { get; init; } = "";

        /// <summary>人读原因（期望值、实际值、位宽不符等）。</summary>
        public string Detail { get; init; } = "";
    }

    /// <summary>比对结果。</summary>
    public sealed class Plc4xCompareResult
    {
        /// <summary>全部不一致（顺序 = 期望树遍历顺序，第一条即最深优先的定位点）。</summary>
        public IReadOnlyList<Plc4xMismatch> Mismatches { get; init; } = [];

        /// <summary>是否完全一致。</summary>
        public bool Success => Mismatches.Count == 0;

        /// <summary>失败信息：testcase 名 + 文件 + 方向 + 第一条路径。</summary>
        public string Describe(Plc4xTestcase testcase, string direction)
        {
            ArgumentNullException.ThrowIfNull(testcase);
            if (Mismatches.Count == 0)
            {
                return "plc4x testsuite testcase '" + testcase.Name + "' (" + testcase.SourcePath +
                    ") matched on " + direction;
            }

            StringBuilder builder = new();
            builder.Append("plc4x testsuite testcase '").Append(testcase.Name)
                .Append("' (").Append(testcase.SourcePath).Append(") failed on ").Append(direction)
                .Append(": ").Append(Mismatches.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" mismatch(es), first at '").Append(Mismatches[0].Path).Append('\'');
            int limit = Math.Min(Mismatches.Count, 10);
            for (int i = 0; i < limit; i++)
            {
                builder.Append('\n').Append("  - ").Append(Mismatches[i].Path).Append(": ").Append(Mismatches[i].Detail);
            }

            if (Mismatches.Count > limit)
            {
                builder.Append('\n').Append("  … ").Append(Mismatches.Count - limit).Append(" more");
            }

            return builder.ToString();
        }
    }

    /// <summary>plc4x 用例对拍失败（消息里带 testcase / 文件 / 首个字段路径）。</summary>
    public sealed class Plc4xTestsuiteAssertException : Exception
    {
        /// <summary>创建异常。</summary>
        public Plc4xTestsuiteAssertException(string message) : base(message)
        {
        }
    }

    /// <summary>
    ///     期望值树 ↔ 编译式通道输出的双向比对器。
    /// </summary>
    /// <remarks>
    ///     decode 方向：<c>codec.Decode(raw, …)</c> 的字典 ↔ 归一化后的期望树；
    ///     encode 方向：期望树 → <see cref="ToValues" /> → <c>codec.Encode(…)</c> → 与 <c>raw</c> 逐字节比对。
    /// </remarks>
    public static class Plc4xTestsuiteComparer
    {
        /// <summary>把期望树转换成喂给 <c>Encode</c> 的值字典（形状与 decode 输出同构）。</summary>
        public static Dictionary<string, object> ToValues(Plc4xObjectNode expected)
        {
            ArgumentNullException.ThrowIfNull(expected);
            Dictionary<string, object?> expectedValues = ToExpectedValues(expected);
            Dictionary<string, object> values = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> field in expectedValues)
            {
                if (field.Value is not null)
                {
                    values[field.Key] = field.Value;
                }
            }

            return values;
        }

        /// <summary>
        ///     把期望树转换成**与 decode 输出同型**的字典（<c>Dictionary&lt;string, object?&gt;</c>，
        ///     嵌套对象同型、数组为 <c>List&lt;object?&gt;</c>）—— 供无 codec 场合直接比对/造反例。
        /// </summary>
        public static Dictionary<string, object?> ToExpectedValues(Plc4xObjectNode expected)
        {
            ArgumentNullException.ThrowIfNull(expected);
            return (Dictionary<string, object?>)ToValue(expected)!;
        }

        /// <summary>
        ///     把「plc4x XML 压平成标量」的单元素数组按**形状基准**补回 1 元素数组。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         plc4x 的 XML writer 把 <c>byte[]</c> 字段写成一个叶子（宽度 = 整段字节数）：
        ///         4 字节写 <c>bitLength="32" text="0x01020304"</c>，而**1 字节就退化成标量**
        ///         <c>bitLength="8" text="0x01"</c>，数组形状信息在树上已经丢了
        ///         （S7 的 <c>[array byte data]</c> 正是这一形态）。直接把这种树喂 encode，
        ///         <c>COUNT(data)</c> 会得 0（标量不是序列）⇒ 长度字段写 0、一个字节也不写。
        ///     </para>
        ///     <para>
        ///         🔴 修法不是按字段名开白名单，而是拿**同一帧的 decode 输出**当形状基准：
        ///         基准在某个键上是序列、期望树给的却是标量 ⇒ 补成只含该标量的 <c>List&lt;object?&gt;</c>；
        ///         基准是对象就逐键递归；其余形状原样保留（不猜、不收敛）。
        ///         判据只有一个形状对（序列 vs 标量），与字段名、协议都无关。
        ///     </para>
        ///     <para>
        ///         反向（期望是序列、基准是标量）**不做**：plc4x 不会把标量写成 <c>isList</c>，
        ///         那种形状只可能来自真实差异，必须留给比对器报出来。
        ///     </para>
        /// </remarks>
        /// <param name="values">喂 <c>Encode</c> 的值字典（<see cref="ToValues" /> 的产物，就地修改）。</param>
        /// <param name="decodedReference">同一帧的 decode 输出（形状基准）。</param>
        public static void ReconcileFlattenedArrays(Dictionary<string, object> values, object? decodedReference)
        {
            ArgumentNullException.ThrowIfNull(values);
            foreach (string key in values.Keys.ToList())
            {
                if (decodedReference is IDictionary<string, object?> referenceMap
                    && referenceMap.TryGetValue(key, out object? referenceValue))
                {
                    values[key] = ReconcileFlattenedArraysNode(values[key], referenceValue)!;
                }
            }
        }

        /// <summary>按形状基准递归补形状：对象逐键、数组逐元素、标量 vs 1 元素数组补成数组。</summary>
        private static object? ReconcileFlattenedArraysNode(object? expected, object? reference)
        {
            if (expected is null || reference is null)
            {
                return expected;
            }

            if (expected is IDictionary<string, object?> map && reference is IDictionary<string, object?> referenceMap)
            {
                foreach (string key in map.Keys.ToList())
                {
                    if (referenceMap.TryGetValue(key, out object? referenceValue))
                    {
                        map[key] = ReconcileFlattenedArraysNode(map[key], referenceValue);
                    }
                }

                return map;
            }

            if (expected is IList<object?> list
                && reference is IEnumerable referenceSequence
                && reference is not string
                && reference is not byte[])
            {
                List<object?> referenceItems = referenceSequence.Cast<object?>().ToList();
                int shared = Math.Min(list.Count, referenceItems.Count);
                for (int i = 0; i < shared; i++)
                {
                    list[i] = ReconcileFlattenedArraysNode(list[i], referenceItems[i]);
                }

                return list;
            }

            return IsFlattenedSingleElementArray(reference, expected)
                ? new List<object?> { expected }
                : expected;
        }

        /// <summary>
        ///     基准恰是**1 元素**数组、期望树给的却是标量 ⇒ plc4x 把这个 1 元素数组压平了。
        ///     基准是 0 元素/多元素数组时不补：那两种形状与标量不是同一个语义（交给比对器报差异）。
        /// </summary>
        private static bool IsFlattenedSingleElementArray(object? reference, object? expected)
        {
            if (expected is IEnumerable || reference is not IEnumerable sequence
                || reference is string || reference is byte[])
            {
                return false;
            }

            int count = 0;
            foreach (object? _ in sequence)
            {
                count++;
                if (count > 1)
                {
                    return false;
                }
            }

            return count == 1;
        }

        /// <summary>
        ///     标量叶子的比对口径：实际值是**单元素序列**时按该元素比（plc4x 把 1 元素数组压成标量，
        ///     见 <see cref="ReconcileFlattenedArrays" />）；多元素序列不动 —— 那是真的形状差异。
        /// </summary>
        private static object? UnwrapSingleElementSequence(object? actual)
        {
            if (actual is not IEnumerable sequence || actual is string || actual is byte[])
            {
                return actual;
            }

            List<object?> items = [];
            foreach (object? item in sequence)
            {
                items.Add(item);
                if (items.Count > 1)
                {
                    return actual;
                }
            }

            return items.Count == 1 ? items[0] : actual;
        }

        /// <summary>
        ///     把**判别身份**（<c>_type</c> 与分层键 <c>_type.&lt;discriminator&gt;</c>）按同一帧的 decode
        ///     输出补齐 —— 期望树只给数据值，编码所需的嵌套 case 名要从这里来。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         plc4x 的 XML 把嵌套 case 层平铺在同一对象上，归一化后只留最内层 case 名（放在
        ///         <c>_type</c>）；而我方编码需要「最外层 case 名 = <c>_type</c> + 内层 = 分层键」这一 N38
        ///         形状（见 <see cref="Plc4xCompareOptions.MatchNestedCaseNames" />）。直接用期望树的
        ///         <c>_type</c> 喂 <c>Encode</c> 时，外层 <c>typeSwitch</c> 找不到 case、判别值也不在树里
        ///         （<c>[virtual]</c> 不写进 XML），于是整段 body 落空。
        ///     </para>
        ///     <para>
        ///         🔴 只补**类型身份**，不补任何数据值：数据仍全部来自期望树，所以 encode 断言依然是
        ///         「第三方期望 → 我方字节」而不是自证。补进来的每个分层键都已由解码方向证明其值正确
        ///         （比对器会核对最内层 case 名确实出现在分层键值里）。
        ///     </para>
        /// </remarks>
        /// <param name="values">喂 <c>Encode</c> 的值字典（<see cref="ToValues" /> 的产物，就地修改）。</param>
        /// <param name="decodedReference">同一帧的 decode 输出（类型身份来源）。</param>
        public static void ReconcileNestedCaseIdentity(Dictionary<string, object> values, object? decodedReference)
        {
            ArgumentNullException.ThrowIfNull(values);
            ReconcileCaseIdentityNode(values, decodedReference);
        }

        private static void ReconcileCaseIdentityNode(object? expected, object? reference)
        {
            if (expected is IDictionary<string, object> map && reference is IDictionary<string, object?> referenceMap)
            {
                if (referenceMap.TryGetValue("_type", out object? referenceCase) && referenceCase is string)
                {
                    map["_type"] = referenceCase;
                }

                foreach (KeyValuePair<string, object?> entry in referenceMap)
                {
                    if (IsLayeredTypeKey(entry.Key) && entry.Value is string layeredCase)
                    {
                        map[entry.Key] = layeredCase;
                    }
                }

                foreach (KeyValuePair<string, object> entry in map.ToList())
                {
                    if (entry.Key == "_type" || IsLayeredTypeKey(entry.Key))
                    {
                        continue;
                    }

                    if (referenceMap.TryGetValue(entry.Key, out object? referenceValue))
                    {
                        ReconcileCaseIdentityNode(entry.Value, referenceValue);
                    }
                }

                return;
            }

            if (expected is IList<object> list && reference is IEnumerable sequence
                && reference is not string && reference is not byte[])
            {
                List<object?> referenceItems = sequence.Cast<object?>().ToList();
                int shared = Math.Min(list.Count, referenceItems.Count);
                for (int i = 0; i < shared; i++)
                {
                    ReconcileCaseIdentityNode(list[i], referenceItems[i]);
                }
            }
        }

        /// <summary>递归比对期望树与 decode 输出。</summary>
        public static Plc4xCompareResult Compare(
            Plc4xObjectNode expected,
            object? actual,
            Plc4xCompareOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(expected);
            Plc4xCompareOptions effective = options ?? Plc4xCompareOptions.Default;
            List<Plc4xMismatch> mismatches = [];
            CompareNode(expected, actual, mismatches, effective);
            return new Plc4xCompareResult { Mismatches = mismatches };
        }

        /// <summary>断言 decode 结果与期望树一致；不一致抛 <see cref="Plc4xTestsuiteAssertException" />。</summary>
        public static void AssertDecode(
            Plc4xTestcase testcase,
            Plc4xObjectNode expected,
            object? decoded,
            Plc4xCompareOptions? options = null)
        {
            Plc4xCompareResult result = Compare(expected, decoded, options);
            if (!result.Success)
            {
                throw new Plc4xTestsuiteAssertException(result.Describe(testcase, "decode"));
            }
        }

        /// <summary>断言 encode 结果与 <c>raw</c> 逐字节相同。</summary>
        public static void AssertEncode(Plc4xTestcase testcase, byte[]? encoded)
        {
            ArgumentNullException.ThrowIfNull(testcase);
            byte[] expected = testcase.Raw
                ?? throw new InvalidOperationException(
                    "testcase '" + testcase.Name + "' has no raw bytes to compare against");

            if (encoded is null)
            {
                throw new Plc4xTestsuiteAssertException(
                    "plc4x testsuite testcase '" + testcase.Name + "' (" + testcase.SourcePath +
                    ") failed on encode: the codec returned null (root type not covered)");
            }

            if (encoded.AsSpan().SequenceEqual(expected))
            {
                return;
            }

            throw new Plc4xTestsuiteAssertException(
                "plc4x testsuite testcase '" + testcase.Name + "' (" + testcase.SourcePath +
                ") failed on encode: " + DescribeByteMismatch(expected, encoded));
        }

        /// <summary>首个差异字节 + 两侧上下文（十六进制）。</summary>
        public static string DescribeByteMismatch(byte[] expected, byte[] actual)
        {
            int first = 0;
            int shortest = Math.Min(expected.Length, actual.Length);
            while (first < shortest && expected[first] == actual[first])
            {
                first++;
            }

            if (first == shortest && expected.Length == actual.Length)
            {
                return "frames are byte-identical";
            }

            string expectedSlice = HexSlice(expected, first);
            string actualSlice = HexSlice(actual, first);
            string detail = "first difference at byte " + first.ToString(CultureInfo.InvariantCulture) +
                " (expected length " + expected.Length + ", actual " + actual.Length + ")";
            if (first >= Math.Min(expected.Length, actual.Length))
            {
                return detail + ": one frame is a prefix of the other (expected tail '" + expectedSlice +
                    "', actual tail '" + actualSlice + "')";
            }

            return detail + ": expected 0x" + expected[first].ToString("X2", CultureInfo.InvariantCulture) +
                " actual 0x" + actual[first].ToString("X2", CultureInfo.InvariantCulture) +
                "; expected …" + expectedSlice + "… actual …" + actualSlice + "…";
        }

        private static string HexSlice(byte[] bytes, int offset)
        {
            if (offset >= bytes.Length)
            {
                return "";
            }

            int length = Math.Min(8, bytes.Length - offset);
            return Convert.ToHexString(bytes.AsSpan(offset, length));
        }

        /// <summary>
        ///     比对两棵**已解码**的值树（引擎通道 ↔ 编译式通道的仲裁用）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         plc4x 期望树只是参照之一；删引擎之前还要回答「两条通道对同一帧的解是否一致」。
        ///         本方法不涉及 XML，只比两份 decode 输出。
        ///     </para>
        ///     <para>
        ///         形状口径与 decode 输出相同：对象 = <c>IDictionary&lt;string, object?&gt;</c>、
        ///         数组 = <c>IEnumerable</c>（<c>string</c> / <c>byte[]</c> 除外，按值比）、
        ///         其余标量按「值 + CLR 类型」比。嵌套 <c>typeSwitch</c> 的分层键
        ///         （<c>_type.…</c>）是内部实现细节，两侧统一剔除；裸 <c>_type</c> 参与比对
        ///         （它是语义上的 case 名）。
        ///     </para>
        /// </remarks>
        /// <param name="left">左侧值树（例如引擎通道的解）。</param>
        /// <param name="right">右侧值树（例如编译式通道的解）。</param>
        /// <param name="path">起始路径（缺省空 = 根）。</param>
        public static Plc4xCompareResult CompareTrees(object? left, object? right, string path = "")
        {
            List<Plc4xMismatch> mismatches = [];
            CompareValueTrees(left, right, path, mismatches);
            return new Plc4xCompareResult { Mismatches = mismatches };
        }

        private static bool MatchesAnyPathPattern(string path, IReadOnlyList<string> patterns)
        {
            foreach (string pattern in patterns)
            {
                if (MatchesPathPattern(path, pattern))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>路径模式匹配：<c>[*]</c> 匹配任意数组下标（可连续出现多个），其余逐字符相等。</summary>
        /// <param name="path">字段路径（<c>…items[2].address.code</c>）。</param>
        /// <param name="pattern">模式（<c>…items[*].address.code</c>）。</param>
        public static bool MatchesPathPattern(string path, string pattern)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(pattern);
            if (!pattern.Contains("[*]", StringComparison.Ordinal))
            {
                return string.Equals(path, pattern, StringComparison.Ordinal);
            }

            string[] parts = pattern.Split("[*]");
            if (!path.StartsWith(parts[0], StringComparison.Ordinal))
            {
                return false;
            }

            int index = parts[0].Length;
            for (int i = 1; i < parts.Length; i++)
            {
                if (index >= path.Length || path[index] != '[')
                {
                    return false;
                }

                index++;
                int digitsStart = index;
                while (index < path.Length && char.IsDigit(path[index]))
                {
                    index++;
                }

                if (index == digitsStart || index >= path.Length || path[index] != ']')
                {
                    return false;
                }

                index++;
                if (!path.AsSpan(index).StartsWith(parts[i], StringComparison.Ordinal))
                {
                    return false;
                }

                index += parts[i].Length;
            }

            return index == path.Length;
        }

        private static void CompareValueTrees(
            object? left,
            object? right,
            string path,
            List<Plc4xMismatch> mismatches)
        {
            if (left is null && right is null)
            {
                return;
            }

            if (left is IDictionary<string, object?> leftMap && right is IDictionary<string, object?> rightMap)
            {
                CompareValueObjects(leftMap, rightMap, path, mismatches);
                return;
            }

            if (left is byte[] leftBytes && right is byte[] rightBytes)
            {
                if (!leftBytes.AsSpan().SequenceEqual(rightBytes))
                {
                    mismatches.Add(Mismatch(path,
                        "left " + Convert.ToHexString(leftBytes) + " vs right " + Convert.ToHexString(rightBytes)));
                }

                return;
            }

            if (left is IEnumerable leftSequence and not string && right is IEnumerable rightSequence and not string)
            {
                List<object?> leftItems = leftSequence.Cast<object?>().ToList();
                List<object?> rightItems = rightSequence.Cast<object?>().ToList();
                if (leftItems.Count != rightItems.Count)
                {
                    mismatches.Add(Mismatch(path + ".Count",
                        "left has " + leftItems.Count + " item(s), right has " + rightItems.Count));
                }

                int shared = Math.Min(leftItems.Count, rightItems.Count);
                for (int i = 0; i < shared; i++)
                {
                    CompareValueTrees(
                        leftItems[i], rightItems[i], path + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", mismatches);
                }

                return;
            }

            if (!Equals(left, right) || left?.GetType() != right?.GetType())
            {
                mismatches.Add(Mismatch(path,
                    "left " + DescribeValue(left) + " vs right " + DescribeValue(right)));
            }
        }

        private static void CompareValueObjects(
            IDictionary<string, object?> left,
            IDictionary<string, object?> right,
            string path,
            List<Plc4xMismatch> mismatches)
        {
            foreach (KeyValuePair<string, object?> entry in left)
            {
                if (IsLayeredTypeKey(entry.Key))
                {
                    continue;
                }

                string childPath = path.Length == 0 ? entry.Key : path + "." + entry.Key;
                if (!right.TryGetValue(entry.Key, out object? rightValue))
                {
                    mismatches.Add(Mismatch(childPath, "key exists only on the left side"));
                    continue;
                }

                CompareValueTrees(entry.Value, rightValue, childPath, mismatches);
            }

            foreach (string key in right.Keys)
            {
                if (IsLayeredTypeKey(key))
                {
                    continue;
                }

                if (!left.ContainsKey(key))
                {
                    string childPath = path.Length == 0 ? key : path + "." + key;
                    mismatches.Add(Mismatch(childPath, "key exists only on the right side"));
                }
            }
        }

        private static bool IsLayeredTypeKey(string key) => key.StartsWith("_type.", StringComparison.Ordinal);

        /// <summary>分层键（<c>_type.&lt;discriminator&gt;</c>）里是否有值等于该 case 名。</summary>
        private static bool HasLayeredCaseName(IDictionary<string, object?> dictionary, string caseName)
        {
            foreach (KeyValuePair<string, object?> entry in dictionary)
            {
                if (IsLayeredTypeKey(entry.Key) && entry.Value is string layeredCase &&
                    string.Equals(layeredCase, caseName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string DescribeValue(object? value) => value switch
        {
            null => "null",
            string text => "string '" + text + "'",
            bool bit => "bool " + (bit ? "true" : "false"),
            byte[] bytes => "bytes " + Convert.ToHexString(bytes),
            _ => value.GetType().Name + " " + Convert.ToString(value, CultureInfo.InvariantCulture)
        };

        private static object? ToValue(Plc4xValueNode node)
        {
            switch (node)
            {
                case Plc4xObjectNode obj:
                    {
                        // 空对象（期望树里留空的字段，例如 COTP 数据帧的 payload）= 无值。
                        if (obj.Fields.Count == 0 && obj.CaseType is null)
                        {
                            return null;
                        }

                        Dictionary<string, object?> values = new(StringComparer.Ordinal);
                        foreach (KeyValuePair<string, Plc4xValueNode> field in obj.Fields)
                        {
                            values[field.Key] = ToValue(field.Value);
                        }

                        if (obj.CaseType is not null)
                        {
                            values["_type"] = obj.CaseType;
                        }

                        return values;
                    }
                case Plc4xListNode list:
                    return list.Items.Select(ToValue).ToList();
                case Plc4xLeafNode leaf:
                    return leaf.ToValue();
                default:
                    throw new InvalidOperationException("unknown plc4x value node " + node.GetType().Name);
            }
        }

        private static void CompareNode(
            Plc4xValueNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches,
            Plc4xCompareOptions options)
        {
            switch (expected)
            {
                case Plc4xObjectNode obj:
                    CompareObject(obj, actual, mismatches, options);
                    return;
                case Plc4xListNode list:
                    CompareList(list, actual, mismatches, options);
                    return;
                case Plc4xLeafNode leaf:
                    CompareLeaf(leaf, actual, mismatches);
                    return;
                default:
                    throw new InvalidOperationException("unknown plc4x value node " + expected.GetType().Name);
            }
        }

        private static void CompareObject(
            Plc4xObjectNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches,
            Plc4xCompareOptions options)
        {
            if (actual is not IDictionary<string, object?> dictionary)
            {
                // 期望树里留空的字段（无子元素、无 dataType）对应 decode 的 null。
                if (actual is null && expected.Fields.Count == 0 && expected.CaseType is null)
                {
                    return;
                }

                mismatches.Add(Mismatch(expected.Path, "expected an object but decoded value was " + TypeName(actual)));
                return;
            }

            if (expected.CaseType is not null)
            {
                if (!dictionary.TryGetValue("_type", out object? actualCase) || actualCase is not string caseName)
                {
                    mismatches.Add(Mismatch(expected.Path + "._type",
                        "expected _type '" + expected.CaseType + "' but the decoded object carries none"));
                }
                else if (!string.Equals(caseName, expected.CaseType, StringComparison.Ordinal))
                {
                    // 嵌套判别层：期望树平铺后只留最内层 case 名，我方把内层名字放在分层键里。
                    if (!options.MatchNestedCaseNames || !HasLayeredCaseName(dictionary, expected.CaseType))
                    {
                        mismatches.Add(Mismatch(expected.Path + "._type",
                            "expected '" + expected.CaseType + "' but decoded '" + caseName + "'"));
                    }
                }
            }

            foreach (KeyValuePair<string, Plc4xValueNode> field in expected.Fields)
            {
                if (dictionary.TryGetValue(field.Key, out object? actualValue))
                {
                    CompareNode(field.Value, actualValue, mismatches, options);
                    continue;
                }

                if (options.DecodeOmittedFields.Contains(field.Key))
                {
                    continue;
                }

                mismatches.Add(Mismatch(field.Value.Path,
                    "expected a value (from plc4x expected tree) but decode omitted the key '" + field.Key + "'"));
            }

            foreach (string key in dictionary.Keys)
            {
                if (string.Equals(key, "_type", StringComparison.Ordinal))
                {
                    continue;
                }

                if (StartsWithAny(key, options.IgnoredBackendKeyPrefixes))
                {
                    continue;
                }

                if (!expected.Fields.ContainsKey(key))
                {
                    object? unexpectedValue = dictionary[key];

                    // ① [optional] 条件为假 ⇒ 我们写显式 null、plc4x 不写元素（仅限登记过的字段名 + 值确为 null）。
                    if (unexpectedValue is null && options.DecodeExplicitNullFields.Contains(key))
                    {
                        continue;
                    }

                    // ② 语料声明形式本身多产出的非 null 键（仅限逐条登记过的字段路径模式）。
                    string keyPath = expected.Path.Length == 0 ? key : expected.Path + "." + key;
                    if (MatchesAnyPathPattern(keyPath, options.UnexpectedDecodedKeyPaths))
                    {
                        continue;
                    }

                    mismatches.Add(Mismatch(keyPath,
                        "decoded key '" + key + "' does not exist in the plc4x expected tree"));
                }
            }
        }

        private static void CompareList(
            Plc4xListNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches,
            Plc4xCompareOptions options)
        {
            if (actual is not IEnumerable enumerable || actual is string)
            {
                mismatches.Add(Mismatch(expected.Path, "expected a list but decoded value was " + TypeName(actual)));
                return;
            }

            List<object?> items = [];
            foreach (object? item in enumerable)
            {
                items.Add(item);
            }

            if (items.Count != expected.Items.Count)
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + expected.Items.Count + " item(s) but decoded " + items.Count));
            }

            int shared = Math.Min(items.Count, expected.Items.Count);
            for (int i = 0; i < shared; i++)
            {
                CompareNode(expected.Items[i], items[i], mismatches, options);
            }
        }

        private static void CompareLeaf(
            Plc4xLeafNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches)
        {
            // plc4x 把 1 元素数组写成标量叶子；我方 decode 产出单元素序列 ⇒ 按元素比（多元素不展开）。
            actual = UnwrapSingleElementSequence(actual);
            if (expected.DataType == "bit")
            {
                if (actual is not bool bit)
                {
                    mismatches.Add(Mismatch(expected.Path,
                        "expected bit " + expected.Text + " but decoded value was " + TypeName(actual)));
                    return;
                }

                bool expectedBit = bool.Parse(expected.Text);
                if (bit != expectedBit)
                {
                    mismatches.Add(Mismatch(expected.Path, "expected " + expectedBit + " but decoded " + bit));
                }

                return;
            }

            if (expected.DataType == "byte")
            {
                CompareBytes(expected, actual, mismatches);
                return;
            }

            if (expected.StringRepresentation is not null)
            {
                if (actual is string member)
                {
                    if (!string.Equals(member, expected.StringRepresentation, StringComparison.Ordinal))
                    {
                        mismatches.Add(Mismatch(expected.Path,
                            "expected enum member '" + expected.StringRepresentation + "' but decoded '" + member + "'"));
                    }

                    return;
                }

                // 后端把枚举解成数值时，按数值比对（并保留 stringRepresentation 作为语义说明）。
                CompareNumeric(expected, actual, mismatches,
                    "enum member '" + expected.StringRepresentation + "' (value " + expected.Text + ")");
                return;
            }

            switch (expected.DataType)
            {
                case "uint":
                case "int":
                    CompareNumeric(expected, actual, mismatches,
                        expected.DataType + " " + expected.Text + " (" + expected.BitLength + " bit)");
                    return;
                case "float":
                    CompareFloat(expected, actual, mismatches);
                    return;
                case "string":
                case "vstring":
                    if (actual is not string text)
                    {
                        mismatches.Add(Mismatch(expected.Path,
                            "expected string '" + expected.Text + "' but decoded value was " + TypeName(actual)));
                        return;
                    }

                    if (!string.Equals(text, expected.Text, StringComparison.Ordinal))
                    {
                        mismatches.Add(Mismatch(expected.Path,
                            "expected '" + expected.Text + "' but decoded '" + text + "'"));
                    }

                    return;
                default:
                    mismatchUnsupported(expected, actual, mismatches);
                    return;
            }
        }

        private static void CompareBytes(
            Plc4xLeafNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches)
        {
            byte[] expectedBytes = Convert.FromHexString(
                expected.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? expected.Text[2..]
                    : expected.Text);

            if (expected.BitLength == 8)
            {
                if (actual is not byte actualByte)
                {
                    mismatches.Add(Mismatch(expected.Path,
                        "expected byte " + expected.Text + " but decoded value was " + TypeName(actual)));
                    return;
                }

                if (actualByte != expectedBytes[0])
                {
                    mismatches.Add(Mismatch(expected.Path,
                        "expected byte 0x" + expectedBytes[0].ToString("X2", CultureInfo.InvariantCulture) +
                        " but decoded 0x" + actualByte.ToString("X2", CultureInfo.InvariantCulture)));
                }

                return;
            }

            if (actual is not IEnumerable sequence || actual is string)
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + expectedBytes.Length + " byte(s) but decoded value was " + TypeName(actual)));
                return;
            }

            List<byte> actualBytes = [];
            try
            {
                foreach (object? item in sequence)
                {
                    actualBytes.Add(Convert.ToByte(item, CultureInfo.InvariantCulture));
                }
            }
            catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException)
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected a byte sequence but decoded list is not byte-shaped: " + exception.Message));
                return;
            }

            if (!actualBytes.SequenceEqual(expectedBytes))
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + Convert.ToHexString(expectedBytes) + " but decoded " +
                    Convert.ToHexString(actualBytes.ToArray())));
            }
        }

        private static void CompareNumeric(
            Plc4xLeafNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches,
            string expectation)
        {
            if (actual is not (byte or sbyte or short or ushort or int or uint or long or ulong))
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + expectation + " but decoded value was " + TypeName(actual)));
                return;
            }

            string? widthError = CheckDeclaredWidth(expected, actual);
            if (widthError is not null)
            {
                mismatches.Add(Mismatch(expected.Path, widthError));
                return;
            }

            if (expected.DataType == "int")
            {
                long actualSigned = Convert.ToInt64(actual, CultureInfo.InvariantCulture);
                long expectedSigned = long.Parse(expected.Text, CultureInfo.InvariantCulture);
                if (actualSigned != expectedSigned)
                {
                    mismatches.Add(Mismatch(expected.Path,
                        "expected " + expectation + " but decoded " + actualSigned));
                }

                return;
            }

            ulong actualUnsigned = Convert.ToUInt64(actual, CultureInfo.InvariantCulture);
            ulong expectedUnsigned = ulong.Parse(expected.Text, CultureInfo.InvariantCulture);
            if (actualUnsigned != expectedUnsigned)
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + expectation + " but decoded " + actualUnsigned));
            }
        }

        /// <summary>
        ///     解码值的 CLR 装箱宽度必须与**语料声明位宽**相符（声明位宽是权威）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         宽度是声明面的事实，不是实现细节：删掉运行期引擎后，编译式通道的装箱类型就是对外契约。
        ///         因此这里按「声明位宽 → 最小可容纳 CLR 整数类型」判：<c>≤8 → byte/sbyte</c>、
        ///         <c>≤16 → ushort/short</c>、<c>≤32 → uint/int</c>、<c>≤64 → ulong/long</c>。
        ///         有符号与无符号同宽**互认**（比对的是宽度，不裁判 signedness —— 那由
        ///         <see cref="CompareNumeric" /> 的取值比较负责）。
        ///     </para>
        ///     <para>
        ///         🔴 非标位宽（PLC4X 的 <c>uint 7</c> / <c>uint 4</c> 位域、<c>uint 40/48/56</c> 的
        ///         bit-string）曾经被放宽成「引擎按 64 位有符号数交回 ⇒ 必须是 <see cref="long" />」；
        ///         那条豁免记录的正是要消掉的偏差，现已收紧成最小容器。
        ///     </para>
        /// </remarks>
        private static string? CheckDeclaredWidth(Plc4xLeafNode expected, object actual)
        {
            bool fits = expected.BitLength switch
            {
                8 => actual is byte or sbyte,
                16 => actual is ushort or short,
                32 => actual is uint or int,
                64 => actual is ulong or long,
                _ when expected.BitLength is > 0 and <= 8 => actual is byte or sbyte,
                _ when expected.BitLength is > 8 and <= 16 => actual is ushort or short,
                _ when expected.BitLength is > 16 and <= 32 => actual is uint or int,
                _ when expected.BitLength is > 32 and <= 64 => actual is ulong or long,
                _ => true
            };

            if (fits)
            {
                return null;
            }

            return "declared " + expected.DataType + " " + expected.BitLength + " bit but decoded as " +
                actual.GetType().Name + " (" + actual + ")";
        }

        private static void CompareFloat(
            Plc4xLeafNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches)
        {
            if (actual is not (float or double))
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected float " + expected.Text + " but decoded value was " + TypeName(actual)));
                return;
            }

            // 🔴 IEEE754 单精度必须按 float 比：XML 写的是十进制字面量（3.14），
            //    抬成 double 再比会把 3.14f → 3.140000104904175 判成不等（假阴）。
            if (expected.BitLength == 32)
            {
                float expectedSingle = float.Parse(expected.Text, CultureInfo.InvariantCulture);
                float actualSingle = actual is float single
                    ? single
                    : (float)Convert.ToDouble(actual, CultureInfo.InvariantCulture);
                if (!expectedSingle.Equals(actualSingle))
                {
                    mismatches.Add(Mismatch(expected.Path,
                        "expected float " + expected.Text + " but decoded " +
                        actualSingle.ToString("R", CultureInfo.InvariantCulture)));
                }

                return;
            }

            double expectedValue = double.Parse(expected.Text, CultureInfo.InvariantCulture);
            double actualValue = Convert.ToDouble(actual, CultureInfo.InvariantCulture);
            if (!expectedValue.Equals(actualValue))
            {
                mismatches.Add(Mismatch(expected.Path,
                    "expected " + expected.Text + " but decoded " + actualValue.ToString("R", CultureInfo.InvariantCulture)));
            }
        }

        private static void mismatchUnsupported(
            Plc4xLeafNode expected,
            object? actual,
            List<Plc4xMismatch> mismatches)
        {
            mismatches.Add(Mismatch(expected.Path,
                "unsupported leaf dataType '" + expected.DataType + "' (decoded " + TypeName(actual) + ")"));
        }

        private static Plc4xMismatch Mismatch(string path, string detail) => new() { Path = path, Detail = detail };

        private static string TypeName(object? value) => value is null ? "null" : value.GetType().Name;

        private static bool StartsWithAny(string key, IReadOnlyList<string> prefixes)
        {
            foreach (string prefix in prefixes)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
