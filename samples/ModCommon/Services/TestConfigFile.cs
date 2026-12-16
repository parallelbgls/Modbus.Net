using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModCommon.Services
{
    /// <summary>
    ///     Connection parameters saved with a ModSim test configuration.
    ///     【推断】参考件 `Save Test Config`（菜单 id 32781）写出的文件内容/格式未取证，
    ///     复刻侧保存上次使用的 TCP 端口与串口名（只作为参数回填，恢复时不自动起监听）。
    /// </summary>
    public sealed class TestConfigConnection
    {
        /// <summary>Last TCP service port used by Connection ▸ Connect ▸ Modbus/TCP Svr.</summary>
        public int TcpPort { get; set; } = 502;

        /// <summary>Last serial port opened by Connection ▸ Connect ▸ Port N（如 COM6），未用过为 null。</summary>
        public string? SerialPortName { get; set; }
    }

    /// <summary>One document entry of a ModSim test configuration.</summary>
    public sealed class TestConfigDocument
    {
        /// <summary>Child-window title ("ModSim1", "ModSim2", …).</summary>
        public string Name { get; set; } = string.Empty;

        public ScanDocumentState State { get; set; } = new();
    }

    /// <summary>
    ///     ModSim File ▸ Save Test Config / Restore Test Config payload — current open documents
    ///     plus the connection parameters in effect. 【推断】最小实现：参考件只实测了菜单项
    ///     （id 32781 / 32782，有文档时可用），文件内容与恢复语义未取证。
    /// </summary>
    public sealed class ModSimTestConfig
    {
        public TestConfigConnection Connection { get; set; } = new();

        public List<TestConfigDocument> Documents { get; set; } = [];
    }

    /// <summary>
    ///     Reads and writes <see cref="ModSimTestConfig" /> as versioned JSON (same readable-JSON
    ///     ruling Q4=A and atomic-write style as <see cref="AutoStartConfigFile" />).
    /// </summary>
    public static class TestConfigFile
    {
        /// <summary>File extension used by ModSim File ▸ Save / Restore Test Config.</summary>
        public const string Extension = ".modsimtest";

        /// <summary>Current on-disk schema version.</summary>
        public const int FormatVersion = 1;

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() },
        };

        private sealed class Envelope
        {
            public int Version { get; set; } = FormatVersion;

            public ModSimTestConfig? Config { get; set; }
        }

        public static string ToJson(ModSimTestConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            return JsonSerializer.Serialize(new Envelope { Config = config }, Options);
        }

        /// <summary>
        ///     Parse a configuration. Throws <see cref="InvalidDataException" /> for malformed JSON,
        ///     a missing body or an unsupported (newer) version — the caller reports it.
        /// </summary>
        public static ModSimTestConfig FromJson(string json)
        {
            Envelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<Envelope>(json, Options);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Test configuration is not valid JSON.", ex);
            }

            if (envelope?.Config is null)
            {
                throw new InvalidDataException("Test configuration body is missing.");
            }

            if (envelope.Version > FormatVersion)
            {
                throw new InvalidDataException(
                    $"Test configuration version {envelope.Version} is newer than the supported version {FormatVersion}.");
            }

            return envelope.Config;
        }

        public static void Save(string path, ModSimTestConfig config)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
            if (directory.Length > 0)
            {
                Directory.CreateDirectory(directory);
            }

            string temp = path + ".tmp";
            File.WriteAllText(temp, ToJson(config));
            File.Move(temp, path, overwrite: true);
        }

        public static ModSimTestConfig Load(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return FromJson(File.ReadAllText(path));
        }
    }
}
