using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.CodeGen
{
    /// <summary>
    ///     "编译式 codec" 生成通道的接线：把语料编译成**逐字段展开的 C# 代码**，
    ///     产出 <c>Dec_/Enc_/Len_</c> 方法 + 成帧探针 + 自注册描述符。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         与另两条通道并存的第三条：
    ///         <list type="bullet">
    ///             <item>Manual —— 只在协议工程里产出 Resources 类；</item>
    ///             <item>MspecProtocolCodec —— 产出 <c>Generated{Name}Codec</c> 包装（仍走运行期引擎）；</item>
    ///             <item><b>Compiled</b> —— 产出真正的 codec 实现（运行期**不进**引擎）。</item>
    ///         </list>
    ///         切换靠 msbuild 可见属性 <c>MSpecCompiledCodec</c>（<c>"命名空间|类名|根类型名"</c>），
    ///         因此既有 88 条生成路径零改动。
    ///     </para>
    ///     <para>
    ///         netstandard2.0 分析器里能不能跑 ANTLR？**能** —— 本工程早已链入
    ///         <c>MSpecParser</c> + <c>Antlr4.Runtime.Standard</c>，并从同一批 <c>.g4</c> 现生成词法/语法分析器
    ///         （W1 强类型通道就用它）。
    ///     </para>
    /// </remarks>
    public partial class MSpecCodeGenerator
    {
        /// <summary>Compiler-visible property opting a project into the compiled-codec channel.</summary>
        internal const string CompiledOptionName = "MSpecCompiledCodec";

        private static readonly DiagnosticDescriptor CompiledParseError = new(
            "MSPEC020",
            "MSpec compiled mode: parse failed",
            "MSpecCompiledCodec is enabled but the corpus failed to parse: {0}",
            "MSpecCodeGen",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor CompiledEmitError = new(
            "MSPEC021",
            "MSpec compiled mode: emission failed",
            "Compiled codec emission aborted: {0}",
            "MSpecCodeGen",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor CompiledSummary = new(
            "MSPEC022",
            "MSpec compiled mode: codec emitted",
            "Compiled codec: {0}",
            "MSpecCodeGen",
            DiagnosticSeverity.Info,
            isEnabledByDefault: true);

        private static readonly DiagnosticDescriptor CompiledNote = new(
            "MSPEC023",
            "MSpec compiled mode: skipped construct",
            "{0}",
            "MSpecCodeGen",
            DiagnosticSeverity.Info,
            isEnabledByDefault: true);

        /// <summary>Parse <c>"Transport.Modbus.Codec|ModbusCompiledCodec|ModbusADU"</c>.</summary>
        /// <remarks>
        ///     格式：<c>命名空间|类名|根类型[,根类型…][|选项,选项…]</c>。
        ///     <list type="bullet">
        ///         <item><b>多根</b>：一份语料一个根；一个工程挂多份语料时把根名列全（见
        ///             <see cref="MSpecCompiledRequest.RootTypeNames" />）；</item>
        ///         <item><c>noprobes</c>：不发射成帧探针；</item>
        ///         <item><c>key=&lt;注册键&gt;</c>：注册表键（缺省 = 第一个根名）。同名根类型来自不同语料时
        ///             **必须**给，否则注册期直接报错（不给静默覆盖留口子）。</item>
        ///     </list>
        /// </remarks>
        internal static bool TryGetCompiledOptions(AnalyzerConfigOptions options, out MSpecCompiledRequest request)
        {
            request = new MSpecCompiledRequest();
            if (options is null
                || !options.TryGetValue("build_property." + CompiledOptionName, out string? raw)
                || string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string[] parts = raw.Split('|');
            if (parts.Length < 3)
            {
                return false;
            }

            request.Namespace = parts[0].Trim();
            request.ClassName = parts[1].Trim();

            foreach (string rootName in parts[2].Split(','))
            {
                string trimmed = rootName.Trim();
                if (trimmed.Length > 0)
                {
                    request.RootTypeNames.Add(trimmed);
                }
            }

            request.RootTypeName = request.RootTypeNames.Count > 0 ? request.RootTypeNames[0] : string.Empty;
            request.EmitFrameProbes = true;
            for (int i = 3; i < parts.Length; i++)
            {
                string option = parts[i].Trim();
                if (option.Length == 0)
                {
                    continue;
                }

                if (string.Equals(option, "noprobes", StringComparison.OrdinalIgnoreCase))
                {
                    request.EmitFrameProbes = false;
                }
                else if (option.StartsWith("key=", StringComparison.OrdinalIgnoreCase))
                {
                    // key=<根名>=<注册键>
                    string[] keyParts = option.Substring("key=".Length).Split('=');
                    if (keyParts.Length != 2
                        || keyParts[0].Trim().Length == 0
                        || keyParts[1].Trim().Length == 0)
                    {
                        // 不在这里抛：分析器内的异常会变成 AD0001 崩溃而不是可读的构建错误。
                        // 记下来，交给 GenerateCompiled 作为 MSPEC021 报出。
                        request.OptionError =
                            $"MSpecCompiledCodec option '{option}' must be 'key=<rootType>=<codecKey>'";
                        continue;
                    }

                    request.RootKeys[keyParts[0].Trim()] = keyParts[1].Trim();
                }
            }

            return request.Namespace.Length > 0
                && request.ClassName.Length > 0
                && request.RootTypeNames.Count > 0;
        }

        /// <summary>
        ///     解析本工程的**全部** mspec AdditionalFile（合并后再发射：语料类型可能跨文件互相引用），
        ///     产出编译式 codec。返回是否成功发射。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <b>一个工程挂多份语料的合并规则。</b>
        ///         协议工程按语料家族挂文件是既有布局（一个工程可挂同一家族的
        ///         多份语料，各份各有自己的根类型），
        ///         生成器**不改布局、也不提供按文件裁剪的开关**（那等于用改工程布局绕过能力缺口）。规则是：
        ///         <list type="number">
        ///             <item><b>合并解析</b>：全部 AdditionalFiles 一起进 <see cref="MSpecParser.ParseAll" />，
        ///                 跨文件引用照常解析；</item>
        ///             <item><b>可达性收敛</b>：只发射**根类型可达**的类型（<c>ComputeReachable</c>），
        ///                 其余文件的类型不进编译单元 —— 探针类型例外（它们按 <c>totalFrameLength</c>
        ///                 自证，不依赖根可达）；</item>
        ///             <item><b>同名类型 = 构建期错误</b>：同一顶层类型名在**两份不同语料**里各定义一次，
        ///                 直接 <c>MSPEC021</c> 报出两个文件名 —— 绝不允许「后解析的覆盖先解析的」
        ///                 （那种静默 last-wins 会让某个家族的编解码悄悄用错语法）。</item>
        ///         </list>
        ///     </para>
        /// </remarks>
        private static bool GenerateCompiled(
            GeneratorExecutionContext context,
            List<AdditionalText> mspecFiles,
            MSpecCompiledRequest request)
        {
            if (request.OptionError is { Length: > 0 } optionError)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None, optionError));
                return false;
            }

            List<(string Path, string Text)> sources = new();
            foreach (AdditionalText file in mspecFiles.OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                string? text = file.GetText()?.ToString();
                if (text is { Length: > 0 })
                {
                    sources.Add((file.Path, text));
                }
            }

            if (sources.Count == 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None,
                    "no mspec AdditionalFiles were supplied to the project"));
                return false;
            }

            // ---- 多语料同名类型检查（规则 ③：同名不同构 = 构建期错误；同名同构 = 可合并）----
            List<(string Path, MSpecFile File)> corpora = new();
            List<MSpecCorpusTypeDuplicate> mergedDuplicates = new();
            if (sources.Count > 1)
            {
                foreach ((string path, string text) in sources)
                {
                    MSpecFile single;
                    try
                    {
                        single = new MSpecParser().ParseAll(new[] { text });
                    }
                    catch (Exception ex)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CompiledParseError, Location.None,
                            $"{System.IO.Path.GetFileName(path)}: {ex.Message}"));
                        return false;
                    }

                    corpora.Add((path, single));
                }

                foreach (MSpecCorpusTypeDuplicate duplicate in MSpecCorpusTypeDuplicates.Scan(corpora))
                {
                    if (!duplicate.IsEquivalent)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None,
                            $"type '{duplicate.Duplicate.Name}' is defined by two corpora of this project "
                            + $"({System.IO.Path.GetFileName(duplicate.KeptPath)} and {System.IO.Path.GetFileName(duplicate.DuplicatePath)}) "
                            + "with different shapes; the compiled channel refuses silently picking one (ADR-0012 multi-corpus rule)"));
                        return false;
                    }

                    // 逐属性同构的重复定义：合并后不存在第二种语法，只发射首次出现的那份。
                    // 记一条 Info（MSPEC023），合并口径在构建日志里可审计，不靠人记。
                    mergedDuplicates.Add(duplicate);
                }
            }

            MSpecFile merged;
            try
            {
                merged = new MSpecParser().ParseAll(
                    sources.Select(s => s.Text).ToList(),
                    (kept, duplicate) => MSpecTypeShapeComparer.AreEquivalent(kept, duplicate));
            }
            catch (Exception ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledParseError, Location.None, ex.Message));
                return false;
            }

            foreach (MSpecCorpusTypeDuplicate duplicate in mergedDuplicates)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledNote, Location.None,
                    $"type '{duplicate.Duplicate.Name}' is defined identically by "
                    + $"{System.IO.Path.GetFileName(duplicate.KeptPath)} and "
                    + $"{System.IO.Path.GetFileName(duplicate.DuplicatePath)}; the compiled channel emits one definition"));
            }

            try
            {
                MSpecCompiledEmission emission = MSpecCompiledEmitter.Emit(merged, request);

                // 前门判据的发现：一条源文件都不发，逐条报 MSPEC021（每条一行日志，各自可定位）。
                // 上限 50 条 + 一条汇总：巨型语料能一次撞出 600+ 处，全打会把构建日志淹掉。
                if (emission.Findings.Count > 0)
                {
                    // 说明性记录先出：它们解释了「为什么某些死 virtual 不拦构建」。
                    foreach (string note in emission.Notes)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CompiledNote, Location.None, note));
                    }

                    const int MaxFindings = 50;
                    for (int i = 0; i < emission.Findings.Count && i < MaxFindings; i++)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None, emission.Findings[i]));
                    }

                    if (emission.Findings.Count > MaxFindings)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None,
                            $"{request.ClassName}: {emission.Findings.Count - MaxFindings} more unsupported construct(s) "
                            + $"not listed (first {MaxFindings} of {emission.Findings.Count} are above)"));
                    }

                    return false;
                }

                context.AddSource(emission.HintName, SourceText.From(emission.Code, Encoding.UTF8));

                foreach (string note in emission.Notes)
                {
                    context.ReportDiagnostic(Diagnostic.Create(CompiledNote, Location.None, note));
                }

                context.ReportDiagnostic(Diagnostic.Create(CompiledSummary, Location.None,
                    $"{request.ClassName} for root '{request.RootTypeName}' ({emission.Code.Length} chars)"));
                return true;
            }
            catch (NotSupportedException ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None, ex.Message));
                return false;
            }
            catch (Exception ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(CompiledEmitError, Location.None, ex.ToString()));
                return false;
            }
        }
    }
}
