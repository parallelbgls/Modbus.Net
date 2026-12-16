using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Transport.MSpec.Ast;
using Transport.MSpec.CodeGen;
using Transport.MSpec.Compiled;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;
using Transport.MSpec.Tests.CodeGen;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    ///     「行内语料 → 编译式描述符」的测试侧入口：解析 → 发射 → Roslyn 编译 → 取描述符，全过程
    ///     在内存里完成（生成物不落盘）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         用途：语料语义类测试直接写 mspec 片段断言行为。运行期求值引擎删除后（编译式单轨），
    ///         这些断言必须落在**唯一剩下的实现**（生成代码）上，本类就是那条通道。
    ///     </para>
    ///     <para>
    ///         🔴 每个不同的（语料文本, 根类型名）只会发一次、编一次、注册一次：进程级注册表对同一个键
    ///         重复注册会抛，而测试会反复构造同一个门面。缓存键 = 语料文本指纹 + 根类型名。
    ///     </para>
    ///     <para>
    ///         🔴 发射器前门拒绝的形状（<c>MSPEC021</c>：字符串基枚举 / 枚举元素数组 / 未被消费的
    ///         <c>[virtual]</c> …）在这里表现为 <see cref="InvalidOperationException" /> —— 那是「该形状
    ///         不在编译式通道的承载面内」，调用方应判定该用例不可迁移，而不是绕过。
    ///     </para>
    /// </remarks>
    internal static class InlineCorpusHarness
    {
        private static readonly ConcurrentDictionary<string, MSpecCompiledCodecDescriptor> Cache = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, CompiledCorpus> Corpora = new(StringComparer.Ordinal);
        private static int _counter;

        /// <summary>
        ///     把一段 mspec 文本 + 根类型名编成编译式门面。
        /// </summary>
        /// <param name="mspecText">完整语料文本。</param>
        /// <param name="rootTypeName">根类型名（必须在该语料里定义）。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        /// <param name="defaultByteOrder">
        ///     codec 级默认字节序（原引擎构造器的第 3 个形参）。只有 <see cref="ByteOrder.LittleEndian" /> 会改写 AST
        ///     （给未声明 <c>byteOrder</c> 的顶层类型补一条属性），因为编译式类型级通道对无声明类型恒取
        ///     <c>BigEndian</c>。
        /// </param>
        public static CompiledCorpus For(
            string mspecText,
            string rootTypeName,
            Func<string, object?[], object?>? staticCallHandler = null,
            ByteOrder? defaultByteOrder = null) =>
            Corpus(mspecText, new[] { rootTypeName }, staticCallHandler, defaultByteOrder);

        /// <summary>
        ///     把一段 mspec 文本的**全部顶层类型**都当根发射，得到一个「任意类型名都能解 / 编」的门面。
        /// </summary>
        /// <remarks>
        ///     用途：语料语义类测试常常对同一份语料里的多个类型分别解码（<c>Decode("A", …)</c> /
        ///     <c>Decode("B", …)</c>）。引擎删除后这条「按类型名解」的通道只能由生成代码承担，而生成代码
        ///     的类型级通道（<c>DecodeType</c>/<c>EncodeType</c>）只覆盖**根可达**的类型 —— 把全部顶层类型
        ///     都声明成根，可达集合就是整份语料。
        /// </remarks>
        /// <param name="mspecText">完整语料文本。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        /// <param name="defaultByteOrder">codec 级默认字节序，可为 null（= BigEndian）。</param>
        public static CompiledCorpus ForAllTypes(
            string mspecText,
            Func<string, object?[], object?>? staticCallHandler = null,
            ByteOrder? defaultByteOrder = null) =>
            CorpusAllTypes(mspecText, staticCallHandler, defaultByteOrder);

        /// <summary>同上，直接吃已解析的 AST（调用方自己 parse 时用；不走缓存）。</summary>
        /// <param name="file">已解析语料。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        /// <param name="defaultByteOrder">codec 级默认字节序，可为 null（= BigEndian）。</param>
        public static CompiledCorpus ForAllTypes(
            MSpecFile file,
            Func<string, object?[], object?>? staticCallHandler = null,
            ByteOrder? defaultByteOrder = null)
        {
            ArgumentNullException.ThrowIfNull(file);
            ApplyDefaultByteOrder(file, defaultByteOrder);
            return Build(file, TopLevelTypeNames(file), staticCallHandler);
        }

        /// <summary>
        ///     把一段 mspec 文本的指定根发射成门面（单根，可达集合 = 该根可达）。
        /// </summary>
        /// <param name="mspecText">完整语料文本。</param>
        /// <param name="rootTypeName">根类型名。</param>
        /// <param name="staticCallHandler">语料 <c>STATIC_CALL</c> 处理器，可为 null。</param>
        public static CompiledCorpus ForRoot(string mspecText, string rootTypeName, Func<string, object?[], object?>? staticCallHandler = null) =>
            For(mspecText, rootTypeName, staticCallHandler);

        /// <summary>同上，只取描述符（需要 <c>MSpecCompiledCodecDescriptor</c> 本体时用）。</summary>
        public static MSpecCompiledCodecDescriptor Descriptor(
            string mspecText,
            string rootTypeName,
            ByteOrder? defaultByteOrder = null)
        {
            ArgumentNullException.ThrowIfNull(mspecText);
            ArgumentNullException.ThrowIfNull(rootTypeName);

            string fingerprint = Fingerprint(mspecText, rootTypeName, defaultByteOrder);
            return Cache.GetOrAdd(fingerprint, _ =>
            {
                MSpecFile file = new MSpecParser().Parse(mspecText);
                ApplyDefaultByteOrder(file, defaultByteOrder);
                return Build(file, new[] { rootTypeName }, null).Descriptor;
            });
        }

        /// <summary>全部顶层类型都当根的发射（见 <see cref="ForAllTypes(string, Func{string, object[], object}, ByteOrder?)" />）。</summary>
        public static MSpecCompiledCodecDescriptor DescriptorForAllTypes(
            string mspecText,
            ByteOrder? defaultByteOrder = null)
        {
            ArgumentNullException.ThrowIfNull(mspecText);

            string fingerprint = Fingerprint(mspecText, "ALL", defaultByteOrder);
            return Cache.GetOrAdd(fingerprint, _ =>
            {
                MSpecFile file = new MSpecParser().Parse(mspecText);
                ApplyDefaultByteOrder(file, defaultByteOrder);
                return Build(file, TopLevelTypeNames(file), null).Descriptor;
            });
        }

        /// <summary>
        ///     把一段语料按**产品 codec 的注册键**（缺省 = 根类型名）登记进进程级编译式注册表，
        ///     返回该根的描述符。幂等：同一（语料, 键）只登记一次。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         为什么需要它：<see cref="MSpecProtocolCodec" /> 的两条入口（<c>Encode</c> /
        ///         <c>Decode</c>）在终端态只走生成代码 —— 语料用 content 构造器内联给出时，进程里没有任何
        ///         描述符，两条入口都会 fail-loud（<c>Decode</c> 把异常收成 <c>IsSuccess=false</c>）。
        ///         那会让「映射表 / 内存入口」这类**产品面**用例变成恒真的空断言。登记后它们才真正跑到生成代码上。
        ///     </para>
        ///     <para>
        ///         🔴 注册表是进程级的、同键重复注册会抛 ⇒ 这里先查缓存再登记，且整段在锁内完成
        ///         （xUnit 并行跑不同测试类时，两个类可能同时首解析同一份语料）。
        ///     </para>
        /// </remarks>
        public static MSpecCompiledCodecDescriptor RegisterForCodec(
            string mspecText,
            string rootTypeName,
            string? codecKey = null)
        {
            ArgumentNullException.ThrowIfNull(mspecText);
            ArgumentNullException.ThrowIfNull(rootTypeName);

            string key = string.IsNullOrWhiteSpace(codecKey) ? rootTypeName : codecKey!;
            string fingerprint = Fingerprint(mspecText, "codec:" + key, null);
            lock (RegisterGate)
            {
                if (Cache.TryGetValue(fingerprint, out MSpecCompiledCodecDescriptor? cached))
                {
                    return cached;
                }

                MSpecFile file = new MSpecParser().Parse(mspecText);
                CompiledCorpus corpus = Build(file, new[] { rootTypeName }, null, key);

                // 🔴 生成代码自带 [ModuleInitializer]，编译产物一装载就已经用同一个键登记过了
                // （Build 里的 assembly.GetType 触发）。这里只在「键还没人占」时补登记，绝不重复注册。
                if (!MSpecCompiledCodecs.TryGetCodec(key, out _))
                {
                    MSpecCompiledCodecs.Register(corpus.Descriptor);
                }

                Cache[fingerprint] = corpus.Descriptor;
                return corpus.Descriptor;
            }
        }

        /// <summary>登记串行化闸（注册表同键重复注册会抛，见 <see cref="RegisterForCodec" />）。</summary>
        private static readonly object RegisterGate = new();

        private static string Fingerprint(string mspecText, string rootKey, ByteOrder? defaultByteOrder, Func<string, object?[], object?>? staticCallHandler = null) =>
            ((uint)mspecText.GetHashCode()).ToString("X8", CultureInfo.InvariantCulture)
            + "|" + mspecText.Length.ToString(CultureInfo.InvariantCulture)
            + "|" + (defaultByteOrder?.ToString() ?? "default")
            + "|" + HandlerTag(staticCallHandler)
            + "|" + rootKey;

        /// <summary>
        ///     STATIC_CALL 处理器标签 —— 缓存键必须区分「无处理器」与「有处理器」，否则同一份语料
        ///     先按 <c>null</c> 建过门面后，后一个带处理器的用例会拿到**没有接线**的那份
        ///     （manual 字段读成 null、terminated 数组判失步，症状与被测行为毫不相关）。
        /// </summary>
        /// <remarks>
        ///     🔴 粒度只到「有无 + 处理器所在方法名」：同一方法内两个**不同闭包**配同一份语料文本
        ///     仍会共用一个门面。写新用例时要么不同语料文本，要么不同处理器方法名。
        /// </remarks>
        private static string HandlerTag(Func<string, object?[], object?>? staticCallHandler) =>
            staticCallHandler is null ? "-" : "H:" + staticCallHandler.Method.Name;

        /// <summary>
        ///     把小端默认序写进 AST（等价于原引擎构造器 <c>defaultByteOrder</c> 对**未声明**序的类型的效果）。
        /// </summary>
        private static void ApplyDefaultByteOrder(MSpecFile file, ByteOrder? defaultByteOrder)
        {
            if (defaultByteOrder != ByteOrder.LittleEndian)
            {
                return;
            }

            foreach (ComplexTypeDefinition type in file.Types)
            {
                if (type is EnumDefinition)
                {
                    continue;
                }

                bool declared = type.Attributes.Any(attribute =>
                    string.Equals(attribute.Name, "byteOrder", StringComparison.Ordinal));
                if (declared)
                {
                    continue;
                }

                type.Attributes.Add(new Transport.MSpec.Ast.Attribute
                {
                    Name = "byteOrder",
                    Value = new LiteralExpression { Value = "LITTLE_ENDIAN", Kind = LiteralKind.String },
                });
            }
        }

        private static string[] TopLevelTypeNames(MSpecFile file) =>
            file.Types.Where(type => type is not EnumDefinition).Select(type => type.Name).ToArray();

        private static CompiledCorpus Corpus(
            string mspecText,
            string[] rootTypeNames,
            Func<string, object?[], object?>? staticCallHandler,
            ByteOrder? defaultByteOrder)
        {
            ArgumentNullException.ThrowIfNull(mspecText);
            string fingerprint = Fingerprint(mspecText, string.Join(",", rootTypeNames), defaultByteOrder, staticCallHandler);
            Cache.GetOrAdd(fingerprint, _ =>
            {
                MSpecFile parsed = new MSpecParser().Parse(mspecText);
                ApplyDefaultByteOrder(parsed, defaultByteOrder);
                Corpora[fingerprint] = Build(parsed, rootTypeNames, staticCallHandler);
                return Corpora[fingerprint].Descriptor;
            });
            return Corpora[fingerprint];
        }

        private static CompiledCorpus CorpusAllTypes(
            string mspecText,
            Func<string, object?[], object?>? staticCallHandler,
            ByteOrder? defaultByteOrder)
        {
            ArgumentNullException.ThrowIfNull(mspecText);
            string fingerprint = Fingerprint(mspecText, "ALL", defaultByteOrder, staticCallHandler);
            Cache.GetOrAdd(fingerprint, _ =>
            {
                MSpecFile parsed = new MSpecParser().Parse(mspecText);
                ApplyDefaultByteOrder(parsed, defaultByteOrder);
                Corpora[fingerprint] = Build(parsed, TopLevelTypeNames(parsed), staticCallHandler);
                return Corpora[fingerprint].Descriptor;
            });
            return Corpora[fingerprint];
        }

        private static CompiledCorpus Build(
            MSpecFile file,
            IReadOnlyList<string> rootTypeNames,
            Func<string, object?[], object?>? staticCallHandler,
            string? singleRootKey = null)
        {
            int index = Interlocked.Increment(ref _counter);

            MSpecCompiledRequest request = new()
            {
                Namespace = "Transport.MSpec.Tests.Runtime.Emitted",
                ClassName = "InlineCorpus" + index.ToString(CultureInfo.InvariantCulture),
                RootTypeName = rootTypeNames[0],
            };
            foreach (string rootTypeName in rootTypeNames)
            {
                request.RootTypeNames.Add(rootTypeName);
                request.RootKeys[rootTypeName] = singleRootKey ?? ("inline." + index.ToString(CultureInfo.InvariantCulture) + "." + rootTypeName);
            }

            MSpecCompiledEmission emission = MSpecCompiledEmitter.Emit(file, request);
            if (emission.Findings.Count > 0)
            {
                throw new InvalidOperationException(
                    "this corpus shape is outside the compiled channel (MSPEC021): "
                    + string.Join(" | ", emission.Findings));
            }

            Assembly assembly = EmittedCodeHarness.Compile(emission.Code, request.ClassName);
            Type? type = assembly.GetType(request.Namespace + "." + request.ClassName, throwOnError: false);
            if (type is null)
            {
                throw new InvalidOperationException("emitted type '" + request.Namespace + "." + request.ClassName + "' not found");
            }

            MSpecCompiledCodecDescriptor[] emitted;
            if (rootTypeNames.Count > 1)
            {
                FieldInfo? arrayField = type.GetField("Descriptors", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (arrayField?.GetValue(null) is not MSpecCompiledCodecDescriptor[] { Length: > 0 } descriptors)
                {
                    throw new InvalidOperationException("emitted multi-root type carries no Descriptors field");
                }

                emitted = descriptors;
            }
            else
            {
                FieldInfo? single = type.GetField("Descriptor", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (single?.GetValue(null) is not MSpecCompiledCodecDescriptor descriptor)
                {
                    throw new InvalidOperationException("emitted type carries no Descriptor field");
                }

                emitted = new[] { descriptor };
            }

            Dictionary<string, MSpecCompiledCodecDescriptor> roots = new(StringComparer.Ordinal);
            foreach (MSpecCompiledCodecDescriptor descriptor in emitted)
            {
                roots[descriptor.RootTypeName] = descriptor;
            }

            return new CompiledCorpus(emitted[0], staticCallHandler, roots, null, null, null);
        }
    }
}
