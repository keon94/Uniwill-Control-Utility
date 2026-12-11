using System;
using UCU.Core.Power;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The Automations page's choices for one power source: the preset, the GPU preference
    /// and the internal panel's refresh rate. Startup, charger changes and resume all read
    /// them here, so the three sources resolve the same way everywhere.
    /// </summary>
    /// <param name="Preset">Preset key, or empty / "None" to keep the current preset.</param>
    /// <param name="GpuPowerSaving">A <see cref="GpuPowerSavingMode"/> value; NoChange skips it.</param>
    /// <param name="RefreshRateHz">Panel rate; 0 or less skips it.</param>
    internal sealed record PowerStateSettings(string Preset, int GpuPowerSaving, int RefreshRateHz)
    {
        /// <summary>
        /// The USB-C value that defers to the plugged-in (AC) choice. The GPU preference and
        /// panel rate start there.
        /// </summary>
        public const int SameAsAc = -1;

        /// <summary>The USB-C preset value that defers to the AC preset.</summary>
        public const string SameAsAcPreset = "";

        /// <summary>
        /// The USB-C preset until the user picks one: Office (Default), not the AC preset.
        /// The laptop hard-reset each time an AC preset's performance mode ran on the 140 W
        /// USB-C charger, so USB-C starts on the most conservative preset.
        /// </summary>
        public static readonly string UsbCDefaultPreset = CrashRecovery.SafePresetKey;

        /// <summary>True when the preset row names a preset to apply.</summary>
        public bool HasPreset =>
            !string.IsNullOrEmpty(Preset) && !string.Equals(Preset, "None", StringComparison.OrdinalIgnoreCase);

        /// <summary>The saved choices for <paramref name="source"/>.</summary>
        public static PowerStateSettings For(PowerSourceKind source)
        {
            Settings s = Settings.Default;
            PowerStateSettings ac = new(s.acPreset, s.GpuPowerSavingPluggedIn, s.RefreshRatePluggedIn);
            return source switch
            {
                PowerSourceKind.Battery => new(s.dcPreset, s.GpuPowerSavingBattery, s.RefreshRateBattery),
                PowerSourceKind.UsbC => ac.OverriddenBy(new(s.usbcPreset, s.GpuPowerSavingUsbC, s.RefreshRateUsbC)),
                _ => ac,
            };
        }

        /// <summary>These choices, with each of <paramref name="usbC"/>'s that is not "Same as AC" in its place.</summary>
        internal PowerStateSettings OverriddenBy(PowerStateSettings usbC) => new(
            string.IsNullOrEmpty(usbC.Preset) ? Preset : usbC.Preset,
            usbC.GpuPowerSaving == SameAsAc ? GpuPowerSaving : usbC.GpuPowerSaving,
            usbC.RefreshRateHz == SameAsAc ? RefreshRateHz : usbC.RefreshRateHz);
    }
}
