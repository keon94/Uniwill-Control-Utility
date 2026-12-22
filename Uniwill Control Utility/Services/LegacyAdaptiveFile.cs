using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Reads the adaptivePresets.json earlier builds kept, converting each older shape on the
    /// way (flat GPU and BetterRGB fields, the Adaptive page's own CPU/GPU fields, then
    /// <see cref="AdaptivePreset.Normalize"/>). Used once, by <see cref="JsonFileImport"/>.
    /// </summary>
    internal static class LegacyAdaptiveFile
    {
        public static Dictionary<string, AdaptivePreset> Load(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            string migrated = AdaptiveTuningMigration.Migrate(MigrateBetterRgbFieldsToJson(MigrateGpuFieldsToJson(json)));
            var presets = JsonConvert.DeserializeObject<Dictionary<string, AdaptivePreset>>(migrated) ?? new();
            foreach (AdaptivePreset preset in presets.Values)
                preset.Normalize();
            return presets;
        }
        /// <summary>
        /// Migrates old flat BetterRGB fields (KbBetterRgbEnabled, ...) to the nested
        /// KbBetterRgb object in the raw JSON before deserialization.
        /// </summary>
        private static string MigrateBetterRgbFieldsToJson(string json)
        {
            // Quick check: if the JSON already has the nested object, it's already migrated
            if (json.Contains("\"KbBetterRgb\":"))
                return json;

            // Check if there are any old-format BetterRGB fields to migrate
            if (!json.Contains("\"KbBetterRgbEnabled\""))
                return json;

            var tokens = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(json);
            if (tokens == null)
                return json;

            bool changed = false;

            foreach (var property in tokens.Properties())
            {
                var preset = property.Value as Newtonsoft.Json.Linq.JObject;
                if (preset == null)
                    continue;

                if (preset["KbBetterRgbEnabled"] == null)
                    continue;

                // Carry the flat fields over; per-effect params start at defaults
                var br = new Newtonsoft.Json.Linq.JObject
                {
                    ["Enabled"] = preset["KbBetterRgbEnabled"],
                    ["Mode"] = preset["KbBetterRgbMode"] ?? "Breathing",
                    ["Fps"] = preset["KbBetterRgbFps"] ?? 30,
                    ["BrightnessPercent"] = preset["KbBetterRgbBrightness"] ?? 100,
                    ["BreathColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["ReactiveColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["RippleColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["RainColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["MatrixColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["StaticZoneColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["QuicksandColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["CurrentColors"] = preset["KbBetterRgbMultiColors"] ?? ""
                };

                preset.Remove("KbBetterRgbEnabled");
                preset.Remove("KbBetterRgbMode");
                preset.Remove("KbBetterRgbFps");
                preset.Remove("KbBetterRgbBrightness");
                preset.Remove("KbBetterRgbColor");
                preset.Remove("KbBetterRgbMultiColors");

                preset["KbBetterRgb"] = br;
                changed = true;
            }

            if (!changed)
                return json;

            return JsonConvert.SerializeObject(tokens, Newtonsoft.Json.Formatting.Indented);
        }

        /// <summary>
        /// Migrates old flat GPU fields (GpuTgp, GpuDynamicBoost, etc.) to the new
        /// mode-aware GpuNormal/GpuBoost structure in the raw JSON before deserialization.
        /// </summary>
        private static string MigrateGpuFieldsToJson(string json)
        {
            // Quick check: if the JSON already has GpuNormal, it's already migrated
            if (json.Contains("\"GpuNormal\""))
                return json;

            // Check if there are any old-format GPU fields to migrate
            if (!json.Contains("\"GpuTgp\""))
                return json;

            var tokens = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(json);
            if (tokens == null)
                return json;

            bool changed = false;

            foreach (var property in tokens.Properties())
            {
                var preset = property.Value as Newtonsoft.Json.Linq.JObject;
                if (preset == null)
                    continue;

                var gpuTgp = preset["GpuTgp"];
                if (gpuTgp == null)
                    continue;

                // Build GpuNormal from old flat fields - migrate VfCurveName to empty VfCurveOffsets dict
                var gpuNormal = new Newtonsoft.Json.Linq.JObject
                {
                    ["Tgp"] = preset["GpuTgp"] ?? new Newtonsoft.Json.Linq.JValue(150),
                    ["DynamicBoost"] = preset["GpuDynamicBoost"] ?? false,
                    ["DbOffset"] = preset["GpuDbOffset"] ?? 5,
                    ["CoreClock"] = preset["GpuCoreClock"] ?? 0,
                    ["MemClock"] = preset["GpuMemClock"] ?? 0,
                    ["VfCurveOffsets"] = new Newtonsoft.Json.Linq.JObject()
                };

                // GpuBoost starts with defaults (Tgp=200, no DB)
                var gpuBoost = new Newtonsoft.Json.Linq.JObject
                {
                    ["Tgp"] = new Newtonsoft.Json.Linq.JValue(200),
                    ["DynamicBoost"] = false,
                    ["DbOffset"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["CoreClock"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["MemClock"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["VfCurveOffsets"] = new Newtonsoft.Json.Linq.JObject()
                };

                // Remove old flat fields
                preset.Remove("GpuTgp");
                preset.Remove("GpuDynamicBoost");
                preset.Remove("GpuDbOffset");
                preset.Remove("GpuCoreClock");
                preset.Remove("GpuMemClock");
                preset.Remove("GpuVfCurveName");

                // Add new mode-aware fields
                preset["GpuNormal"] = gpuNormal;
                preset["GpuBoost"] = gpuBoost;
                changed = true;
            }

            if (!changed)
                return json;

            return JsonConvert.SerializeObject(tokens, Newtonsoft.Json.Formatting.Indented);
        }
    }
}