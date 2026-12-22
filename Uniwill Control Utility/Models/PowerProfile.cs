using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// A power preset category. Each one is a firmware base mode: applying any profile in
    /// it first selects that mode, then applies the profile's own settings on top.
    /// </summary>
    public enum PresetCategory
    {
        Office,
        Gaming,
        Turbo
    }

    /// <summary>Which half of a profile applies: Water while the cooler is connected, Air otherwise.</summary>
    public enum CoolingVariant
    {
        Air,
        Water
    }

    /// <summary>
    /// A named power profile inside a category, with one set of settings per cooling variant.
    /// Every category also has a built-in, read-only Default profile (the firmware's stock
    /// mode); it is never stored, see <see cref="PowerProfileKey"/>.
    /// </summary>
    public sealed class PowerProfile
    {
        public const string DefaultName = "Default";

        public Guid Id { get; set; } = Guid.NewGuid();

        // Written by name so the file reads "Gaming"; a number from an earlier build still loads.
        [JsonConverter(typeof(JsonStringEnumConverter<PresetCategory>))]
        public PresetCategory Category { get; set; }

        public string Name { get; set; } = "";

        public CustomPreset Air { get; set; } = new();

        public CustomPreset Water { get; set; } = new();

        /// <summary>The keyboard backlight this profile sets on either cooling; null leaves it alone.</summary>
        public KeyboardLighting? Keyboard { get; set; }

        /// <summary>The light bar this profile sets on either cooling; null leaves it alone.</summary>
        public LightBarLighting? LightBar { get; set; }
        /// <summary>
        /// The pre-category preset keys this profile replaced ("Custom 2", "Custom 2 (Boost)"),
        /// so automations, shortcuts and settings that still name them keep resolving.
        /// </summary>
        public List<string> LegacyKeys { get; set; } = new();

        [JsonIgnore]
        public string Key => PowerProfileKey.ForProfile(Id);

        public CustomPreset For(CoolingVariant variant) => variant == CoolingVariant.Water ? Water : Air;

        /// <summary>How a profile is named everywhere in the UI: "Gaming (Quiet)".</summary>
        public static string DisplayName(PresetCategory category, string name) => $"{category} ({name})";
    }

    /// <summary>
    /// The string a preset reference is stored as (settings, automations, shortcuts). The
    /// category names alone keep meaning the Default profiles, exactly as before categories
    /// existed; a custom profile is "profile:&lt;id&gt;".
    /// </summary>
    public static class PowerProfileKey
    {
        private const string ProfilePrefix = "profile:";

        public static string ForDefault(PresetCategory category) => category.ToString();

        public static string ForProfile(Guid id) => ProfilePrefix + id.ToString("D");

        /// <summary>A category name only: Enum.TryParse alone would also accept "1".</summary>
        public static bool TryParseDefault(string? key, out PresetCategory category)
        {
            string? name = Enum.GetNames<PresetCategory>()
                .FirstOrDefault(n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
            category = name is null ? default : Enum.Parse<PresetCategory>(name);
            return name is not null;
        }

        public static bool TryParseProfile(string? key, out Guid id)
        {
            id = Guid.Empty;
            return key is not null
                && key.StartsWith(ProfilePrefix, StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(key.AsSpan(ProfilePrefix.Length), out id);
        }
    }
}
