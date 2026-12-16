using System.Text.Json;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>One document entry of an Auto-Start configuration file.</summary>
    public sealed class AutoStartDocumentEntry
    {
        /// <summary>Saved document file this entry restores (File ▸ Save output).</summary>
        public string File { get; set; } = string.Empty;

        /// <summary>Child-window position inside the MDI host (classic "associated screen coordinates").</summary>
        public double Left { get; set; }

        public double Top { get; set; }

        public double Width { get; set; } = 700;

        public double Height { get; set; } = 460;
    }

    /// <summary>
    ///     The classic Auto-Start configuration file (Connection ▸ Auto-Start ▸ Save Config).
    ///     The reference help text defines the content exactly (一手取证,
    ///     `ModScan32.chm` → "AutoStart Save Config" / "AutoStart Enable"):
    ///     a series of document files with their screen coordinates plus the connection
    ///     parameters in effect when the file was created.
    /// </summary>
    public sealed class AutoStartConfig
    {
        /// <summary>
        ///     Connection parameters that were in effect when Save Config ran; Restore Now
        ///     re-establishes them before connecting.
        /// </summary>
        public ConnectionSettings Connection { get; set; } = new();

        public List<AutoStartDocumentEntry> Documents { get; set; } = [];
    }

    /// <summary>
    ///     Reads and writes <see cref="AutoStartConfig" /> as versioned JSON
    ///     (user ruling Q4=A: readable documents instead of the reference's binary blob).
    /// </summary>
    public static class AutoStartConfigFile
    {
        /// <summary>File extension used by Automation ▸ Auto-Start ▸ Save Config / Enable.</summary>
        public const string Extension = ".modscanauto";

        /// <summary>Current on-disk schema version.</summary>
        public const int FormatVersion = 1;

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        };

        private sealed class Envelope
        {
            public int Version { get; set; } = FormatVersion;

            public AutoStartConfig? Config { get; set; }
        }

        public static string ToJson(AutoStartConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            return JsonSerializer.Serialize(new Envelope { Config = config }, Options);
        }

        /// <summary>
        ///     Parse a configuration. Throws <see cref="InvalidDataException" /> for malformed
        ///     JSON, a missing body or an unsupported (newer) version — the caller reports it.
        /// </summary>
        public static AutoStartConfig FromJson(string json)
        {
            Envelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<Envelope>(json, Options);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Auto-Start configuration is not valid JSON.", ex);
            }

            if (envelope?.Config is null)
            {
                throw new InvalidDataException("Auto-Start configuration body is missing.");
            }

            if (envelope.Version > FormatVersion)
            {
                throw new InvalidDataException(
                    $"Auto-Start version {envelope.Version} is newer than the supported version {FormatVersion}.");
            }

            return envelope.Config;
        }

        public static void Save(string path, AutoStartConfig config)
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

        public static AutoStartConfig Load(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return FromJson(File.ReadAllText(path));
        }
    }
}
