using System.Text.Json;
using System.Text.Json.Serialization;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Persisted state of one ModScan / ModSim document — the classic
    ///     "ModSca1" / "ModSim1" test configuration. The reference program stores
    ///     this in a private binary CArchive blob; this replica deliberately uses a
    ///     readable JSON document instead (user ruling Q4=A: 自定义 JSON 文档格式,
    ///     cross-version readable), with a version field so future changes can
    ///     migrate instead of failing silently.
    /// </summary>
    public sealed class ScanDocumentState
    {
        /// <summary>Document name shown in the title bar and the Window menu ("ModSca1").</summary>
        public string Name { get; set; } = "ModSca1";

        /// <summary>Slave address of the polled device (classic "Device Id:").</summary>
        public int DeviceId { get; set; } = 1;

        /// <summary>One-based start address as typed in the "Address:" box.</summary>
        public int Address { get; set; } = 1;

        /// <summary>Number of points polled.</summary>
        public int Length { get; set; } = 100;

        public PointType PointType { get; set; } = PointType.CoilStatus;

        public DisplayFormat DisplayFormat { get; set; } = DisplayFormat.Decimal;

        public ByteOrder ByteOrder { get; set; } = ByteOrder.BigEndian;

        public bool ShowData { get; set; } = true;

        public bool ShowTraffic { get; set; }

        public bool HexAddresses { get; set; }

        /// <summary>Scan rate in milliseconds (classic "Scan Rate:" with ms/seconds).</summary>
        public int ScanRateMs { get; set; } = 1000;

        /// <summary>
        ///     Protocol Selections 的五项（传输模式 / 方言 / 从站响应超时 / 轮询间隙 / 强制 FC15-16）。
        ///     旧版保存的文档没有这一段，读出即参考件默认值。
        /// </summary>
        public ProtocolSelections Protocol { get; set; } = new();

        /// <summary>Child-window size, so reopening a document restores its geometry.</summary>
        public double WindowWidth { get; set; } = 1200;

        public double WindowHeight { get; set; } = 420;
    }

    /// <summary>
    ///     Reads and writes <see cref="ScanDocumentState"/> as versioned JSON.
    ///     Saving is atomic (temp file + replace) so a crash mid-write cannot
    ///     truncate an existing document.
    /// </summary>
    public static class DocumentFile
    {
        /// <summary>File extension used by File ▸ Save / Open for ModScan documents.</summary>
        public const string ScanExtension = ".modscan";

        /// <summary>File extension used by File ▸ Save / Open for ModSim documents.</summary>
        public const string SimExtension = ".modsim";

        /// <summary>Current on-disk schema version.</summary>
        public const int FormatVersion = 1;

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() },
        };

        /// <summary>Wrapper written to disk — carries the schema version.</summary>
        private sealed class Envelope
        {
            public int Version { get; set; } = FormatVersion;

            public ScanDocumentState? Document { get; set; }
        }

        public static string ToJson(ScanDocumentState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            return JsonSerializer.Serialize(new Envelope { Document = state }, Options);
        }

        /// <summary>
        ///     Parse a document. Throws <see cref="InvalidDataException"/> for
        ///     malformed JSON, a missing document body, or an unsupported version —
        ///     the caller decides how to report it, nothing is swallowed.
        /// </summary>
        public static ScanDocumentState FromJson(string json)
        {
            Envelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<Envelope>(json, Options);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Document is not valid JSON.", ex);
            }

            if (envelope?.Document is null)
                throw new InvalidDataException("Document body is missing.");

            if (envelope.Version > FormatVersion)
                throw new InvalidDataException(
                    $"Document version {envelope.Version} is newer than the supported version {FormatVersion}.");

            return envelope.Document;
        }

        public static void Save(string path, ScanDocumentState state)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string json = ToJson(state);

            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }

        public static ScanDocumentState Load(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return FromJson(File.ReadAllText(path));
        }
    }
}
