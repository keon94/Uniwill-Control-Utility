using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// Persists the custom power profiles to <c>%LOCALAPPDATA%\UCU\power_profiles.json</c>.
    /// The first load on a machine without that file builds it from the old Custom slots
    /// (see <see cref="LegacyCustomPresetMigration"/>); the old files are left untouched,
    /// so an older build still finds its presets.
    /// </summary>
    public static class PowerProfileStore
    {
        private const string FileName = "power_profiles.json";

        private static readonly JsonSerializerOptions SerializeOptions = new() { WriteIndented = true };

        private static string FilePath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU", FileName);

        public static List<PowerProfile> Load() =>
            LoadFrom(FilePath, () => LegacyCustomPresetMigration.FromSlots(
                CustomPresetStore.Load(PresetMode.Normal), CustomPresetStore.Load(PresetMode.Boost)));

        public static void Save(IEnumerable<PowerProfile> profiles) => SaveTo(FilePath, profiles);

        /// <summary>
        /// Reads the profiles in <paramref name="path"/>. A missing file is built by
        /// <paramref name="migrate"/> and written once; a corrupt one loads as empty and is
        /// left on disk for inspection.
        /// </summary>
        internal static List<PowerProfile> LoadFrom(string path, Func<List<PowerProfile>> migrate)
        {
            if (!File.Exists(path))
            {
                var migrated = migrate();
                SaveTo(path, migrated);
                return migrated;
            }

            try
            {
                var profiles = JsonSerializer.Deserialize<List<PowerProfile>>(File.ReadAllText(path)) ?? new();
                foreach (var profile in profiles)
                {
                    profile.Air.Normalize();
                    profile.Water.Normalize();
                }
                return profiles;
            }
            catch (JsonException ex)
            {
                Serilog.Log.Warning(ex, "[Presets] {Path} is unreadable; starting with no custom profiles", path);
                return new();
            }
        }

        internal static void SaveTo(string path, IEnumerable<PowerProfile> profiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicJsonFile.Write(path, JsonSerializer.Serialize(profiles.ToList(), SerializeOptions));
        }
    }

    /// <summary>Turns the old five-slot Custom pools into Gaming profiles.</summary>
    public static class LegacyCustomPresetMigration
    {
        public const PresetCategory TargetCategory = PresetCategory.Gaming;

        /// <summary>
        /// One profile per saved slot (an untouched slot is skipped), with both cooling
        /// variants set to the slot's values. Slots holding identical settings become one
        /// profile that answers to all their old keys.
        /// </summary>
        public static List<PowerProfile> FromSlots(CustomPreset[] normal, CustomPreset[] boost)
        {
            var profiles = new List<PowerProfile>();
            var bySettings = new Dictionary<string, PowerProfile>();

            foreach (var (preset, slot, mode) in SavedSlots(normal, PresetMode.Normal).Concat(SavedSlots(boost, PresetMode.Boost)))
            {
                string settings = JsonSerializer.Serialize(preset);
                string legacyKey = PresetProfileApplier.CustomProfileKey(slot, mode);

                if (!bySettings.TryGetValue(settings, out var profile))
                {
                    profile = new PowerProfile
                    {
                        Category = TargetCategory,
                        Name = mode == PresetMode.Boost ? $"Custom {slot + 1} Boost" : $"Custom {slot + 1}",
                        Air = JsonSerializer.Deserialize<CustomPreset>(settings)!,
                        Water = JsonSerializer.Deserialize<CustomPreset>(settings)!,
                    };
                    bySettings.Add(settings, profile);
                    profiles.Add(profile);
                }

                profile.LegacyKeys.Add(legacyKey);
            }

            return profiles;
        }

        private static IEnumerable<(CustomPreset Preset, int Slot, PresetMode Mode)> SavedSlots(CustomPreset[] slots, PresetMode mode) =>
            slots.Select((preset, slot) => (preset, slot, mode)).Where(s => s.preset.HasChanges);
    }
}
