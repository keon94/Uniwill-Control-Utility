using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// One cooling's Fan Control page settings (its fan profile). The page keeps an Air and
    /// a Water profile in %APPDATA%\UCU\fancontrol_settings.json; see
    /// <see cref="Services.FanControlSettingsService"/>.
    /// </summary>
    public class FanControlSettings
    {
        private const string FallbackPreset = "Balanced";

        /// <summary>
        /// The cooling this profile belongs to. Not stored: the service sets it on load and
        /// saves the profile back to the same cooling.
        /// </summary>
        [JsonIgnore]
        public CoolingVariant Cooling { get; set; }

        /// <summary>
        /// Whether Unified Fan Curve mode is enabled (single curve for both CPU &amp; GPU).
        /// </summary>
        public bool UnifiedMode { get; set; }

        /// <summary>
        /// The curve both fans run in unified mode: one of <see cref="EcFanCurve.DefaultNames"/>
        /// or of <see cref="CustomCurves"/>.
        /// </summary>
        public string UnifiedPreset { get; set; } = FallbackPreset;

        /// <summary>The CPU curve's name when UnifiedMode is false.</summary>
        public string CpuPreset { get; set; } = FallbackPreset;

        /// <summary>The GPU curve's name when UnifiedMode is false.</summary>
        public string GpuPreset { get; set; } = FallbackPreset;

        /// <summary>The user's own curves, offered to the unified, CPU and GPU pickers alike.</summary>
        public List<CustomFanCurve> CustomCurves { get; set; } = new();

        /// <summary>
        /// User-defined CPU temperature thresholds (temp_up values), 11 zone indices.
        /// Null means use defaults from EcFanCurve.CpuTemperatures.
        /// </summary>
        public int[]? CpuTempThresholds { get; set; }

        /// <summary>
        /// User-defined GPU temperature thresholds (temp_up values), 11 zone indices.
        /// Null means use defaults from EcFanCurve.GpuTemperatures.
        /// </summary>
        public int[]? GpuTempThresholds { get; set; }

        /// <summary>
        /// User-defined unified temperature thresholds (temp_up values), 11 zone indices.
        /// Used when UnifiedMode is true. Null means use defaults from EcFanCurve.CpuTemperatures.
        /// </summary>
        public int[]? UnifiedTempThresholds { get; set; }

        /// <summary>
        /// Whether Smart Fan Mode is enabled (software polling loop that drives both fans
        /// from a single temperature source). When true, both fans react to the same sensor
        /// as defined by EcSmartFanTempSource.
        /// </summary>
        public bool EcSmartFanMode { get; set; }

        /// <summary>
        /// Temperature source for Smart Fan Mode: "cpu", "gpu", or "max" (highest of both).
        /// Only meaningful when EcSmartFanMode is true.
        /// </summary>
        public string EcSmartFanTempSource { get; set; } = "max";

        /* -- The single "Custom" slot each picker had before CustomCurves: read, never written. -- */

        [JsonProperty("UnifiedDuties", NullValueHandling = NullValueHandling.Ignore)]
        private int[]? _legacyUnifiedDuties;

        [JsonProperty("CpuDuties", NullValueHandling = NullValueHandling.Ignore)]
        private int[]? _legacyCpuDuties;

        [JsonProperty("GpuDuties", NullValueHandling = NullValueHandling.Ignore)]
        private int[]? _legacyGpuDuties;

        /// <summary>
        /// Brings loaded settings into the current shape: thresholds saved at the previous
        /// default take the current one (see <see cref="EcFanCurve.UpgradeDefaultTemperatures"/>),
        /// the old Custom slots become named curves, and every picker names a curve that exists.
        /// Idempotent; it never writes.
        /// </summary>
        public void Normalize()
        {
            CpuTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(CpuTempThresholds);
            GpuTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(GpuTempThresholds);
            UnifiedTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(UnifiedTempThresholds);

            CustomCurves.RemoveAll(c => c.Duties?.Length != EcFanCurve.ZoneCount);
            UnifiedPreset = AdoptLegacySlot(UnifiedPreset, ref _legacyUnifiedDuties);
            CpuPreset = AdoptLegacySlot(CpuPreset, ref _legacyCpuDuties);
            GpuPreset = AdoptLegacySlot(GpuPreset, ref _legacyGpuDuties);
            DropMissingSelections();
        }

        /// <summary>Whether both would be stored alike.</summary>
        public bool HasSameValues(FanControlSettings other) =>
            JToken.DeepEquals(JToken.FromObject(this), JToken.FromObject(other));

        /// <summary>The curve a name stands for; Balanced for a name this profile does not have.</summary>
        public EcFanCurve CurveOf(string? name) =>
            FindCustom(name) is { } custom
                ? EcFanCurve.FromDuties(custom.Name, custom.Duties)
                : EcFanCurve.CreateDefault(name);

        /// <summary>Whether a name is a default or one of this profile's own curves.</summary>
        public bool HasCurve(string? name) => EcFanCurve.IsDefault(name) || FindCustom(name) is not null;

        /// <summary>The curves and temperature thresholds this profile puts on the fans.</summary>
        public (EcFanCurve Cpu, EcFanCurve Gpu, int[] CpuTemps, int[] GpuTemps) ActiveCurves()
        {
            if (UnifiedMode)
            {
                EcFanCurve curve = CurveOf(UnifiedPreset);
                int[] temps = UnifiedTempThresholds ?? EcFanCurve.CpuTemperatures;
                return (curve, curve, temps, temps);
            }

            return (CurveOf(CpuPreset),
                    CurveOf(GpuPreset),
                    CpuTempThresholds ?? EcFanCurve.CpuTemperatures,
                    GpuTempThresholds ?? EcFanCurve.GpuTemperatures);
        }

        /// <summary>Stores an edited custom curve; a default's name changes nothing.</summary>
        public void StoreCustomDuties(string name, IEnumerable<int> duties)
        {
            if (FindCustom(name) is { } custom)
                custom.Duties = duties.ToArray();
        }

        /// <summary>Gives a custom curve a new, free name; every picker that had it selected keeps it.</summary>
        public void RenameCustomCurve(string from, string to)
        {
            if (FindCustom(from) is not { } custom)
                return;

            custom.Name = to;
            string Renamed(string selection) => selection == from ? to : selection;
            UnifiedPreset = Renamed(UnifiedPreset);
            CpuPreset = Renamed(CpuPreset);
            GpuPreset = Renamed(GpuPreset);
        }

        /// <summary>Deletes a custom curve; a picker that had it selected returns to Balanced.</summary>
        public void RemoveCustomCurve(string name)
        {
            CustomCurves.RemoveAll(c => c.Name == name);
            DropMissingSelections();
        }

        private CustomFanCurve? FindCustom(string? name) => CustomCurves.Find(c => c.Name == name);

        private string AdoptLegacySlot(string preset, ref int[]? duties)
        {
            int[]? slot = duties;
            duties = null;
            if (slot?.Length != EcFanCurve.ZoneCount)
                return preset;

            CustomFanCurve? curve = CustomCurves.Find(c => c.Duties.SequenceEqual(slot));
            if (curve is null)
            {
                string[] taken = CustomCurves.Select(c => c.Name).ToArray();
                curve = new CustomFanCurve(CurveProfileNames.Unused(CurveProfileNames.Custom, taken), slot);
                CustomCurves.Add(curve);
            }

            return preset == CurveProfileNames.Custom ? curve.Name : preset;
        }

        private void DropMissingSelections()
        {
            UnifiedPreset = ExistingOrFallback(UnifiedPreset);
            CpuPreset = ExistingOrFallback(CpuPreset);
            GpuPreset = ExistingOrFallback(GpuPreset);
        }

        private string ExistingOrFallback(string preset) =>
            HasCurve(preset) ? preset : FallbackPreset;
    }
}