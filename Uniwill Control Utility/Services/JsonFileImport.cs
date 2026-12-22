using System;
using System.Collections.Generic;
using System.IO;
using UCU.Storage;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// One-time move of the device settings files earlier builds kept into config documents:
    /// each file's text goes into its document while that document is still absent, as it is
    /// (every owner reads its older shapes itself). The files stay where they are. To be
    /// deleted once installs have moved.
    /// </summary>
    internal static class JsonFileImport
    {
        // The document each file becomes, by folder: %APPDATA%\UCU, then %LOCALAPPDATA%\UCU.
        private static readonly (string File, string Document)[] Roaming =
        {
            ("fancontrol_settings.json", "fan-control"),
            ("keyboard_settings.json", "keyboard"),
            ("keyboard_saved_settings.json", "keyboard-before-game"),
            ("bs2pro_settings.json", "flydigi-bs2pro"),
            ("bs1_settings.json", "flydigi-bs1"),
            ("watercooler_settings.json", "hydro-ui"),
        };

        private static readonly (string File, string Document)[] Local =
        {
            ("overlay.json", "overlay"),
            ("power_contract.json", "power-contract"),
            ("vf_presets.json", "vf-presets"),
            ("vf_stock.json", "vf-stock"),
            ("watchers.json", "watchers"),
            ("shortcuts.json", "shortcuts"),
        };

        /// <summary>From the user's own %APPDATA%\UCU and %LOCALAPPDATA%\UCU.</summary>
        public static List<string> Run(IConfigStore store) => Run(store,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU"));

        /// <summary>A line to log per file moved or found unreadable.</summary>
        internal static List<string> Run(IConfigStore store, string roamingFolder, string localFolder)
        {
            var lines = new List<string>();
            IReadOnlyDictionary<string, string> existing = store.Read(ConfigDocument.Section);
            foreach ((string folder, (string File, string Document)[] files) in new[] { (roamingFolder, Roaming), (localFolder, Local) })
            {
                foreach ((string file, string document) in files)
                {
                    string path = Path.Combine(folder, file);
                    if (existing.ContainsKey(document) || !File.Exists(path))
                        continue;

                    try
                    {
                        new ConfigDocument(store, document).Write(File.ReadAllText(path));
                        lines.Add($"config: imported {path} as document '{document}'");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        lines.Add($"config: {path} could not be imported ({ex.Message}); '{document}' starts empty");
                    }
                }
            }
            return lines;
        }
    }
}
