namespace Transport.MSpec.Compiled
{
    /// <summary>
    ///     生成代码用到的**无解释器**小工具：字典取值、<c>COUNT</c>、<c>ValuesMatch</c>、位→字节换算。
    /// </summary>
    /// <remarks>
    ///     这里的每个语义都必须与 <see cref="Runtime.MSpecExpressionEvaluator" /> /
    ///     <c>历史引擎</c> 的对应实现逐值一致（生成代码与引擎的等价性是验收线）。
    ///     数值/布尔强制转换**直接复用** <see cref="Runtime.MSpecExpressionEvaluator.ToLong" /> 一族，
    ///     不另写一份 —— 两份口径分叉就是等价性炸弹。
    /// </remarks>
    public static class MSpecCompiledOps
    {
        /// <summary>
        ///     无长度表达式的 <c>vstring</c> 的线上位数 = 文本 UTF-8 字节数 × 8（不补零、不截断）。
        /// </summary>
        /// <param name="value">待写文本。</param>
        public static int UnboundedStringBits(string value) =>
            System.Text.Encoding.UTF8.GetByteCount(value) * 8;

        /// <summary>
        ///     数值 / 布尔强制转换的**唯一口径** —— 直接委托引擎的
        ///     <see cref="Runtime.MSpecExpressionEvaluator" /> 一族，生成代码不另写一份。
        /// </summary>
        public static long ToLong(object? value) => Runtime.MSpecExpressionEvaluator.ToLong(value);

        /// <inheritdoc cref="ToLong" />
        public static double ToDouble(object? value) => Runtime.MSpecExpressionEvaluator.ToDouble(value);

        /// <inheritdoc cref="ToLong" />
        public static bool ToBool(object? value) => Runtime.MSpecExpressionEvaluator.ToBool(value);

        /// <summary>
        ///     语料 <c>byteOrder</c> **表达式**的运行期取值 → 实际字节序。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         引擎 <c>ApplyFieldByteOrder</c> / <c>ApplyFieldByteOrderSerialize</c> 的判定是
        ///         <c>EvaluateAsString(attr.Value).Contains("LITTLE") ? ByteOrder.LittleEndian : ByteOrder.BigEndian</c>
        ///         —— 这里逐字沿用同一条口径（先 <c>ToString</c> 再判子串），生成代码的字段级切序
        ///         因此与引擎逐字节一致。
        ///     </para>
        ///     <para>
        ///         形参是 <c>object?</c>：语料里的序表达式常常是条件式（<c>… ? "BIG_ENDIAN" : "LITTLE_ENDIAN"</c>），
        ///         生成代码里它的静态类型是 <c>object</c>。字符串实参是引用转换，不产生分配。
        ///         用它的是「序是运行期值」的语料（dcerpc 的 <c>batchSet byteOrder='integerEncoding == … ? …'</c>）。
        ///     </para>
        /// </remarks>
        public static Runtime.ByteOrder ParseByteOrder(object? order)
        {
            string text = order as string ?? order?.ToString() ?? string.Empty;
            return text.Contains("LITTLE", StringComparison.Ordinal)
                ? Runtime.ByteOrder.LittleEndian
                : Runtime.ByteOrder.BigEndian;
        }

        /// <summary>
        ///     <c>[virtual]</c> 复述字段值时的名字回退：值为 null ⇒ 字段名（引擎求值器对「已声明但没值」
        ///     的标识符同口径）。
        /// </summary>
        public static object? NameFallback(object? value, string name) => value ?? name;

        /// <summary>
        ///     字典取值；缺失/为 null 时返回**字段名自己的字符串** —— 引擎求值器对「已声明但没值」的
        ///     标识符就是这条回退（<c>[virtual]</c> 复述字段值的场景）。
        /// </summary>
        public static object? GetOrName(Dictionary<string, object>? values, string name) =>
            values is not null && values.TryGetValue(name, out object? value) && value is not null ? value : name;

        /// <summary>
        ///     字典取值；缺失返回 <c>null</c>。**只用于「键在不在」这类存在性判断**（例如 simple 字段缺失即不写）；
        ///     表达式求值里的标识符取值必须走 <see cref="GetOrNameWhenMissing" /> ——
        ///     引擎对「未提供的字段」给的是字段名字符串，不是 <c>null</c>。
        /// </summary>
        public static object? Get(Dictionary<string, object> values, string name) =>
            values.TryGetValue(name, out object? value) ? value : null;

        /// <summary>
        ///     字典取值；**键缺失时返回字段名自己的字符串**。引擎求值器的标识符解析是三段口径
        ///     （本地变量 → values → 名字字符串，<c>MSpecExpressionEvaluator.EvaluateIdentifier</c>），
        ///     编码/长度走查方向「未提供的字段」在引擎侧拿到的就是这个名字串 —— 不是 <c>null</c>。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         与 <see cref="GetOrName" /> 的差别：本方法**只在键缺失时**回退。
        ///         键存在而值为 <c>null</c> 时原样返回 <c>null</c>（引擎
        ///         <c>MergeVariablesSerializeWithValues</c> 会把调用方显式给的 <c>null</c> 原样合并进
        ///         变量表，因此「显式 null」与「没给」在引擎里是两回事）。<c>[virtual]</c> 复述字段值的
        ///         场景要的是「null 也回退」，那条走 <see cref="GetOrName" />。
        ///     </para>
        ///     <para>
        ///         🔴 为什么要照搬这个名字串而不是直接抛：数值上下文（<c>'stringLength*8'</c>）会在
        ///         <see cref="ToDouble" /> / <see cref="ToLong" /> 上炸 <see cref="System.FormatException" />
        ///         （异常消息里正是这个字段名）—— 与引擎 **同一个失败点、同一条消息**；而
        ///         <c>x == null</c> 这类非数值比较在引擎里是「名字串 ≠ null」，编译式若提前抛就会
        ///         比引擎多失败一次（通道分歧）。
        ///     </para>
        /// </remarks>
        public static object? GetOrNameWhenMissing(Dictionary<string, object> values, string name) =>
            values.TryGetValue(name, out object? value) ? value : name;

        /// <summary>字典里取子字典（复杂字段）；缺失/类型不符返回 <c>null</c>。</summary>
        public static Dictionary<string, object>? GetDict(Dictionary<string, object> values, string name) =>
            values.TryGetValue(name, out object? value) ? value as Dictionary<string, object> : null;

        /// <summary>
        ///     解码方向的字典（<c>Dictionary&lt;string, object?&gt;</c>，<c>Dec_</c> 的返回类型）→
        ///     编码方向的字典（<c>Dictionary&lt;string, object&gt;</c>，<c>Enc_</c> / <c>Len_</c> 的形参）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         两者是**同一个运行时类型**，差别只在可空性注解：解码产物里「未提供」的字段值就是
        ///         <c>null</c>，编码/长度侧按同一批键取值。跨方向喂值（解码中算「刚解出来的块」的结构长度，
        ///         如 <c>CEMI('totalLength - (6 + dataBlock.lengthInBytes)')</c>）若直接传，
        ///         生成代码会报 CS8620 —— 纯注解差异却破「0 警告」门禁，故在此显式过桥一次。
        ///     </para>
        ///     <para>
        ///         实参为 <c>null</c> 时返回 <c>null</c>（<c>Len_</c> 的形参本身可空 ⇒ 语义不变）；
        ///         引用类型转换零分配、零装箱。
        ///     </para>
        /// </remarks>
        public static Dictionary<string, object>? AsValues(Dictionary<string, object?>? values) =>
            values is null ? null : (Dictionary<string, object>)(object)values;

        /// <summary>取字符串值（判别参数、<c>_type</c> 等）；缺失返回空串。</summary>
        public static string GetString(Dictionary<string, object>? values, string name)
        {
            if (values is null || !values.TryGetValue(name, out object? value) || value is null)
            {
                return string.Empty;
            }

            return value.ToString() ?? string.Empty;
        }

        /// <summary>取布尔值（判别参数）；缺失返回 false。</summary>
        public static bool GetBool(Dictionary<string, object>? values, string name) =>
            values is not null && values.TryGetValue(name, out object? value) && Runtime.MSpecExpressionEvaluator.ToBool(value);

        /// <summary><c>COUNT(x)</c> —— 与 <see cref="Runtime.MSpecExpressionEvaluator" /> 的计数口径一致。</summary>
        public static long Count(object? value)
        {
            return value switch
            {
                null => 0L,
                List<object?> list => list.Count,
                byte[] bytes => bytes.Length,
                System.Collections.ICollection collection => collection.Count,
                System.Collections.IEnumerable enumerable => CountEnumerable(enumerable),
                _ => 0L
            };
        }

        /// <summary>
        ///     终止符扫描数组的**计数代理**（编译式成帧探针用）：探针不物化数组元素，
        ///     但语料里的 <c>COUNT(body)</c> 仍要拿到扫描到的元素个数 —— 用一个只回答
        ///     <see cref="System.Collections.ICollection.Count" /> 的轻量代理，避免为
        ///     一个计数把整段字节装箱成 <c>List&lt;object?&gt;</c>。
        /// </summary>
        public static object CountProxyOf(long count) => new CountProxy(count);

        private sealed class CountProxy : System.Collections.ICollection
        {
            public CountProxy(long count) => Count = (int)count;

            public int Count { get; }

            public bool IsSynchronized => false;

            public object SyncRoot { get; } = new();

            public void CopyTo(Array array, int index) => throw new NotSupportedException("count proxy is not copyable");

            public System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException("count proxy is not enumerable");
        }

        private static long CountEnumerable(System.Collections.IEnumerable enumerable)
        {
            long count = 0;
            System.Collections.IEnumerator enumerator = enumerable.GetEnumerator();
            try
            {
                while (enumerator.MoveNext())
                {
                    count++;
                }
            }
            finally
            {
                (enumerator as IDisposable)?.Dispose();
            }

            return count;
        }

        /// <summary>
        ///     位宽 → 字节（<c>ceil(bits / 8)</c>）—— 引擎 <c>ComputeLengthInBytes</c> 的换算口径
        ///     （<c>(bits + 7) / 8</c>），<c>X.lengthInBytes</c> 与 <c>ARRAY_SIZE_IN_BYTES</c> 共用。
        /// </summary>
        public static long ToBytes(long bits) => (bits + 7) / 8;

        /// <summary>
        ///     定宽 ASCII 字面量的**零分配**比较（成帧探针专用）：直接按字节比，不把线上字节读成
        ///     <c>string</c>。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         引擎/解码路径的 <c>[const string N "…"]</c> 是「读成 UTF-8 字符串再比值」；
        ///         在成帧探针里这条路径每帧分配一个字符串（FINS 的 <c>"FINS"</c> magic = 32 B），
        ///         把直读通道的「0 B」门限顶穿。语料里的 const magic 都是纯 ASCII、
        ///         字面量长度恰等于字段宽度，因此按字节比与逐字符比等价。
        ///     </para>
        ///     <para>
        ///     🔴 只在**生成期可证**等价时才由发射器选用：字面量必须是纯 ASCII（&lt; 0x80）、
        ///     非空、无 NUL、且 UTF-8 字节数恰等于 <c>N/8</c>。其余形状仍走原来的字符串读路径。
        ///     </para>
        /// </remarks>
        /// <param name="actual">线上读到的定宽字节（UTF-8 编码的定宽字符串）。</param>
        /// <param name="literal">期望的 ASCII 字面量。</param>
        /// <returns>字节序列是否与字面量的 UTF-8 编码逐字节相同。</returns>
        public static bool MatchesAsciiLiteral(ReadOnlySpan<byte> actual, string literal)
        {
            if (actual.Length != literal.Length)
            {
                return false;
            }

            for (int index = 0; index < literal.Length; index++)
            {
                if (actual[index] != (byte)literal[index])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     把 <c>[virtual]</c> 求值结果按语料**声明位宽**收敛成整数装箱值（声明位宽是权威）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语料的 <c>int N</c> / <c>uint N</c> 是有语义的：删掉运行期引擎后，编译式通道的装箱类型
        ///         就是**对外类型契约**。表达式自身在 <c>long</c>/<c>double</c> 口径里求值（避免逐操作溢出
        ///         判断复杂化），但写进解码结果的装箱值必须过这一道收敛：
        ///         <c>≤8 → sbyte/byte</c>、<c>≤16 → short/ushort</c>、<c>≤32 → int/uint</c>、<c>≤64 → long/ulong</c>。
        ///         收敛是 <c>unchecked</c>（越界按位截断），与上游生成码把表达式直接赋给窄字段的语义一致。
        ///     </para>
        ///     <para>
        ///         🔴 非数值原样返回：语料里「标识符解析落到字面名字」的路径（缺字段 ⇒ 名字字符串）与
        ///         枚举成员名分支都从这里过。在这里强转会把「编码期 fail-loud」提前成解码期
        ///         <see cref="System.FormatException" />（失败点会挪位）。
        ///         <see langword="bool" /> 按 mspec 数值口径折成 1/0 再收敛。
        ///     </para>
        /// </remarks>
        /// <param name="value">表达式求值结果（任意装箱值）。</param>
        /// <param name="bits">语料声明的位宽（<c>int N</c> / <c>uint N</c> 的 N）。</param>
        /// <param name="unsigned">语料声明的是否为 <c>uint</c>。</param>
        public static object? DeclareInteger(object? value, int bits, bool unsigned)
        {
            if (value is null || value is string)
            {
                return value;
            }

            long raw = value is bool flag ? (flag ? 1L : 0L) : Runtime.MSpecExpressionEvaluator.ToLong(value);

            // 🔴 每个分支都必须显式 `(object)` 装箱：混合臂（sbyte/short/int/long）的 switch 表达式
            //    会先求出**自然公共类型** `long`，再装箱 —— 那正好把本方法的唯一作用抹掉（实测：
            //    所有字段都退化成 Int64，比不修还糟）。三元表达式同理（float/double ⇒ double）。
            if (unsigned)
            {
                return bits switch
                {
                    <= 8 => (object)unchecked((byte)raw),
                    <= 16 => (object)unchecked((ushort)raw),
                    <= 32 => (object)unchecked((uint)raw),
                    _ => (object)unchecked((ulong)raw)
                };
            }

            return bits switch
            {
                <= 8 => (object)unchecked((sbyte)raw),
                <= 16 => (object)unchecked((short)raw),
                <= 32 => (object)unchecked((int)raw),
                _ => (object)raw
            };
        }

        /// <summary>
        ///     把 <c>[virtual]</c> 求值结果按语料声明位宽收敛成浮点装箱值（声明位宽是权威）。
        /// </summary>
        /// <remarks>
        ///     <c>float 32</c> ⇒ <see cref="float" />（**不是** <see cref="double" />），<c>float 64</c> ⇒
        ///     <see cref="double" />。非数值（名字字符串 / <see langword="null" />）原样返回，理由同
        ///     <see cref="DeclareInteger" />。
        /// </remarks>
        /// <param name="value">表达式求值结果（任意装箱值）。</param>
        /// <param name="bits">语料声明的位宽（32 或 64）。</param>
        public static object? DeclareFloat(object? value, int bits)
        {
            if (value is null || value is string)
            {
                return value;
            }

            double raw = value is bool flag ? (flag ? 1.0 : 0.0) : Runtime.MSpecExpressionEvaluator.ToDouble(value);
            // `(object)` 与整数侧同理由：`float : double` 两支的自然公共类型是 double。
            return bits <= 32 ? (object)unchecked((float)raw) : (object)raw;
        }

        /// <summary>
        ///     值比较 —— 与引擎 <c>ValuesMatch</c> 逐条对齐（字符串↔布尔/数字、十六进制字面量、
        ///     数值容差 0.0001）。判别值匹配、<c>[const]</c> 校验、校验和比对都走这里。
        /// </summary>
        public static bool ValuesMatch(object? expected, object? actual)
        {
            if (expected is null && actual is null)
            {
                return true;
            }

            if (expected is null || actual is null)
            {
                return false;
            }

            if (expected is string expectedStr && actual is string actualStr)
            {
                return string.Equals(expectedStr, actualStr, StringComparison.Ordinal);
            }

            if (expected is bool expectedBool && actual is bool actualBool)
            {
                return expectedBool == actualBool;
            }

            if (expected is string expectedString)
            {
                if (actual is bool actualBoolValue)
                {
                    if (string.Equals(expectedString, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        return actualBoolValue;
                    }

                    if (string.Equals(expectedString, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        return !actualBoolValue;
                    }
                }

                double actualNum;
                try
                {
                    actualNum = Runtime.MSpecExpressionEvaluator.ToDouble(actual);
                }
                catch
                {
                    return false;
                }

                if (expectedString.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    if (long.TryParse(expectedString.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out long hexValue))
                    {
                        return Math.Abs(actualNum - hexValue) < 0.0001;
                    }
                }

                if (long.TryParse(expectedString, out long decValue))
                {
                    return Math.Abs(actualNum - decValue) < 0.0001;
                }

                return false;
            }

            double expectedNum = Runtime.MSpecExpressionEvaluator.ToDouble(expected);
            double finalActualNum = Runtime.MSpecExpressionEvaluator.ToDouble(actual);
            return Math.Abs(expectedNum - finalActualNum) < 0.0001;
        }

        /// <summary>
        ///     等值比较 —— 与引擎 <c>EvaluateBinary</c> 的 ==/!= 同口径：
        ///     两侧都是字符串按 ordinal、都是 bool 按值、其余按 <see cref="Runtime.MSpecExpressionEvaluator.ToDouble" /> 精确比较。
        /// </summary>
        public static bool EqualsValue(object? left, object? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            if (left is string leftString && right is string rightString)
            {
                return string.Equals(leftString, rightString, StringComparison.Ordinal);
            }

            if (left is bool leftBool && right is bool rightBool)
            {
                return leftBool == rightBool;
            }

            return Runtime.MSpecExpressionEvaluator.ToDouble(left) == Runtime.MSpecExpressionEvaluator.ToDouble(right);
        }

        /// <summary>值 → 字符串（引擎 <c>value?.ToString() ?? ""</c> 的同口径）。</summary>
        public static string AsString(object? value) => value?.ToString() ?? string.Empty;

        /// <summary><c>STR_LEN(x)</c> —— 字符数（上游 <c>StaticHelper.STR_LEN</c> 口径：null → 0）。</summary>
        public static long StrLen(object? value) => value switch
        {
            null => 0L,
            string s => s.Length,
            _ => value.ToString()?.Length ?? 0
        };

        /// <summary>
        ///     当前线程处于多少层 <c>[optional]</c> 解析子树内 —— 引擎
        ///     <c>ParseContext.OptionalValidationDepth</c> 的编译式对应物。
        /// </summary>
        /// <remarks>
        ///     必须是**运行期**状态而不是发射期常量：optional 的子树常常跨方法
        ///     （<c>[optional Alpha alpha]</c> → <c>Dec_Alpha</c> 内部的 <c>[validation shouldFail=false]</c>），
        ///     发射期看不到那条嵌套。每层 optional 用 <c>try/finally</c> 配对进出，
        ///     与引擎的 <c>++/--</c> 同构。
        /// </remarks>
        [ThreadStatic]
        private static int t_optionalDepth;

        /// <summary>进入一层 <c>[optional]</c> 子树（与 <see cref="ExitOptionalSubtree" /> 成对）。</summary>
        public static void EnterOptionalSubtree() => t_optionalDepth++;

        /// <summary>离开一层 <c>[optional]</c> 子树。</summary>
        public static void ExitOptionalSubtree() => t_optionalDepth--;

        /// <summary>当前是否处在 <c>[optional]</c> 子树内（<c>[validation shouldFail=false]</c> 的求值判据）。</summary>
        public static bool OptionalValidationActive => t_optionalDepth > 0;

        /// <summary>
        ///     生成代码里 <c>Dec_&lt;Type&gt;</c> 的**最大嵌套层数**。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语料允许类型自引用（类型可嵌套自身），畸形或异协议字节
        ///         可以让可选字段判定永远成立且零字节推进 ⇒ 生成代码无限自递归。栈溢出在 .NET 不可捕获
        ///         （进程级崩溃），所以层数必须在上限处主动抛 <see cref="Runtime.MSpecNestingLimitException" />。
        ///     </para>
        ///     <para>
        ///         取值依据：合法帧的嵌套深度由**语料类型的包含关系**决定（数组是循环、不是递归），
        ///         任何家族都在个位数到十几个量级；64 层留足余量，而每层生成代码帧只有几百字节，
        ///         64 层远在默认 1 MiB 栈之内。真实帧若真超过 64 层，判「解析失败」也优于让宿主崩溃。
        ///     </para>
        /// </remarks>
        public const int MaxDecodeNestingDepth = 64;

        /// <summary>
        ///     当前线程的解码嵌套层数（<c>Dec_&lt;Type&gt;</c> 进入层数）—— 诊断/测试用。
        /// </summary>
        public static int DecodeNestingDepth => t_decodeNesting;

        /// <summary>
        ///     每层解码的类型名栈（超出上限时的诊断线索；只在 <see cref="MaxDecodeNestingDepth" /> 内保存）。
        /// </summary>
        [ThreadStatic]
        private static string[]? t_decodeNestingTrace;

        [ThreadStatic]
        private static int t_decodeNesting;

        /// <summary>
        ///     进入一层 <c>Dec_&lt;Type&gt;</c>（与 <see cref="ExitTypeDecode" /> 成对，必须放在 <c>try/finally</c> 里）。
        /// </summary>
        /// <remarks>
        ///     🔴 计数在**抛之前**不落增量（先判上限、后自增）：上限处的调用直接抛，不会留下
        ///     「+1 但永远没有对应 -1」的失衡 ⇒ 同一线程后续帧的起始层数仍是 0，不会被一次
        ///     畸形帧永久污染。已经进入的各层由各自的 <c>finally</c> 逐层减回。
        /// </remarks>
        /// <param name="typeName">语料类型名。</param>
        /// <exception cref="Runtime.MSpecNestingLimitException">超过 <see cref="MaxDecodeNestingDepth" /> 层。</exception>
        public static void EnterTypeDecode(string typeName)
        {
            if (t_decodeNesting >= MaxDecodeNestingDepth)
            {
                throw new Runtime.MSpecNestingLimitException(typeName, MaxDecodeNestingDepth);
            }

            if (t_decodeNestingTrace is null)
            {
                t_decodeNestingTrace = new string[MaxDecodeNestingDepth];
            }

            t_decodeNestingTrace[t_decodeNesting] = typeName;
            t_decodeNesting++;
        }

        /// <summary>离开一层 <c>Dec_&lt;Type&gt;</c>（<see cref="EnterTypeDecode" /> 的配对出口）。</summary>
        public static void ExitTypeDecode()
        {
            if (t_decodeNesting > 0)
            {
                t_decodeNesting--;
                t_decodeNestingTrace![t_decodeNesting] = string.Empty;
            }
        }


        /// <summary>
        ///     <c>STATIC_CALL(name, …)</c> —— 与引擎同：无处理器时返回 <c>null</c>（不抛）。
        /// </summary>
        public static object? StaticCall(Func<string, object?[], object?>? handler, string name, object?[] args) =>
            handler?.Invoke(name, args);

        /// <summary>
        ///     成帧探针的 <c>STATIC_CALL(name, readBuffer, …)</c> —— 走 span 通道（零分配）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         🔴 缺处理器时**显式抛** <see cref="NotSupportedException" />（生成代码的探针壳把它映射成
        ///         失步）：这条通道算的就是 <c>count</c>，猜出来的计数会切出错误的帧 —— 绝不能像
        ///         <see cref="StaticCall" /> 那样静默返回 <c>null</c>／0。
        ///     </para>
        ///     <para>
        ///         处理器抛出的 <see cref="Runtime.MSpecBufferUnderrunException" /> 原样上抛：探针壳把它
        ///         映射成 <see cref="FrameFraming.NeedMoreData" />，与引擎通道的口径一致。
        ///     </para>
        /// </remarks>
        public static long ProbeStaticCall(
            MSpecCompiledProbeStaticCall? handler,
            string name,
            ReadOnlySpan<byte> buffer,
            int position,
            int typeStart,
            ReadOnlySpan<long> arguments)
        {
            if (handler is null)
            {
                throw new NotSupportedException(
                    $"STATIC_CALL '{name}' in a frame-length expression needs a compiled probe static-call handler " +
                    "(override MSpecProtocolCodec.CompiledProbeStaticCall in the family codec)");
            }

            return handler(name, buffer, position, typeStart, arguments);
        }

        // ============================================================
        // 处理器上下文桥（[manual] / [manualArray] / terminated / validation）
        // ============================================================

        /// <summary>
        ///     在编译式游标的位置上建一个**引擎 <see cref="Runtime.ParseContext" /> 视图**。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         为什么必须桥：语料把 <c>readBuffer</c> 交给 <c>STATIC_CALL</c> 处理器，而处理器的
        ///         形参类型是引擎的 <see cref="Runtime.ParseContext" />（一个类，静态 helper 回调
        ///         接受只读 span 并返回它）。生成代码的游标是
        ///         <c>ref struct</c>，无法装箱 —— 只能为这一次字段求值重建一个同窗口的上下文，
        ///         处理器照旧执行，位置回写后立刻丢弃。这是**语义桥**，不是解释执行：
        ///
        ///         除该字段本身外没有任何字段经过引擎。
        ///     </para>
        ///     <para>
        ///         本上下文把<b>当前游标</b>当起点（<c>Position = StartPosition = position</c>）：
        ///         <c>[peek]</c> 按「当前读位置 + offset」定锚，与引擎
        ///         <c>DecodePeekField</c> 逐值一致；terminated 谓词的 <c>typeStart</c> 取
        ///         <c>CurrentTypeStart</c>（无类型作用域时退化为 <c>StartPosition</c>）。
        ///     </para>
        ///     <para>
        ///         🔴 <paramref name="bitPosition" /> 必须由调用方原样交出（<c>r.BitPosition</c>）：
        ///         引擎的 <c>readBuffer</c> 是**活上下文**，它的位偏移是跨字段累积的
        ///         （<c>[manual uint 10 x]</c> 之后紧跟 <c>uint 22</c>）。
        ///         桥若只带字节游标，处理器就以为停在字节边界 —— 解码侧把后续 22 bit 从下一个
        ///         整字节重读（<c>61</c> 读成 <c>15</c>），编码侧则整段重起（4 字节编成 5 字节）。
        ///     </para>
        /// </remarks>
        /// <param name="buffer">整帧窗口（<c>readBuffer</c> 的字节视图）。</param>
        /// <param name="position">当前字节游标（下一未消费字节）。</param>
        /// <param name="bitPosition">该字节内已消费位数（0–7，MSB-first；引擎 <c>ParseContext.BitPosition</c>）。</param>
        /// <param name="byteOrder">当前字段作用域的字节序。</param>
        public static Runtime.ParseContext CreateParseContext(
            ReadOnlyMemory<byte> buffer, int position, int bitPosition, Runtime.ByteOrder byteOrder)
        {
            Runtime.ParseContext context = new(buffer, position)
            {
                ByteOrder = byteOrder
            };
            context.Seek(position, bitPosition);
            return context;
        }

        /// <summary>建一个空的写上下文（<c>[manual]</c> 编码方向：处理器把位写进去，随后按**位数**拷进写缓冲）。</summary>
        /// <remarks>
        ///     上下文从位 0 起（与改前的字节语义一致，处理器看到的 <c>Position</c> 仍是「本字段已写字节数」），
        ///     位偏移由 <see cref="WriteSerializeContext" /> 在搬移时对齐到父缓冲 —— 处理器因此不需要知道
        ///     自己在帧里的绝对位偏移，也不会因为父缓冲停在半字节而写出错位字节。
        /// </remarks>
        public static Runtime.SerializeContext CreateSerializeContext(Runtime.ByteOrder byteOrder)
        {
            Runtime.SerializeContext context = new()
            {
                ByteOrder = byteOrder
            };
            return context;
        }

        /// <summary>
        ///     把 <c>[manual]</c> 处理器写进上下文的**位流**追加到生成代码的写缓冲（编码方向的位偏移传递）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         引擎 <c>EncodeManualField</c> 把**活的**父 <see cref="Runtime.SerializeContext" /> 交给处理器，
        ///         位偏移因此天然累积；编译式通道的处理上下文是独立的（处理器形参是类，生成代码的写缓冲是
        ///         结构），所以必须按<b>位数</b>而不是字节数搬移：只取上下文真正写出的
        ///         <see cref="Runtime.SerializeContext.BitLength" /> 位，落到父缓冲的当前位偏移上。
        ///     </para>
        ///     <para>
        ///         🔴 旧实现按 <c>WireSnapshot()</c> 整字节搬运（<c>ceil(bits/8)</c> 含补齐半字节）：
        ///         `[manual]` 写 10 bit 后父缓冲凭空多出 6 个 0 位，后续 <c>uint 22</c> 再从字节边界起写
        ///         —— 该结构因此编出 5 字节（应为 4）。整字节搬运只在「字段恰好整字节」时与引擎等价。
        ///     </para>
        /// </remarks>
        /// <param name="writer">父写缓冲（可以停在半字节上）。</param>
        /// <param name="context">处理器写过的上下文（从位 0 起）。</param>
        public static void WriteSerializeContext(MSpecCompiledWriter writer, Runtime.SerializeContext context) =>
            writer.WriteBitsFrom(context.WireSnapshot(), context.BitLength);

        /// <summary>读上下文变量（<c>[manual]</c> 的 <c>_type.encoding</c> 一类注入键）。</summary>
        public static object? GetVariable(Runtime.ParseContext context, string name) => context.GetVariable(name);

        /// <summary>读写上下文变量（编码方向的 <c>_type.encoding</c> 注入键）。</summary>
        public static object? GetVariable(Runtime.SerializeContext context, string name) =>
            context.Variables.TryGetValue(name, out object? value) ? value : null;

        /// <summary>
        ///     <c>nullBytesHex</c> 标记探测 —— 引擎 <c>ConsumeIfNullMarker</c>：位置处逐字节相等即
        ///     **消费**标记并回答 true（字段缺失），否则不动游标。
        /// </summary>
        public static bool MatchesNullMarker(ref MSpecCompiledReader reader, byte[] marker)
        {
            if (marker.Length == 0 || reader.Position + marker.Length > reader.Buffer.Length)
            {
                return false;
            }

            for (int i = 0; i < marker.Length; i++)
            {
                if (reader.Buffer[reader.Position + i] != marker[i])
                {
                    return false;
                }
            }

            reader.Seek(reader.Position + marker.Length);
            return true;
        }

        /// <summary>写上下文变量（编码方向把 <c>_type.encoding</c> 注入给处理器）。</summary>
        public static void SetVariable(Runtime.SerializeContext context, string name, object? value)
        {
            context.Variables[name] = value!;
        }

        /// <summary>终止谓词的返回值 → 布尔（与引擎 <c>IsTerminationSignal</c> 同口径：null = 未终止）。</summary>
        public static bool IsTerminationSignal(object? value) => value switch
        {
            bool flag => flag,
            null => false,
            _ => Runtime.MSpecExpressionEvaluator.ToLong(value) != 0
        };

        // ============================================================
        // 帧面 stuff 原语（生成代码侧）
        // ============================================================

        /// <summary>
        ///     填充段终止符定位（生成代码侧）—— 逐字节与引擎
        ///     <c>历史引擎.FramePlane.IndexOfEscapedTerminator</c> 同一口径：
        ///     成对 <paramref name="escape" /> 是填充对（跳过两个，绝不可能是终止符）。
        /// </summary>
        /// <remarks>
        ///     实现委托 <see cref="Runtime.MSpecSegmentScan" /> —— 与引擎共用**同一份**扫描循环，
        ///     不在这里另写第二份（两套判据 = 成帧判对、解码判错）。
        /// </remarks>
        /// <param name="buffer">判定/解析窗口（长度即有效字节数）。</param>
        /// <param name="start">扫描起点。</param>
        /// <param name="escape">填充字节（语料 <c>stuff='0x10'</c>）。</param>
        /// <param name="terminator">终止字节序列（语料 <c>stuffTerminator='"10 03"'</c>）。</param>
        /// <returns>终止符首字节下标；未找到 -1。</returns>
        public static int IndexOfEscapedTerminator(ReadOnlySpan<byte> buffer, int start, byte escape, ReadOnlySpan<byte> terminator) =>
            Runtime.MSpecSegmentScan.IndexOfEscapedTerminator(buffer, start, escape, terminator);

        /// <summary>去填充（生成代码侧）—— 与引擎 <c>UnstuffSegment</c> 同一口径、同一实现。</summary>
        /// <param name="wire">线上字节段（不含终止符）。</param>
        /// <param name="escape">填充字节。</param>
        /// <returns>逻辑字节。</returns>
        public static byte[] UnstuffSegment(ReadOnlySpan<byte> wire, byte escape) =>
            Runtime.MSpecSegmentScan.UnstuffSegment(wire, escape);

        /// <summary>
        ///     填充段写侧（生成代码侧）—— 与引擎 <c>SerializeContext.WriteEscapedSegment</c> 逐字节同口径：
        ///     段必须字节对齐，逻辑字节 <paramref name="escape" /> 每出现一次，线上再补一个。
        /// </summary>
        /// <param name="writer">父写缓冲。</param>
        /// <param name="logical">已完成序列化的逻辑段字节。</param>
        /// <param name="escape">填充字节。</param>
        /// <exception cref="InvalidOperationException">父缓冲处于半字节状态（段是整字节产物，填充无定义）。</exception>
        public static void WriteEscapedSegment(MSpecCompiledWriter writer, ReadOnlySpan<byte> logical, byte escape)
        {
            if (writer.BitPosition != 0)
            {
                throw new InvalidOperationException(
                    "an escaped (stuffed) segment must start on a byte boundary: the enclosing type had "
                    + $"{writer.BitPosition} pending bit(s) when the segment began.");
            }

            for (int i = 0; i < logical.Length; i++)
            {
                writer.WriteByte(logical[i]);
                if (logical[i] == escape)
                {
                    writer.WriteByte(escape);
                }
            }
        }

        // ============================================================
        // 表达式的成员 / 索引访问（引擎 EvaluateFieldAccess / EvaluateArrayIndex 同口径）
        // ============================================================

        /// <summary>
        ///     字典成员取值（<c>parameter.parameterType</c>）：目标不是字典或键缺失 ⇒ <c>null</c>
        ///     （引擎 <c>EvaluateFieldAccess</c> 的 Dictionary 分支）。
        /// </summary>
        public static object? Member(object? target, string member) =>
            target is Dictionary<string, object> dictionary && dictionary.TryGetValue(member, out object? value)
                ? value
                : null;

        /// <summary><c>.length</c>：字符串按字符数、字节数组/集合按元素数（引擎同分支）。</summary>
        public static long MemberLength(object? target) => target switch
        {
            string text => text.Length,
            byte[] bytes => bytes.Length,
            System.Collections.ICollection collection => collection.Count,
            _ => 0L
        };

        /// <summary>数组下标访问（引擎 <c>EvaluateArrayIndex</c>）：越界/类型不符 ⇒ <c>null</c>。</summary>
        public static object? Index(object? target, long index)
        {
            if (index < 0)
            {
                return null;
            }

            switch (target)
            {
                case List<object?> list:
                    return index < list.Count ? list[(int)index] : null;
                case byte[] bytes:
                    return index < bytes.Length ? bytes[(int)index] : null;
                case System.Collections.IList items:
                    return index < items.Count ? items[(int)index] : null;
                default:
                    return null;
            }
        }


        /// <summary>
        ///     把一个字符串按 <paramref name="width" /> 字节 UTF-8 截断/零填充（文本型校验和回填用，
        ///     与引擎 <c>WriteString</c> 同口径）。
        /// </summary>
        public static byte[] ToFixedStringBytes(string value, int width)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value ?? string.Empty);
            byte[] padded = new byte[width];
            Array.Copy(bytes, padded, Math.Min(bytes.Length, width));
            return padded;
        }

        /// <summary>
        ///     把一个数值按 <paramref name="width" /> 字节、按字节序落成字节数组（延迟校验和回填用）。
        ///     与引擎 <c>WriteDataType</c> 的等宽写入同口径（超宽位截断）。
        /// </summary>
        public static byte[] ToFixedBytes(long value, int width, Runtime.ByteOrder byteOrder)
        {
            byte[] bytes = new byte[width];
            for (int i = 0; i < width; i++)
            {
                int shift = byteOrder == Runtime.ByteOrder.BigEndian ? (width - 1 - i) * 8 : i * 8;
                bytes[i] = (byte)((value >> shift) & 0xFF);
            }

            return bytes;
        }

        /// <summary>
        ///     解码方向校验和表达式的 <c>frame</c> 视图：整帧副本，**本字段自身占位清零**
        ///     （引擎 <c>EvaluateChecksumExpression</c> 逐字节同口径）。
        /// </summary>
        /// <remarks>
        ///     自身清零是两侧对称的关键：编码方向本字段此刻还是占位零字节，解码方向手上却是
        ///     线上真值；不清零就会出现「同一表达式在编码方向算出的和、解码方向永远不相等」
        ///     的自指陷阱。
        /// </remarks>
        /// <param name="buffer">解码缓冲（本帧窗口）。</param>
        /// <param name="ownOffset">校验和字段在本帧窗口内的字节偏移。</param>
        /// <param name="ownWidth">校验和字段的字节宽度。</param>
        /// <returns>整帧副本（本字段字节已清零）。</returns>
        public static byte[] ZeroedFrameSnapshot(ReadOnlySpan<byte> buffer, int ownOffset, int ownWidth)
        {
            byte[] frame = buffer.ToArray();
            int end = Math.Min(ownOffset + ownWidth, frame.Length);
            for (int i = Math.Max(ownOffset, 0); i < end; i++)
            {
                frame[i] = 0;
            }

            return frame;
        }

        /// <summary>
        ///     解码方向校验和表达式的 <c>wireBytes</c> 视图：线上原样字节（不清零）。
        /// </summary>
        /// <param name="buffer">解码缓冲（本帧窗口）。</param>
        /// <returns>整帧副本。</returns>
        public static byte[] WireSnapshot(ReadOnlySpan<byte> buffer) => buffer.ToArray();

        // 文本面（delimiter / subdecode）原语随文本平面整面剔除：UTF-8 定界符扫描
        // 没有 Modbus 消费者，留着就是一条「生成了也跑不通」的读写路径。
    }
}
