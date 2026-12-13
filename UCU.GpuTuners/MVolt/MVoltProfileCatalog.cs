using System.Text.Json;

namespace UCU.GpuTuners.MVolt
{
    /// <summary>
    /// The profiles mVolt+ keeps for one GPU (one file per adapter), and the id of the one it
    /// applied last, from its window or its command line; empty when it never applied one.
    /// </summary>
    internal sealed record MVoltAdapterProfiles(
        string AdapterId, string GpuName, IReadOnlyList<GpuTunerProfile> Profiles, string LastAppliedProfileId = "");

    /// <summary>Reads mVolt+'s per-adapter profile files.</summary>
    internal static class MVoltProfileCatalog
    {
        /// <summary>
        /// Every adapter's profiles in <paramref name="directory"/>. Only <c>*.json</c> files
        /// are read; mVolt+'s backups (<c>.json.bak</c>, <c>.json.before-….json</c>) are skipped.
        /// </summary>
        public static IReadOnlyList<MVoltAdapterProfiles> Load(string directory) =>
            Directory.EnumerateFiles(directory, "*.json")
                .Where(IsProfileFile)
                .Select(file => TryParse(File.ReadAllText(file)))
                .OfType<MVoltAdapterProfiles>()
                .ToList();

        /// <summary>
        /// The adapter <paramref name="adapterId"/> names, or, when it is unknown or absent, the
        /// first adapter that has profiles; null when there is none.
        /// </summary>
        public static MVoltAdapterProfiles? AdapterFor(IReadOnlyList<MVoltAdapterProfiles> adapters, string? adapterId) =>
            adapters.FirstOrDefault(a => string.Equals(a.AdapterId, adapterId, StringComparison.OrdinalIgnoreCase))
                ?? adapters.FirstOrDefault(a => a.Profiles.Count > 0);

        public static MVoltAdapterProfiles? TryParse(string json)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;
                var profiles = root.ValueKind == JsonValueKind.Object &&
                               root.TryGetProperty("profiles", out JsonElement array) &&
                               array.ValueKind == JsonValueKind.Array
                    ? array.EnumerateArray()
                        .Select(p => new GpuTunerProfile(Text(p, "id"), Text(p, "name")))
                        .Where(p => p.Id.Length > 0 && p.Name.Length > 0)
                        .ToList()
                    : new List<GpuTunerProfile>();
                return new MVoltAdapterProfiles(
                    Text(root, "adapter_id"), Text(root, "gpu_name"), profiles, Text(root, "last_applied_profile_id"));
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";

        /// <summary>A name whose first ".json" is its end: <c>gpu.json</c>, not <c>gpu.json.before-x.json</c>.</summary>
        private static bool IsProfileFile(string path)
        {
            string name = Path.GetFileName(path);
            return name.IndexOf(".json", StringComparison.OrdinalIgnoreCase) == name.Length - ".json".Length;
        }
    }
}
