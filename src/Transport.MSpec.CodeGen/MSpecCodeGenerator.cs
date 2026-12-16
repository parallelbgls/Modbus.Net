using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Transport.MSpec.Ast;

namespace Transport.MSpec.CodeGen
{
    /// <summary>
    /// MSpec Roslyn 源生成器（ISourceGenerator）——把作为 AdditionalFiles 传入的 .mspec
    /// 文件编译进宿主项目。按 <c>ProtocolMetadataMap</c>（见 Metadata partial，key = mspec
    /// 文件名）决定生成形态：Manual 模式只生成 Resources 常量类（codec 手写在协议项目）；
    /// MspecProtocolCodec 模式额外生成包装 Codec + DI 扩展；未注册的 mspec 走
    /// <c>GenerateGeneric()</c> 通用路径（Protocols partial）。生成代码经 context.AddSource
    /// 内联输出，不落盘编译。
    /// </summary>
    [Generator]
    public partial class MSpecCodeGenerator : ISourceGenerator
    {
        /// <summary>注册语法接收器（收集 AdditionalFiles）。</summary>
        public void Initialize(GeneratorInitializationContext context)
        {
            context.RegisterForSyntaxNotifications(() => new MSpecSyntaxReceiver());
        }

        /// <summary>对每个 .mspec AdditionalFile 执行生成（按元数据查表分派 Manual / MspecProtocolCodec / Generic）。</summary>
        public void Execute(GeneratorExecutionContext context)
        {
            List<AdditionalText> mspecFiles = context.AdditionalFiles
                .Where(f => f.Path.EndsWith(".mspec", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (mspecFiles.Count == 0)
            {
                return;
            }

            // opt-in 编译式通道：属性缺省时 TryGetCompiledOptions 返回 false，
            // 下面既有的 Manual / MspecProtocolCodec / Generic 生成路径零改动。
            // 属性打开时与既有生成结果并存（Manual 的 Resources 类仍是 codec 构造期读语料的来源）。
            if (TryGetCompiledOptions(context.AnalyzerConfigOptions.GlobalOptions, out MSpecCompiledRequest compiledRequest))
            {
                GenerateCompiled(context, mspecFiles, compiledRequest);
            }

            // 服务端声明闸（第三条生成式判据）：工程内若有 serverProfile 声明文件，
            // 先把工程内全部 mspec 合并成一份 AST 校验声明引用，编译期报 Error（MSPEC100）。
            // 声明文件本身不参与 codec 生成（它不是 wire 语料）。
            HashSet<string> serverDeclarationPaths = ValidateServerDeclarations(context, mspecFiles);

            foreach (AdditionalText mspecFile in mspecFiles)
            {
                if (serverDeclarationPaths.Contains(mspecFile.Path))
                {
                    continue;
                }

                string? content = mspecFile.GetText()?.ToString();
                if (string.IsNullOrWhiteSpace(content))
                {
                    continue;
                }

                string fileName = Path.GetFileName(mspecFile.Path);

                try
                {
                    // Unified: all protocols go through metadata lookup
                    if (TryGetProtocolMetadata(fileName, out ProtocolCodecMetadata? meta))
                    {
                        switch (meta.GenerationType)
                        {
                            case CodecGenerationType.Manual:
                                // Manual: only generate Resources (codec lives in protocol project)
                                GenerateManualResources(context, content!, meta);
                                break;

                            case CodecGenerationType.MspecProtocolCodec:
                                // MspecProtocolCodec: generate Resources + wrapper + DI extensions
                                GenerateProtocolCodec(context, content!, mspecFile.Path, meta);
                                break;
                        }
                    }
                    else
                    {
                        // Unknown protocol: fallback to generic generation.
                        // no parser inside the analyzer — the root type
                        // comes from a lightweight regex (every bundled protocol
                        // hits the metadata table above; this path is a safety
                        // net for user-added mspec files).
                        string rootType = DetectRootTypeName(content!) ?? "Unknown";
                        GenerateGeneric(context, content!, mspecFile.Path,
                            rootType, rootType, DeriveNamespace(mspecFile.Path));
                    }
                }
                catch (Exception ex)
                {
                    Diagnostic diagnostic = Diagnostic.Create(
                        new DiagnosticDescriptor(
                            "MSPEC001",
                            "MSpec CodeGen Error",
                            $"Error generating codec from {mspecFile.Path}: {ex.Message}",
                            "MSpecCodeGen",
                            DiagnosticSeverity.Warning,
                            isEnabledByDefault: true),
                        Location.None);
                    context.ReportDiagnostic(diagnostic);
                }
            }
        }

        // ============================================================
        // Manual: generate only Resources
        // ============================================================

        private static void GenerateManualResources(
            GeneratorExecutionContext context,
            string content,
            ProtocolCodecMetadata meta)
        {
            string resourcesSource = GenerateResourcesClass(
                content,
                meta.ResourceNamespace!,
                meta.ResourceClassName!,
                meta.ResourceConstName!);

            string hintName = $"MSpec_{meta.ResourceClassName}.g.cs";
            context.AddSource(hintName, SourceText.From(resourcesSource, System.Text.Encoding.UTF8));
        }

        // ============================================================
        // Shared helpers
        // ============================================================

        private static string GenerateResourcesClass(string content)
        {
            string escaped = content
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r\n", "\\n")
                .Replace("\n", "\\n")
                .Replace("\r", "\\n");

            return $@"namespace Transport.Modbus.Codec
{{
    internal static class MSpecResources
    {{
        public const string ModbusMspec = ""{escaped}"";
    }}
}}
";
        }

        private static string GenerateResourcesClass(string content, string codeNamespace, string className, string constName)
        {
            string escaped = content
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r\n", "\\n")
                .Replace("\n", "\\n")
                .Replace("\r", "\\n");

            return $@"namespace {codeNamespace}
{{
    internal static class {className}
    {{
        public const string {constName} = ""{escaped}"";
    }}
}}
";
        }

        // ============================================================
        // Helper types
        // ============================================================

        private class MSpecSyntaxReceiver : ISyntaxReceiver
        {
            public void OnVisitSyntaxNode(SyntaxNode syntaxNode)
            {
            }
        }
    }
}
