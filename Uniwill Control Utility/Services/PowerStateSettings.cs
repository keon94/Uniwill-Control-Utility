using System;
using UCU.Core.Power;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The Automations page's choices for one power source: the preset, the GPU preference
    /// and the internal panel's refresh rate. Startup, charger changes and resume all read
    /// them here, so both sources resolve the same way everywhere.
    /// </summary>
    /// <param name="Preset">Preset key, or empty / "None" to keep the current preset.</param>
    /// <param name="GpuPowerSaving">A <see cref="GpuPowerSavingMode"/> value; NoChange skips it.</param>
    /// <param name="RefreshRateHz">Panel rate; 0 or less skips it.</param>
    internal sealed record PowerStateSettings(string Preset, int GpuPowerSaving, int RefreshRateHz)
    {
        /// <summary>True when the preset row names a preset to apply.</summary>
        public bool HasPreset =>
            !string.IsNullOrEmpty(Preset) && !string.Equals(Preset, "None", StringComparison.OrdinalIgnoreCase);

        /// <summary>The saved choices for <paramref name="source"/>.</summary>
        public static PowerStateSettings For(PowerSourceKind source)
        {
            Settings s = Settings.Default;
            return source == PowerSourceKind.Battery
                ? new(s.dcPreset, s.GpuPowerSavingBattery, s.RefreshRateBattery)
                : new(s.acPreset, s.GpuPowerSavingPluggedIn, s.RefreshRatePluggedIn);
        }
    }
}
