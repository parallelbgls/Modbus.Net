using System.Text.Json;
using ModbusTool.Shared.Models;

namespace ModbusTool.Shared.Services
{

    public class ConfigPersistenceService
    {
        private const string MasterConfigFile = "modbus_master_config.json";
        private const string SlaveConfigFile = "modbus_slave_config.json";

        public static async Task SaveMasterConfigAsync(MasterConfig config, string? directory = null)
        {
            string path = GetConfigPath(MasterConfigFile, directory);
            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
        }

        public static async Task<MasterConfig?> LoadMasterConfigAsync(string? directory = null)
        {
            string path = GetConfigPath(MasterConfigFile, directory);
            if (!File.Exists(path)) return null;

            string json = await File.ReadAllTextAsync(path);
            return JsonSerializer.Deserialize<MasterConfig>(json);
        }

        public static async Task SaveSlaveConfigAsync(SlaveConfig config, string? directory = null)
        {
            string path = GetConfigPath(SlaveConfigFile, directory);
            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
        }

        public static async Task<SlaveConfig?> LoadSlaveConfigAsync(string? directory = null)
        {
            string path = GetConfigPath(SlaveConfigFile, directory);
            if (!File.Exists(path)) return null;

            string json = await File.ReadAllTextAsync(path);
            return JsonSerializer.Deserialize<SlaveConfig>(json);
        }

        private static string GetConfigPath(string filename, string? directory)
        {
            directory ??= AppContext.BaseDirectory;
            return Path.Combine(directory, filename);
        }
    }

    public class MasterConfig
    {
        public ConnectionConfig Connection { get; set; } = new();
        public List<DocumentConfig> Documents { get; set; } = [];
    }

    public class SlaveConfig
    {
        public int ServerPort { get; set; } = 502;
        public string ServerMode { get; set; } = "TCP";
        public byte UnitId { get; set; } = 1;
        public List<RegisterConfig> Registers { get; set; } = [];
    }

    public class DocumentConfig
    {
        public byte SlaveId { get; set; } = 1;
        public PointType PointType { get; set; } = PointType.HoldingRegister;
        public int StartAddress { get; set; }
        public int Length { get; set; } = 10;
        public DisplayFormat DisplayFormat { get; set; } = DisplayFormat.Integer;
    }

    public class RegisterConfig
    {
        public int Address { get; set; }
        public string PhysicalAddress { get; set; } = string.Empty;
        public PointType PointType { get; set; }
        public ushort Value { get; set; }
    }
}
