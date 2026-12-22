using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using UCU.Storage;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// One-time move of the JSON files earlier builds kept into the config store: each file
    /// goes into its section while that section is still empty, converted to the current
    /// shapes on the way. The files stay where they are. To be deleted once installs have moved.
    /// </summary>
    internal static class JsonFileImport
    {
        /// <summary>From the user's own %APPDATA%\UCU and %LOCALAPPDATA%\UCU.</summary>
        public static List<string> Run(IConfigStore store) => Run(store,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU"));

        /// <summary>A line to log per file imported or found unreadable.</summary>
        internal static List<string> Run(IConfigStore store, string roamingFolder, string localFolder)
        {
            string Roaming(string name) => Path.Combine(roamingFolder, name);
            string Local(string name) => Path.Combine(localFolder, name);

            var lines = new List<string>();
            Import(store, lines, AdaptivePresetManager.Section, Roaming("adaptivePresets.json"), path =>
                LegacyAdaptiveFile.Load(path).ToDictionary(game => game.Key, game => AdaptivePresetManager.Serialize(game.Value)));
            Import(store, lines, PowerProfileStore.Section, Local("power_profiles.json"), path =>
            {
                List<PowerProfile> profiles = JsonSerializer.Deserialize<List<PowerProfile>>(File.ReadAllText(path)) ?? new();
                foreach (PowerProfile profile in profiles)
                {
                    profile.Air.Normalize();
                    profile.Water.Normalize();
                }
                PowerProfileStore.Save(store, profiles);
                return null;
            });
            Import(store, lines, AdaptiveCustomApps.Section, Roaming("adaptive_custom_apps.json"), path =>
                (JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? new JsonArray())
                    .OfType<JsonObject>()
                    .Where(app => app["Name"] is not null)
                    .ToDictionary(app => (string)app["Name"]!, app => app.ToJsonString()));
            Import(store, lines, AdaptiveRemovedGames.Section, Roaming("adaptive_removed_games.json"), path =>
                (JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) ?? Array.Empty<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(name => name, _ => ""));
            return lines;
        }

        /// <summary>Rows from <paramref name="read"/> go into the section; null means it stored them itself.</summary>
        private static void Import(IConfigStore store, List<string> lines, string section, string path, Func<string, Dictionary<string, string>?> read)
        {
            if (!File.Exists(path) || store.Read(section).Count > 0)
                return;

            try
            {
                if (read(path) is { } rows)
                    store.Replace(section, rows);
                lines.Add($"config: imported {store.Read(section).Count} into '{section}' from {path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or Newtonsoft.Json.JsonException)
            {
                lines.Add($"config: {path} could not be imported ({ex.Message}); '{section}' starts empty");
            }
        }
    }
}
