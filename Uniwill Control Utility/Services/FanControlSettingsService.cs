using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Loads and saves the Fan Control page's two fan profiles, Air and Water. Like a preset's
    /// halves, Water applies while a liquid cooler is attached and Air otherwise
    /// (<see cref="PresetProfiles.CurrentVariant"/>).
    /// <para>
    /// One config document ("fan-control") holds both: the Air profile at the top level and
    /// the Water profile in a "Water" object. Until Water is first saved it reads as a copy of Air.
    /// </para>
    /// </summary>
    public static class FanControlSettingsService
    {
        private const string WaterKey = "Water";

        private static readonly ConfigDocument Document = ConfigDocument.Named("fan-control");

        /// <summary>
        /// Raised whenever settings are saved. Used by the Fan Control page to
        /// sync its UI when changes come from external callers (e.g., tray menu).
        /// </summary>
        public static event EventHandler? SettingsChanged;

        /// <summary>The fan profile for the cooling attached now.</summary>
        public static FanControlSettings Load() => Load(PresetProfiles.CurrentVariant);

        public static FanControlSettings Load(CoolingVariant cooling)
        {
            try
            {
                if (Document.Read() is { } json)
                    return Parse(json, cooling);
            }
            catch
            {
                // If loading fails, return defaults
            }
            return new FanControlSettings { Cooling = cooling };
        }

        /// <summary>Saves the profile to the cooling it was loaded for; the other profile is kept.</summary>
        public static void Save(FanControlSettings settings)
        {
            try
            {
                Document.Update(existing => Merge(existing, settings));
                SettingsChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to save fan control settings: {ex.Message}");
            }
        }

        /// <summary>Reads one cooling's profile from the document.</summary>
        internal static FanControlSettings Parse(string json, CoolingVariant cooling)
        {
            JObject root = JObject.Parse(json);
            JToken profile = cooling == CoolingVariant.Water && root[WaterKey] is JObject water ? water : root;

            FanControlSettings settings = profile.ToObject<FanControlSettings>() ?? new FanControlSettings();
            settings.Cooling = cooling;
            settings.Normalize();
            return settings;
        }

        /// <summary>The document's new text: <paramref name="settings"/> in its cooling's place, the other profile as it was.</summary>
        internal static string Merge(string? existingJson, FanControlSettings settings)
        {
            JObject root = string.IsNullOrWhiteSpace(existingJson) ? new JObject() : JObject.Parse(existingJson);
            JObject profile = JObject.FromObject(settings);

            if (settings.Cooling == CoolingVariant.Water)
            {
                root[WaterKey] = profile;
            }
            else
            {
                if (root[WaterKey] is JObject water)
                    profile[WaterKey] = water;
                root = profile;
            }

            return root.ToString(Formatting.Indented);
        }
    }
}
