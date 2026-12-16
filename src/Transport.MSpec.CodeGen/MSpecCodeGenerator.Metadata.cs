using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Transport.MSpec.CodeGen
{
    public partial class MSpecCodeGenerator
    {
        /// <summary>
        /// 协议 codec 生成方式。
        /// </summary>
        private enum CodecGenerationType
        {
            /// <summary>手动编写 codec（在协议项目中），生成器只生成 Resources。</summary>
            Manual,

            /// <summary>通过 MSpecProtocolCodec 运行时驱动，生成器生成包装类 + Resources + DI 扩展。</summary>
            MspecProtocolCodec
        }

        /// <summary>
        /// 协议生成元数据。
        /// </summary>
        private sealed class ProtocolCodecMetadata
        {
            /// <summary>生成类型</summary>
            public CodecGenerationType GenerationType { get; set; }

            // ---- Manual 模式 ----
            /// <summary>Resources 类的命名空间</summary>
            public string? ResourceNamespace { get; set; }
            /// <summary>Resources 类名</summary>
            public string? ResourceClassName { get; set; }
            /// <summary>Resources 常量名</summary>
            public string? ResourceConstName { get; set; }

            // ---- MspecProtocolCodec 模式 ----
            /// <summary>MSpecProtocolRegistry 中的注册名</summary>
            public string? RegistryName { get; set; }
            /// <summary>MSpec 根类型名</summary>
            public string? RootType { get; set; }
            /// <summary>生成 codec 的目标命名空间</summary>
            public string? CodecNamespace { get; set; }
            /// <summary>协议标识名（驼峰，用于生成类名）</summary>
            public string? ProtocolName { get; set; }
        }

        /// <summary>
        /// 根据 .mspec 文件名查找协议元数据。
        /// </summary>
        /// <returns>找到返回 true，否则 false。</returns>
        private static bool TryGetProtocolMetadata(string mspecFileName, out ProtocolCodecMetadata metadata)
        {
            string key = Path.GetFileName(mspecFileName).ToLowerInvariant();
            return ProtocolMetadataMap.TryGetValue(key, out metadata);
        }

        /// <summary>
        /// 所有已知协议的元数据映射表。
        /// key = 小写的 .mspec 文件名（不含路径）。
        ///
        /// 注意（开源仓范围）：本表按 mspec <b>文件名</b> 索引，生成器只对作为
        /// AdditionalFiles 传入的 .mspec 触发；未登记的 mspec 走 GenerateGeneric() 通用路径。
        /// 本仓当前唯一挂载的语料是 plc4x/modbus.mspec（Transport.Modbus 将其挂为
        /// AdditionalFile），故表内只声明 ["modbus.mspec"] 一个条目。
        /// 其他协议家族迁入本仓时，必须连同 mspec + 协议项目 + AdditionalFile 一起
        /// 在此登记；登记即生效，生成器逻辑无需改动。
        /// </summary>
        private static readonly Dictionary<string, ProtocolCodecMetadata> ProtocolMetadataMap = new(StringComparer.OrdinalIgnoreCase)
        {
            // ============================================================
            // Manual: 协议项目中有手写 codec，生成器只生成 Resources
            // ============================================================

            ["modbus.mspec"] = new ProtocolCodecMetadata
            {
                GenerationType = CodecGenerationType.Manual,
                ResourceNamespace = "Transport.Modbus.Codec",
                ResourceClassName = "MSpecResources",
                ResourceConstName = "ModbusMspec"
            },
        };

        // ============================================================
        // Protocol codec generation (MspecProtocolCodec 模式)
        // ============================================================

        /// <summary>
        /// 为 MspecProtocolCodec 模式的协议生成 codec 包装类 + Resources + DI 扩展。
        /// </summary>
        private static void GenerateProtocolCodec(
            GeneratorExecutionContext context,
            string content,
            string mspecPath,
            ProtocolCodecMetadata meta)
        {
            string ns = meta.CodecNamespace!;
            string protocolName = meta.ProtocolName!;
            string rootType = meta.RootType!;
            string registryName = meta.RegistryName!;

            // 1. Resources class
            string resourcesSource = GenerateResourcesClass(content, ns, $"MSpec{protocolName}Resources", $"{protocolName}Mspec");
            context.AddSource($"MSpec_{protocolName}Resources.g.cs", SourceText.From(resourcesSource, System.Text.Encoding.UTF8));

            // 2. Codec wrapper (MSpecProtocolCodec subclass)
            string codec = GenerateMspecProtocolCodecWrapper(ns, protocolName, rootType, registryName);
            context.AddSource($"MSpec_{protocolName}Codec.g.cs", SourceText.From(codec, System.Text.Encoding.UTF8));

            // 3. DI extensions
            string ext = GenerateMspecProtocolCodecDiExtensions(ns, protocolName);
            context.AddSource($"MSpec_{protocolName}Extensions.g.cs", SourceText.From(ext, System.Text.Encoding.UTF8));
        }

        private static string GenerateMspecProtocolCodecWrapper(string ns, string protocolName, string rootType, string registryName)
        {
            return $@"using Transport.MSpec;

namespace {ns}
{{
    /// <summary>
    ///     Auto-generated MSpec protocol codec for {protocolName}.
    /// </summary>
    public class Generated{protocolName}Codec : MSpecProtocolCodec
    {{
        public const int DefaultPort = 0;

        public Generated{protocolName}Codec()
            : base(
                MSpecProtocolRegistry.CreateCodec(""{registryName}"").GetMSpecFile(),
                ""{rootType}"",
                ""{ns}"")
        {{
        }}
    }}
}}
";
        }

        private static string GenerateMspecProtocolCodecDiExtensions(string ns, string protocolName)
        {
            return $@"using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace {ns}
{{
    /// <summary>
    ///     Auto-generated DI extensions for {protocolName}.
    /// </summary>
    public static class Generated{protocolName}ServiceCollectionExtensions
    {{
        public static IServiceCollection AddGenerated{protocolName}(this IServiceCollection services)
        {{
            services.TryAddSingleton<IProtocolCodec, Generated{protocolName}Codec>();
            return services;
        }}
    }}
}}
";
        }
    }
}
