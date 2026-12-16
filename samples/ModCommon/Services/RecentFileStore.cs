using System.Text.Json;

namespace ModCommon.Services
{
    /// <summary>
    ///     The File ▸ Recent File list: newest first, de-duplicated (a re-opened
    ///     document moves to the front) and capped. The reference program keeps this
    ///     in the registry; the replica keeps it in a small JSON file so it survives
    ///     restarts without touching the registry (user ruling Q4=A).
    /// </summary>
    public static class RecentFileStore
    {
        /// <summary>How many entries the list keeps.</summary>
        public const int MaxEntries = 10;

        /// <summary>Per-user location used by the running app.</summary>
        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ModScanSharp",
            "recent.json");

        /// <summary>
        ///     Return the list with <paramref name="path"/> moved to the front, duplicates
        ///     (case-insensitive, as on Windows) collapsed and the tail trimmed to
        ///     <see cref="MaxEntries"/>.
        /// </summary>
        public static IReadOnlyList<string> Add(IEnumerable<string> current, string path)
        {
            List<string> result = new List<string> { path };
            foreach (string entry in current)
            {
                if (string.Equals(entry, path, StringComparison.OrdinalIgnoreCase)) continue;
                if (result.Count >= MaxEntries) break;
                result.Add(entry);
            }

            return result;
        }

        /// <summary>Read the persisted list; a missing or unreadable file is an empty list.</summary>
        public static IReadOnlyList<string> Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return [];
                string json = File.ReadAllText(path);
                List<string>? entries = JsonSerializer.Deserialize<List<string>>(json);
                return entries is null ? [] : entries.Take(MaxEntries).ToList();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        /// <summary>Persist the list, creating the folder when needed.</summary>
        public static void Save(string path, IEnumerable<string> entries)
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entries.Take(MaxEntries).ToList()));
            File.Move(temp, path, overwrite: true);
        }
    }
}
