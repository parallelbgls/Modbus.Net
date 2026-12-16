using System.IO;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Transport.MSpec.CodeGen
{
    public partial class MSpecCodeGenerator
    {
        // ============================================================
        // Generic protocol codec generation (fallback for unhandled protocols)
        // ============================================================

        /// <summary>
        /// Generate a compiled MSpecProtocolCodec wrapper for any protocol not yet handled.
        /// The generated codec embeds the mspec resource name and root type at compile time.
        /// </summary>
        public static void GenerateGeneric(GeneratorExecutionContext context, string content, string mspecPath,
            string rootTypeName, string protocolName, string ns)
        {
            string resourceName = GenerateResourcesClass(content, ns, $"MSpec{protocolName}Resources", $"{protocolName}Mspec");
            context.AddSource($"MSpec_{protocolName}Resources.g.cs", SourceText.From(resourceName, System.Text.Encoding.UTF8));

            string codec = GenerateGenericCodec(mspecPath, rootTypeName, protocolName, ns);
            context.AddSource($"MSpec_{protocolName}Codec.g.cs", SourceText.From(codec, System.Text.Encoding.UTF8));

            string ext = GenerateGenericDiExtensions(protocolName, ns);
            context.AddSource($"MSpec_{protocolName}Extensions.g.cs", SourceText.From(ext, System.Text.Encoding.UTF8));
        }

        private static string GenerateGenericCodec(string mspecResource, string rootType, string protoName, string ns)
        {
            string resourceName = mspecResource.Replace("\\", ".").Replace("/", ".");
            if (resourceName.StartsWith("..")) resourceName = resourceName.Substring(resourceName.IndexOf("Protocols"));
            resourceName = "Transport.MSpec." + resourceName.Replace(".mspec", "").TrimStart('.');
            return $@"using Transport.MSpec;
namespace {ns}
{{
    public class Generated{protoName}Codec : MSpecProtocolCodec
    {{
        public const int DefaultPort = 0;
        public Generated{protoName}Codec() : base(
            MSpecProtocolRegistry.CreateCodec(""{protoName.ToLowerInvariant()}"")
                .GetMSpecFile(),
            ""{rootType}"",
            ""{protoName}"")
        {{ }}
    }}
}}
";
        }

        private static string GenerateGenericDiExtensions(string protoName, string ns)
        {
            return $@"using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using {ns};

namespace {ns}
{{
    public static class Generated{protoName}ServiceCollectionExtensions
    {{
        public static IServiceCollection AddGenerated{protoName}(this IServiceCollection services)
        {{
            services.TryAddSingleton<IProtocolCodec, Generated{protoName}Codec>();
            return services;
        }}
    }}
}}
";
        }

        // ============================================================
        // Helper methods for generic generation
        // ============================================================

        /// <summary>
        /// lightweight root-type detection for the generic fallback
        /// path (no parser dependency in the analyzer): first discriminatedType
        /// header wins, else the first type header. Mirrors the old
        /// AST-based DetectRootType heuristic without constructing an AST.
        /// </summary>
        private static string? DetectRootTypeName(string content)
        {
            Match discriminated = System.Text.RegularExpressions.Regex.Match(
                content, @"\[discriminatedType\s+([A-Za-z_][A-Za-z0-9_]*)");
            if (discriminated.Success)
                return discriminated.Groups[1].Value;

            Match any = System.Text.RegularExpressions.Regex.Match(
                content, @"\[(type|dataIo)\s+([A-Za-z_][A-Za-z0-9_]*)");
            return any.Success ? any.Groups[2].Value : null;
        }

        private static string DeriveNamespace(string mspecPath)
        {
            string fileName = Path.GetFileNameWithoutExtension(mspecPath);
            string[] parts = fileName.Split('-');
            string ns = string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
            return $"Transport.{ns}";
        }
    }
}
