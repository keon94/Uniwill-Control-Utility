using System.Text.Json;

namespace OpenChassis.GpuTuners.MVolt
{
    /// <summary>The profiles mVolt+ keeps for one GPU (one file per adapter).</summary>
    internal sealed record MVoltAdapterProfiles(string AdapterId, string GpuName, IReadOnlyList<GpuTunerProfile> Profiles);

    /// <summary>Reads mVolt+'s per-adapter profile files.</summary>
    internal static class MVoltProfileCatalog
    {
        /// <summary>
        /// Every adapter's profiles in <paramref name="directory"/>. Only <c>*.json</c> files
        /// are read; mVolt+'s backups (<c>.json.bak</c>, <c>.json.before-….json</c>) are skipped.
        /// A folder that is gone (an update moved mVolt+) or a file mVolt+ holds open reads as
        /// no profiles: the tool's files are outside OpenChassis' control and must not fail a page.
        /// </summary>
        public static IReadOnlyList<MVoltAdapterProfiles> Load(string? directory)
        {
            if (directory is null || !Directory.Exists(directory))
                return Array.Empty<MVoltAdapterProfiles>();

            try
            {
                return Directory.EnumerateFiles(directory, "*.json")
                    .Where(IsProfileFile)
                    .Select(file => TryRead(file) is { } json ? TryParse(json) : null)
                    .OfType<MVoltAdapterProfiles>()
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<MVoltAdapterProfiles>();
            }
        }

        private static string? TryRead(string file)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// The profiles for <paramref name="adapterId"/>, or, when it is unknown or absent,
        /// those of the first adapter that has any.
        /// </summary>
        public static IReadOnlyList<GpuTunerProfile> ForAdapter(IReadOnlyList<MVoltAdapterProfiles> adapters, string? adapterId) =>
            (adapters.FirstOrDefault(a => string.Equals(a.AdapterId, adapterId, StringComparison.OrdinalIgnoreCase))
                ?? adapters.FirstOrDefault(a => a.Profiles.Count > 0))?.Profiles
            ?? Array.Empty<GpuTunerProfile>();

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
                return new MVoltAdapterProfiles(Text(root, "adapter_id"), Text(root, "gpu_name"), profiles);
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
