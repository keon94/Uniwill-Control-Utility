using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UCU.Storage;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// One-time move of the settings from .NET's user.config into the config store. It runs
    /// while the store holds no settings yet, takes the newest version's user.config and copies
    /// the values of settings this build knows. To be deleted once installs have moved.
    /// </summary>
    internal static class UserConfigImport
    {
        /// <summary>The line to log, or null when the store already has settings.</summary>
        public static string? Run(IConfigStore store, IEnumerable<string> settingNames)
        {
            if (store.Read(StoreSettingsProvider.Section).Count > 0)
                return null;

            string? file = NewestUserConfig();
            if (file is null)
                return "settings: no user.config to import, starting from defaults";

            var known = settingNames.ToHashSet(StringComparer.Ordinal);
            Dictionary<string, string?> values;
            try
            {
                values = Values(file).Where(pair => known.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
            }
            catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
            {
                return $"settings: {file} could not be read ({ex.Message}), starting from defaults";
            }
            store.Write(StoreSettingsProvider.Section, values);
            return $"settings: imported {values.Count} from {file}";
        }

        /// <summary>A user.config's setting values by name, as stored (their string form).</summary>
        internal static Dictionary<string, string> Values(string path) =>
            XDocument.Load(path).Root?.Element("userSettings")?.Descendants("setting")
                .Where(setting => !string.IsNullOrEmpty(setting.Attribute("name")?.Value))
                .GroupBy(setting => setting.Attribute("name")!.Value)
                .ToDictionary(group => group.Key, group => group.Last().Element("value")?.Value ?? "")
            ?? new Dictionary<string, string>();

        /// <summary>The highest version's user.config of this app, roaming or local; null when none.</summary>
        private static string? NewestUserConfig()
        {
            try
            {
                string current = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
                string identity = Path.GetDirectoryName(Path.GetDirectoryName(current))!;
                return Directory.EnumerateDirectories(identity)
                    .Select(directory => (Version: Version.TryParse(Path.GetFileName(directory), out Version? version) ? version : null,
                                          File: Path.Combine(directory, "user.config")))
                    .Where(candidate => candidate.Version is not null && File.Exists(candidate.File))
                    .OrderByDescending(candidate => candidate.Version)
                    .Select(candidate => candidate.File)
                    .FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ConfigurationErrorsException)
            {
                return null;
            }
        }
    }
}
