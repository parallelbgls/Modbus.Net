using System.Text.Json;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Window-level settings that outlive a document: the last connection parameters
    ///     (so Connection Details is pre-filled next launch) and the Auto-Start state
    ///     (Connection ▸ Auto-Start, docs/modscansim-parity.md §1).
    /// </summary>
    public sealed class ModScanAppSettings
    {
        public ConnectionSettings LastConnection { get; set; } = new();

        /// <summary>Connection ▸ Auto-Start ▸ Enable / Disable state.</summary>
        public bool AutoStartEnabled { get; set; }

        /// <summary>Path of the Auto-Start configuration file (created by Save Config).</summary>
        public string? AutoStartConfigFile { get; set; }

        /// <summary>View ▸ Config appearance (Colors ×3 + Font), persisted across launches.</summary>
        public DisplayAppearance Appearance { get; set; } = new();

        /// <summary>File ▸ Print Setup: fixed snapshot output path (null = ask when printing).</summary>
        public string? PrintOutputPath { get; set; }
    }

    /// <summary>
    ///     JSON store for <see cref="ModScanAppSettings" />, next to the recent-file list.
    ///     Versioned envelope + atomic write, same shape as <see cref="DocumentFile" />.
    /// </summary>
    public static class AppSettingsStore
    {
        /// <summary>Current on-disk schema version.</summary>
        public const int FormatVersion = 1;

        /// <summary>Per-user location used by the running app.</summary>
        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ModScanSharp",
            "settings.json");

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        };

        private sealed class Envelope
        {
            public int Version { get; set; } = FormatVersion;

            public ModScanAppSettings? Settings { get; set; }
        }

        public static string ToJson(ModScanAppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return JsonSerializer.Serialize(new Envelope { Settings = settings }, Options);
        }

        /// <summary>
        ///     Parse settings. Malformed JSON / a missing body / a newer version all yield
        ///     defaults — a damaged settings file must never block the window from opening.
        /// </summary>
        public static ModScanAppSettings FromJson(string json)
        {
            try
            {
                Envelope? envelope = JsonSerializer.Deserialize<Envelope>(json, Options);
                if (envelope?.Settings is null || envelope.Version > FormatVersion)
                {
                    return new ModScanAppSettings();
                }

                return envelope.Settings;
            }
            catch (JsonException)
            {
                return new ModScanAppSettings();
            }
        }

        public static ModScanAppSettings Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new ModScanAppSettings();
                return FromJson(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ModScanAppSettings();
            }
        }

        public static void Save(string path, ModScanAppSettings settings)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
            if (directory.Length > 0)
            {
                Directory.CreateDirectory(directory);
            }

            string temp = path + ".tmp";
            File.WriteAllText(temp, ToJson(settings));
            File.Move(temp, path, overwrite: true);
        }
    }
}
