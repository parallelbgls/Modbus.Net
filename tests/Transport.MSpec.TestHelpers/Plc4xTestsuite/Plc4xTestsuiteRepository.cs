using System.Reflection;

namespace Transport.MSpec.TestHelpers.Plc4x
{
    /// <summary>
    ///     仓内 plc4x 测试套件仓库 —— XML 以 <c>EmbeddedResource</c> 随
    ///     <c>Transport.MSpec.TestHelpers</c> 程序集发布（原样拷贝自
    ///     <c>plc4go/assets/testing/protocols/**</c>，Apache 2.0 头保留，未裁剪）。
    /// </summary>
    /// <remarks>
    ///     资源名由 MSBuild 默认规则生成：<c>Transport.MSpec.TestHelpers.TestVectors.plc4x.…</c>。
    ///     目录名与文件名用 <c>.</c> 连接，扩展名固定在末尾 —— 本类负责把资源名还原成仓内相对路径
    ///     （<c>modbus/tcp/ParserSerializerTestsuite.xml</c>），测试与后续接入卡按相对路径取套件。
    /// </remarks>
    public static class Plc4xTestsuiteRepository
    {
        /// <summary>嵌入资源前缀（= 根命名空间 + <c>TestVectors.plc4x</c>）。</summary>
        public const string ResourcePrefix = "Transport.MSpec.TestHelpers.TestVectors.plc4x.";

        /// <summary>全部套件的仓内相对路径（排序后稳定）。</summary>
        public static IReadOnlyList<string> ListSuitePaths()
        {
            string[] paths = typeof(Plc4xTestsuiteRepository).Assembly
                .GetManifestResourceNames()
                .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
                .Select(ToRelativePath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            return paths;
        }

        /// <summary>按仓内相对路径加载一个套件（例如 <c>modbus/tcp/ParserSerializerTestsuite.xml</c>）。</summary>
        /// <param name="relativePath">相对 <c>TestVectors/plc4x/</c> 的路径，用 <c>/</c> 分隔。</param>
        public static Plc4xTestsuite Load(string relativePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
            string resourceName = ResourcePrefix + relativePath.Replace('/', '.');
            Assembly assembly = typeof(Plc4xTestsuiteRepository).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                throw new FileNotFoundException(
                    "plc4x testsuite '" + relativePath + "' is not embedded (resource '" + resourceName +
                    "'); available: " + string.Join(", ", ListSuitePaths()));
            }

            return Plc4xTestsuiteParser.Parse(stream, "plc4x/" + relativePath);
        }

        /// <summary>加载全部套件。</summary>
        public static IReadOnlyList<Plc4xTestsuite> LoadAll() =>
            ListSuitePaths().Select(Load).ToArray();

        private static string ToRelativePath(string resourceName)
        {
            string withoutPrefix = resourceName[ResourcePrefix.Length..];
            int lastDot = withoutPrefix.LastIndexOf('.');
            if (lastDot <= 0)
            {
                throw new InvalidDataException(
                    "embedded plc4x resource '" + resourceName + "' has no file extension");
            }

            string withoutExtension = withoutPrefix[..lastDot];
            string extension = withoutPrefix[(lastDot + 1)..];
            int separator = withoutExtension.LastIndexOf('.');
            if (separator < 0)
            {
                return withoutExtension + "." + extension;
            }

            return withoutExtension[..separator].Replace('.', '/') + "/" +
                withoutExtension[(separator + 1)..] + "." + extension;
        }
    }
}
