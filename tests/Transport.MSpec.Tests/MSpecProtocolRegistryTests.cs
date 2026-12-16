using System.IO;
using System.Reflection;
using Transport.MSpec;
using Transport.MSpec.Server;

namespace Transport.MSpec.Tests
{
    /// <summary>
    /// 审计回归测试：MSpecProtocolRegistry 的内置注册必须与本仓
    /// 实际嵌入的 mspec 资源一致——注册了资源不存在的协议会让 CreateCodec
    /// 在运行时抛 FileNotFoundException（重组后语料精简为
    /// modbus-only，但注册表仍残留 23 个无资源协议）。
    /// </summary>
    public class MSpecProtocolRegistryTests
    {
        private static IEnumerable<string> EmbeddedMspecResources()
        {
            Assembly assembly = typeof(MSpecProtocolRegistry).Assembly;
            return assembly.GetManifestResourceNames()
                .Where(name => name.EndsWith(".mspec", StringComparison.Ordinal));
        }

        [Fact]
        public void BuiltInProtocolNames_ContainsExactlyModbus()
        {
            IReadOnlyCollection<string> names = MSpecProtocolRegistry.BuiltInProtocolNames;

            Assert.Equal(["modbus"], names.OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void BuiltInProtocolNames_AllHaveEmbeddedResources()
        {
            // 核心不变量：每个内置注册协议的每个 mspec 资源都必须真实嵌入本程序集。
            HashSet<string> embedded = EmbeddedMspecResources().ToHashSet(StringComparer.Ordinal);

            foreach (string protocol in MSpecProtocolRegistry.BuiltInProtocolNames)
            {
                bool found = MSpecProtocolRegistry.TryGet(protocol, out string[] resourceNames, out _);
                Assert.True(found, $"BuiltIn protocol '{protocol}' must be resolvable via TryGet");
                foreach (string resource in resourceNames)
                {
                    Assert.Contains(resource, embedded);
                }
            }
        }

        [Fact]
        public void EmbeddedResources_AllAreRegistered()
        {
            // 反向不变量：嵌入的 mspec 资源都应可通过注册表按协议名创建 codec。
            HashSet<string> registeredResources = [];
            foreach (string protocol in MSpecProtocolRegistry.BuiltInProtocolNames)
            {
                if (MSpecProtocolRegistry.TryGet(protocol, out string[] resourceNames, out _))
                {
                    registeredResources.UnionWith(resourceNames);
                }
            }

            foreach (string embedded in EmbeddedMspecResources())
            {
                // 服务端声明面语料（serverProfile 声明）**不是** codec 语料：它描述「服务端如何应答」，
                // 拿它 CreateCodec 没有意义，注册它反而违反「只注册真实可编码的 wire 语料」。
                if (IsServerDeclarationResource(embedded))
                {
                    continue;
                }

                Assert.Contains(embedded, registeredResources);
            }
        }

        /// <summary>
        /// 这份嵌入语料是否是**服务端声明面**（行首出现 <c>serverProfile=</c> 属性位）。
        /// </summary>
        /// <remarks>
        /// 判据与 CodeGen 的声明闸同源（文本级、行首锚定）：声明文件与 wire 语料同在一个程序集里，
        /// 但只有 wire 语料参与「注册表 ↔ 嵌入资源」的双向不变量。
        /// </remarks>
        /// <param name="resourceName">嵌入资源名。</param>
        /// <returns>是服务端声明面则为 true。</returns>
        private static bool IsServerDeclarationResource(string resourceName)
        {
            Assembly assembly = typeof(MSpecProtocolRegistry).Assembly;
            using Stream stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"嵌入资源 '{resourceName}' 打不开。");
            using StreamReader reader = new(stream);
            string content = reader.ReadToEnd();

            foreach (string rawLine in content.Split((char)10))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith(MSpecServerDeclaration.ProfileAttributeName, StringComparison.Ordinal))
                {
                    continue;
                }

                string rest = line[MSpecServerDeclaration.ProfileAttributeName.Length..].TrimStart();
                if (rest.StartsWith("=", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        [Fact]
        public void CreateCodec_Modbus_ReturnsCodecWithModbusAduRoot()
        {
            MSpecProtocolCodec codec = MSpecProtocolRegistry.CreateCodec("modbus");

            Assert.NotNull(codec);
            Assert.Equal("modbus", codec.ProtocolName);
            Assert.NotNull(codec.GetMSpecFile());
            Assert.Contains(codec.GetMSpecFile().Types, t => t.Name == "ModbusADU");
        }

        [Fact]
        public void CreateCodec_UnregisteredProtocol_ThrowsArgumentException()
        {
            // 未注册的协议名——必须在查表阶段以 ArgumentException 失败并列出可用协议，
            // 不得回归为运行期 FileNotFoundException。「注册表存在无资源的裸条目」这一
            // 场景由注册表↔嵌入资源双向一致性守卫测试锁定，此处只锁查表失败路径。
            ArgumentException ex = Assert.Throws<ArgumentException>(() => MSpecProtocolRegistry.CreateCodec("ghostproto"));
            Assert.Contains("not registered", ex.Message, StringComparison.Ordinal);
            Assert.Contains("modbus", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void CreateCodecFromContent_InlineMspec_BuildsCodec()
        {
            // 用户自定义 mspec 走内容路径，不依赖嵌入资源。
            string mspec = """
                [type ProbePacket
                    [simple  uint 16   header]
                    [simple  uint 8    flag]
                ]
                """;

            MSpecProtocolCodec codec = MSpecProtocolRegistry.CreateCodecFromContent("probe", mspec, "ProbePacket");

            Assert.Equal("probe", codec.ProtocolName);
            Assert.Contains(codec.GetMSpecFile().Types, t => t.Name == "ProbePacket");
        }
    }
}
