using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Transport.MSpec.Compiled;
using Xunit;

namespace Transport.MSpec.Tests.CodeGen
{
    /// <summary>
    ///     「编译式发射器的产物**真的能编译**」这条锁的执行器：把 <see cref="MSpecCompiledEmission.Code" />
    ///     交给 Roslyn 在内存里编成程序集，再把生成的 <c>Descriptor</c> 交回测试。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         为什么必须在测试里真编一次：前门判据靠字符串断言就够，但「某类构造**已支持**」这个结论
    ///         只有编译器能作证 —— 生成器把 <c>case "C":</c> 放进一个判据是
    ///         <c>MSpecExpressionEvaluator.ToLong(wire)</c> 的 switch 里时，字符串断言看不出来，
    ///         <c>CS0029</c> 才看得出来。
    ///     </para>
    ///     <para>
    ///         引用面 = 当前进程的 <c>TRUSTED_PLATFORM_ASSEMBLIES</c>（框架 + 测试工程的全部依赖，
    ///         <c>Transport.MSpec</c> / <c>Transport.Core</c> 都在里面），按简单名去重 —— 同一程序集
    ///         被引用两次会撞 <c>CS1704</c>。
    ///     </para>
    ///     <para>
    ///         🔴 生成的类带 <c>[ModuleInitializer] RegisterCompiledCodec()</c>，<c>Assembly.Load</c> 即
    ///         向进程级 <see cref="MSpecCompiledCodecs" /> 注册。多个用例各自编一份时**必须用不同的
    ///         注册键**（<see cref="MSpecCompiledRequest.RootKeys" />），否则第二个注册因键重复直接抛。
    ///     </para>
    /// </remarks>
    internal static class EmittedCodeHarness
    {
        private static int _counter;

        /// <summary>把生成源码编成程序集（0 错误才返回；否则异常里带全部错误诊断）。</summary>
        /// <remarks>
        ///     <para>
        ///         🔴 必须在**两条**上同时约束，缺一条都会进程级 <c>Stack overflow</c>（整个 testhost 直接死，
        ///         套件剩下的用例全部丢失，输出还显示「0 失败」）：
        ///         ① 编译跑在**大栈线程**上；
        ///         ② 该编译必须**单线程**（<c>concurrentBuild: false</c>）。
        ///     </para>
        ///     <para>
        ///         ② 的理由：Roslyn 的 <c>concurrentBuild</c> **默认为 true**，它把每个方法体分派给**线程池**
        ///         线程编译，而线程池线程的栈是运行时默认的 1 MB —— 与①给本线程多大的栈**完全无关**。
        ///     </para>
        ///     <para>
        ///         为什么 1 MB 不够：发射器把一个 <c>typeSwitch</c> 的 case 表发成一条 **<c>else if</c> 链**
        ///         （每个 case 一层），而 Roslyn 对 <c>else if</c> 链的**绑定**与**闭包转换**都按**链长**递归 ——
        ///         递归深度 = 层数，不是语法嵌套深度。64 MB 是实测需求的 32× 余量。
        ///     </para>
        /// </remarks>
        public static Assembly Compile(string code, string className)
        {
            Assembly? assembly = null;
            Exception? failure = null;
            Thread worker = new(
                () =>
                {
                    try
                    {
                        assembly = CompileOnCurrentThread(code, className);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                },
                64 * 1024 * 1024);
            worker.IsBackground = true;
            worker.Start();
            worker.Join();
            if (failure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }

            return assembly!;
        }

        private static Assembly CompileOnCurrentThread(string code, string className)
        {
            string assemblyName = "EmittedProbe_"
                + Sanitize(className)
                + "_"
                + Interlocked.Increment(ref _counter).ToString(CultureInfo.InvariantCulture);

            // 🔴 生成物首行带 `#nullable enable`（生产程序集按可空契约编译），但它会让 Roslyn 的
            //    NullableWalker 在**巨型生成方法**上递归过深（实测 Debug 1 MB 栈 Stack overflow ⇒
            //    整个套件进程崩溃）。测试只关心「能不能编过 + 行为是否一致」，把该指令降级成
            //    `#nullable disable` 既保留语义面、又不触发走查。
            code = code.Replace("#nullable enable", "#nullable disable", StringComparison.Ordinal);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest));

            // 🔴 concurrentBuild: false 是**栈预算的前提**（见类型注释 ②）：默认 true 会把方法体分派到
            //    线程池的 1 MB 栈线程上，「本线程 64 MB」对它们无效。单线程后整次编译只用本线程的栈。
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { tree },
                References(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Disable,
                    concurrentBuild: false));

            using MemoryStream pe = new();
            Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(pe);
            if (!result.Success)
            {
                string errors = string.Join(
                    Environment.NewLine,
                    result.Diagnostics
                        .Where(d => d.Severity == DiagnosticSeverity.Error)
                        .Select(d => d.ToString()));
                throw new InvalidOperationException(
                    "生成的编译式产物编译不过：" + Environment.NewLine + errors);
            }

            return Assembly.Load(pe.ToArray());
        }

        /// <summary>取生成类的 <c>Descriptor</c>（<c>internal static readonly</c>）。</summary>
        public static MSpecCompiledCodecDescriptor Descriptor(Assembly assembly, string className)
        {
            Type? type = assembly.GetType(className, throwOnError: false);
            Assert.NotNull(type);
            FieldInfo? field = type!.GetField("Descriptor", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(field);
            MSpecCompiledCodecDescriptor? descriptor = field!.GetValue(null) as MSpecCompiledCodecDescriptor;
            Assert.NotNull(descriptor);
            return descriptor!;
        }

        private static string Sanitize(string text) =>
            new(text.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

        private static List<MetadataReference> References()
        {
            Dictionary<string, string> byName = new(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
            {
                foreach (string path in tpa.Split(Path.PathSeparator))
                {
                    if (path.Length == 0)
                    {
                        continue;
                    }

                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!byName.ContainsKey(name))
                    {
                        byName[name] = path;
                    }
                }
            }

            // 核心件显式补两条：部分宿主只把框架件列进 TRUSTED_PLATFORM_ASSEMBLIES。
            byName["Transport.MSpec"] = typeof(MSpecCompiledOps).Assembly.Location;
            byName["Transport.Core"] = typeof(Transport.FrameFraming).Assembly.Location;

            List<MetadataReference> references = new();
            foreach (string path in byName.Values)
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }

            return references;
        }
    }
}
