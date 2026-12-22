using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Moves a game's CPU and GPU settings from the Adaptive page's own fields (CpuEnabled,
    /// CpuSustained, ..., GpuNormal, GpuTunerAirProfileId) into the two tuning halves the
    /// Presets editor edits, in the raw JSON before it is read.
    ///
    /// Both halves get the same values, except the external tuner's profile, which was
    /// already per cooling. The GPU values come from the Normal-mode block: a half keeps one
    /// TGP and folds Dynamic Boost in Power Boost mode. The switch is on when CPU or GPU
    /// was; a game that had only CPU tuning on now also applies the GPU values it stored.
    /// </summary>
    internal static class AdaptiveTuningMigration
    {
        // The Adaptive fields the halves replace; each is dropped once moved.
        private static readonly string[] LegacyFields =
        {
            "CpuEnabled", "CpuSustained", "CpuBoost", "CpuTjMax", "CpuCoUnified", "CpuCoMode", "CpuCoPerCore",
            "CpuCoUnifiedValue", "CpuCoCcd0", "CpuCoCcd1", "CpuPl1", "CpuPl2", "CpuUndervolt",
            "GpuEnabled", "GpuNormal", "GpuBoost", "GpuTunerAirProfileId", "GpuTunerWaterProfileId",
        };

        /// <summary>The JSON with every game moved over, or the same string when none needed it.</summary>
        public static string Migrate(string json)
        {
            if (!json.Contains("\"CpuEnabled\""))
                return json;

            if (JsonConvert.DeserializeObject<JObject>(json) is not { } presets)
                return json;

            bool changed = false;
            foreach (JProperty game in presets.Properties())
            {
                if (game.Value is JObject preset && preset["TuningAir"] is null && preset["CpuEnabled"] is not null)
                {
                    MigrateGame(preset);
                    changed = true;
                }
            }

            return changed ? JsonConvert.SerializeObject(presets, Formatting.Indented) : json;
        }

        private static void MigrateGame(JObject preset)
        {
            preset["CpuTuningEnabled"] = preset.Value<bool?>("CpuEnabled") == true;
            preset["GpuTuningEnabled"] = preset.Value<bool?>("GpuEnabled") == true;
            preset["TuningAir"] = HalfFrom(preset, preset["GpuTunerAirProfileId"]);
            preset["TuningWater"] = HalfFrom(preset, preset["GpuTunerWaterProfileId"]);

            foreach (string field in LegacyFields)
                preset.Remove(field);
        }

        /// <summary>A half in <see cref="Models.CustomPreset"/>'s own field names.</summary>
        private static JObject HalfFrom(JObject preset, JToken? tunerProfileId)
        {
            var gpu = preset["GpuNormal"] as JObject ?? new JObject();
            var half = new JObject
            {
                ["CpuSustained"] = preset["CpuSustained"] ?? 75,
                ["CpuBoost"] = preset["CpuBoost"] ?? 85,
                ["CpuTjMax"] = preset["CpuTjMax"] ?? 95,
                ["CpuCoUnified"] = preset["CpuCoUnified"] ?? false,
                ["CpuCoMode"] = preset["CpuCoMode"] ?? 1,
                ["CpuCoPerCore"] = preset["CpuCoPerCore"] ?? new JArray(),
                ["CpuCoUnifiedValue"] = preset["CpuCoUnifiedValue"] ?? 0,
                ["CpuCoCcd0"] = preset["CpuCoCcd0"] ?? 0,
                ["CpuCoCcd1"] = preset["CpuCoCcd1"] ?? 0,
                ["IntelPl1"] = preset["CpuPl1"] ?? 45,
                ["IntelPl2"] = preset["CpuPl2"] ?? 60,
                ["GpuTgp"] = gpu["Tgp"] ?? 150,
                ["GpuDynamicBoost"] = gpu["DynamicBoost"] ?? false,
                ["GpuDbOffset"] = gpu["DbOffset"] ?? 0,
                ["GpuCoreOffset"] = gpu["CoreClock"] ?? 0,
                ["GpuMemOffset"] = gpu["MemClock"] ?? 0,
                ["VfCurveOffsets"] = gpu["VfCurveOffsets"] ?? new JObject(),
            };

            if (tunerProfileId is { Type: JTokenType.String })
                half["GpuTunerProfileId"] = tunerProfileId;

            return half;
        }
    }
}
