using System;
using System.Collections.Generic;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The app's one view of the power profiles: the stored catalog, kept in memory and
    /// refreshed on every save, and which cooling variant applies right now. Everything
    /// that turns a stored preset key into settings goes through here.
    /// </summary>
    public static class PresetProfiles
    {
        private static readonly object Gate = new();
        private static PowerProfileCatalog? _catalog;

        /// <summary>Raised after the profiles were saved (the tray and pages rebuild their lists).</summary>
        public static event EventHandler? Changed;

        public static PowerProfileCatalog Catalog
        {
            get
            {
                lock (Gate)
                    return _catalog ??= new PowerProfileCatalog(PowerProfileStore.Load());
            }
        }

        public static void Save(IReadOnlyList<PowerProfile> profiles)
        {
            lock (Gate)
            {
                PowerProfileStore.Save(profiles);
                _catalog = new PowerProfileCatalog(profiles);
            }

            Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Drops the cached catalog after the file was replaced (a backup restore).</summary>
        public static void Reload()
        {
            lock (Gate)
                _catalog = null;

            Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>The key of the preset the machine runs: a game's while it has one, else the user's own (the one a game tunes over, while it does).</summary>
        public static string RunningKey => AdaptiveGame.Preset ?? AdaptiveGame.TunedPreset ?? Settings.Default.presetProfile;

        /// <summary>Water while any liquid cooler is attached, Air otherwise.</summary>
        public static CoolingVariant CurrentVariant =>
            Cooling.LiquidCoolers.VariantFor(App.GetService<IEnumerable<Cooling.ILiquidCooler>>() ?? Array.Empty<Cooling.ILiquidCooler>());

        /// <summary>Saves the user's preset, which startup restores, and remembers it as the last used in its category.</summary>
        public static void SaveChoice(string key)
        {
            Settings.Default.presetProfile = key;
            Settings.Default.lastUsedPresets = Catalog.WithLastUsed(Settings.Default.lastUsedPresets, key);
            Settings.Default.Save();
        }

        /// <summary>The Performance button's next preset: the one last used in the next category.</summary>
        public static PresetSelection InNextCategory =>
            Catalog.InNextCategory(Settings.Default.presetProfile, Settings.Default.lastUsedPresets);

        /// <summary>Resolves a stored key.</summary>
        public static PresetSelection? Resolve(string? key) => Catalog.Resolve(key);

        /// <summary>The settings a key applies now: null for a Default (the firmware's own table).</summary>
        public static CustomPreset? SettingsFor(PresetSelection selection) => selection.Profile?.For(CurrentVariant);

        /// <summary>The same for the preset the machine runs.</summary>
        public static CustomPreset? RunningHalf => Resolve(RunningKey) is { } running ? SettingsFor(running) : null;

    }
}
