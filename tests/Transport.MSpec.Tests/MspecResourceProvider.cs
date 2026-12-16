using System.Reflection;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests
{

    /// <summary>
    ///     协议语料（*.mspec）在测试侧的唯一读取入口。
    ///     语料由 Transport.MSpec.csproj 以 Protocols\**\*.mspec 全量嵌入，LogicalName 压平目录，
    ///     资源名形如 Transport.MSpec.Protocols.plc4x.modbus.mspec —— 与磁盘目录重组解耦。
    ///     禁止改回 AppContext.BaseDirectory 逐级跳目录找源文件或写绝对路径：
    ///     目录一重组就静默取不到，用例会「绿但零断言」；绝对路径只在一台机器上成立，CI 必挂。
    /// </summary>
    internal static class MspecResourceProvider
    {
        /// <summary>modbus 语料的嵌入资源全名，须与 MSpecProtocolRegistry 的 modbus 注册项一致。</summary>
        internal const string ModbusResourceName = "Transport.MSpec.Protocols.plc4x.modbus.mspec";

        /// <summary>读取 modbus 语料全文。</summary>
        internal static string ReadModbusMspec()
        {
            return ReadEmbedded(ModbusResourceName);
        }

        /// <summary>
        ///     从 Transport.MSpec 程序集读取嵌入语料全文。
        ///     资源取不到即断言失败：语料失踪属于装配错误，必须让依赖它的用例变红，不得静默跳过。
        /// </summary>
        internal static string ReadEmbedded(string resourceName)
        {
            Assembly assembly = typeof(MSpecParser).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            Assert.True(stream is not null,
                $"嵌入资源 {resourceName} 不在 {assembly.GetName().Name} 中——检查 Transport.MSpec.csproj 的 EmbeddedResource 与 LogicalName。");
            using StreamReader reader = new StreamReader(stream!);
            return reader.ReadToEnd();
        }
    }
}
