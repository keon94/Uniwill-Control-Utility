using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Uniwill_Control_Utility.Services.MVolt
{
    /// <summary>A profile saved in mVolt+; applied by id, shown by name.</summary>
    public sealed record MVoltProfile(string Id, string Name);

    /// <summary>The profiles mVolt+ keeps for one GPU (one file per adapter).</summary>
    public sealed record MVoltAdapterProfiles(string AdapterId, string GpuName, IReadOnlyList<MVoltProfile> Profiles);

    /// <summary>Reads mVolt+'s per-adapter profile files.</summary>
    public static class MVoltProfileCatalog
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
        /// The profiles for <paramref name="adapterId"/>, or, when it is unknown or absent,
        /// those of the first adapter that has any.
        /// </summary>
        public static IReadOnlyList<MVoltProfile> ForAdapter(IReadOnlyList<MVoltAdapterProfiles> adapters, string? adapterId) =>
            (adapters.FirstOrDefault(a => string.Equals(a.AdapterId, adapterId, StringComparison.OrdinalIgnoreCase))
                ?? adapters.FirstOrDefault(a => a.Profiles.Count > 0))?.Profiles
            ?? Array.Empty<MVoltProfile>();

        public static MVoltAdapterProfiles? TryParse(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                var profiles = (root["profiles"] as JArray ?? new JArray())
                    .OfType<JObject>()
                    .Select(p => new MVoltProfile((string?)p["id"] ?? "", (string?)p["name"] ?? ""))
                    .Where(p => p.Id.Length > 0 && p.Name.Length > 0)
                    .ToList();
                return new MVoltAdapterProfiles((string?)root["adapter_id"] ?? "", (string?)root["gpu_name"] ?? "", profiles);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        private static bool IsProfileFile(string path)
        {
            string name = Path.GetFileName(path);
            return name.IndexOf(".json", StringComparison.OrdinalIgnoreCase) == name.Length - ".json".Length;
        }
    }
}
