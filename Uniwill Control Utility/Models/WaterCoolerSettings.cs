using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// Persistent settings for watercooler control.
    /// Stored as JSON alongside other UCU configuration files.
    /// </summary>
    public class WaterCoolerSettings
    {
        [JsonProperty("pumpVoltage")]
        public string PumpVoltage { get; set; } = "Off";

        [JsonProperty("fanSpeed")]
        public string FanSpeed { get; set; } = "Off";

        [JsonProperty("rgbMode")]
        public string RgbMode { get; set; } = "Static";

        [JsonProperty("rgbColor")]
        public string RgbColor { get; set; } = "Red";

        [JsonProperty("pumpEnabled")]
        public bool PumpEnabled { get; set; }

        [JsonProperty("fanEnabled")]
        public bool FanEnabled { get; set; }

        [JsonProperty("rgbEnabled")]
        public bool RgbEnabled { get; set; } = true;

        [JsonProperty("autoConnect")]
        public bool AutoConnect { get; set; } = false;

        [JsonProperty("lastDeviceAddress")]
        public string LastDeviceAddress { get; set; } = "";

        /* ------------------------------------------------------------------ */
        /*  Smart Mode — temperature-linked pump and fan speed                   */
        /* ------------------------------------------------------------------ */

        [JsonProperty("smartModeEnabled", NullValueHandling = NullValueHandling.Ignore)]
        public bool SmartModeEnabled { get; set; }

        /// <summary>Temperature source: "cpu", "gpu", or "max" (highest of the two).</summary>
        [JsonProperty("smartModeTempSource", NullValueHandling = NullValueHandling.Ignore)]
        public string SmartModeTempSource { get; set; } = "max";

        /// <summary>
        /// Temperature → fan/pump curve on the <see cref="HydroSmartCurve"/> grid: a copy of the
        /// selected profile's curve, so older UCU versions sharing the file run it too. Null in
        /// files written before the curve existed; see <see cref="EnsureSmartModeCurve"/>.
        /// </summary>
        [JsonProperty("smartModeCurve", NullValueHandling = NullValueHandling.Ignore)]
        public List<HydroCurvePoint>? SmartModeCurve { get; set; }

        /// <summary>The read-only profile, <see cref="HydroSmartCurve.CreateDefault"/>.</summary>
        public const string DefaultCurveProfile = "Default";

        /// <summary>The user's own curves.</summary>
        [JsonProperty("smartModeCurveProfiles", NullValueHandling = NullValueHandling.Ignore)]
        public List<HydroCurveProfile> SmartModeCurveProfiles { get; set; } = new();

        /// <summary>The selected profile's name; null only in files from before the profiles.</summary>
        [JsonProperty("smartModeCurveProfile", NullValueHandling = NullValueHandling.Ignore)]
        public string? SmartModeCurveProfile { get; set; }

        /// <summary>
        /// How far (°C) the temperature must fall below the one Smart Mode is acting on
        /// before the cooler may step down. Defaults to the curve's grid step.
        /// </summary>
        [JsonProperty("smartModeHysteresis", NullValueHandling = NullValueHandling.Ignore)]
        public int SmartModeHysteresis { get; set; } = DefaultHysteresisC;

        /// <summary>How long (seconds) the temperature must stay that far down before each step down.</summary>
        [JsonProperty("smartModeDwellSeconds", NullValueHandling = NullValueHandling.Ignore)]
        public int SmartModeDwellSeconds { get; set; } = DefaultDwellSeconds;

        public const int DefaultHysteresisC = HydroSmartCurve.StepC;
        public const int DefaultDwellSeconds = 30;

        /* -- Pre-curve thresholds: still read to seed the curve, and kept in the file so
              older UCU versions sharing it keep working. -- */

        /// <summary>Low threshold (°C) — below this, pump/fan run at IdleSpeed.</summary>
        [JsonProperty("smartModeLowThreshold", NullValueHandling = NullValueHandling.Ignore)]
        public int SmartModeLowThreshold { get; set; } = 50;

        /// <summary>High threshold (°C) — above this, pump/fan run at BoostSpeed.</summary>
        [JsonProperty("smartModeHighThreshold", NullValueHandling = NullValueHandling.Ignore)]
        public int SmartModeHighThreshold { get; set; } = 70;

        /// <summary>Pump voltage when temperature is below the low threshold.</summary>
        [JsonProperty("smartModeIdlePump", NullValueHandling = NullValueHandling.Ignore)]
        public string SmartModeIdlePump { get; set; } = "Off";

        /// <summary>Pump voltage when temperature is above the high threshold.</summary>
        [JsonProperty("smartModeBoostPump", NullValueHandling = NullValueHandling.Ignore)]
        public string SmartModeBoostPump { get; set; } = "V11";

        /// <summary>Fan speed when temperature is below the low threshold.</summary>
        [JsonProperty("smartModeIdleFan", NullValueHandling = NullValueHandling.Ignore)]
        public string SmartModeIdleFan { get; set; } = "Percent25";

        /// <summary>Fan speed when temperature is above the high threshold.</summary>
        [JsonProperty("smartModeBoostFan", NullValueHandling = NullValueHandling.Ignore)]
        public string SmartModeBoostFan { get; set; } = "Percent100";

        /// <summary>When true, Smart Mode controls RGB based on temperature: green (idle), white (transition), red (boost).</summary>
        [JsonProperty("smartModeTemperatureRgb", NullValueHandling = NullValueHandling.Ignore)]
        public bool SmartModeTemperatureRgb { get; set; }

        /* -- Obsolete legacy properties (Smart Pump Mode) -- */
        // These are deserialized from old settings files so we can migrate them.
        // They are NOT written back to disk (Ignore = True on serialize).

        [JsonProperty("smartPumpEnabled", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeEnabled")]
        private bool? _legacySmartPumpEnabled { get; set; }

        [JsonProperty("smartPumpTempSource", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeTempSource")]
        private string? _legacySmartPumpTempSource { get; set; }

        [JsonProperty("smartPumpLowThreshold", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeLowThreshold")]
        private int? _legacySmartPumpLowThreshold { get; set; }

        [JsonProperty("smartPumpHighThreshold", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeHighThreshold")]
        private int? _legacySmartPumpHighThreshold { get; set; }

        [JsonProperty("smartPumpIdleSpeed", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeIdlePump")]
        private string? _legacySmartPumpIdleSpeed { get; set; }

        [JsonProperty("smartPumpBoostSpeed", DefaultValueHandling = DefaultValueHandling.Ignore,
                       NullValueHandling = NullValueHandling.Ignore)]
        [Obsolete("Migrated to SmartModeBoostPump")]
        private string? _legacySmartPumpBoostSpeed { get; set; }

        /// <summary>
        /// Migrates legacy Smart Pump Mode settings to Smart Mode if the new fields
        /// have not been populated (i.e., the settings file still uses old JSON keys).
        /// Only migrates individual fields when the new field is still at its default value,
        /// so user-set Smart Mode values are never overwritten by stale legacy data.
        /// Call once after deserialization.
        /// </summary>
        public void MigrateLegacySettings()
        {
            // SmartModeEnabled default is false — legacy could also be false, so only
            // migrate when the legacy value is explicitly true (user had it enabled).
            if (_legacySmartPumpEnabled == true && SmartModeEnabled == false)
                SmartModeEnabled = true;

            // String fields have non-null defaults ("max", "V7", "V11") — only migrate
            // when the new field is still at its default, meaning it wasn't written to disk yet.
            if (_legacySmartPumpTempSource != null && SmartModeTempSource == "max")
                SmartModeTempSource = _legacySmartPumpTempSource;

            if (_legacySmartPumpLowThreshold.HasValue && SmartModeLowThreshold == 50)
                SmartModeLowThreshold = _legacySmartPumpLowThreshold.Value;

            if (_legacySmartPumpHighThreshold.HasValue && SmartModeHighThreshold == 70)
                SmartModeHighThreshold = _legacySmartPumpHighThreshold.Value;

            if (_legacySmartPumpIdleSpeed != null && SmartModeIdlePump == "Off")
                SmartModeIdlePump = _legacySmartPumpIdleSpeed;

            if (_legacySmartPumpBoostSpeed != null && SmartModeBoostPump == "V11")
                SmartModeBoostPump = _legacySmartPumpBoostSpeed;
        }

        /// <summary>
        /// Makes the curve and its profiles usable. A file without a curve gets one from its
        /// thresholds, and a file without profiles (from before them, or saved by an older
        /// build) keeps its curve as a custom profile unless it is the Default. Call once
        /// after deserialization.
        /// </summary>
        public void EnsureSmartModeCurve()
        {
            List<HydroCurvePoint>? stored = HydroSmartCurve.Normalize(SmartModeCurve);
            if (stored is null)
            {
                // Before the curve, the stored hysteresis was never applied (and files carry the
                // old default of 10), so start from the grid step instead of an untested value.
                SmartModeHysteresis = DefaultHysteresisC;
                stored = CurveFromThresholds();

                // Thresholds nobody touched are not a choice worth keeping as a profile.
                if (HydroSmartCurve.AreEqual(stored, new WaterCoolerSettings().CurveFromThresholds()))
                    stored = HydroSmartCurve.CreateDefault();
            }

            foreach (HydroCurveProfile profile in SmartModeCurveProfiles)
                profile.Curve = HydroSmartCurve.Normalize(profile.Curve) ?? HydroSmartCurve.CreateDefault();

            if (SmartModeCurveProfile is null && !HydroSmartCurve.AreEqual(stored, HydroSmartCurve.CreateDefault()))
                AddSmartModeCurve(CurveProfileNames.Custom, stored);
            else
                SelectSmartModeCurve(SmartModeCurveProfile);
        }

        /// <summary>Whether a name is Default or one of the custom profiles.</summary>
        public bool HasSmartModeCurve(string? name) =>
            name == DefaultCurveProfile || SmartModeCurveProfiles.Exists(p => p.Name == name);

        /// <summary>Runs the named profile; Default for a name that is not (or no longer) in the list.</summary>
        public void SelectSmartModeCurve(string? name)
        {
            HydroCurveProfile? profile = SmartModeCurveProfiles.Find(p => p.Name == name);
            SmartModeCurveProfile = profile?.Name ?? DefaultCurveProfile;
            SmartModeCurve = profile?.Curve ?? HydroSmartCurve.CreateDefault();
        }

        /// <summary>Adds a custom profile and runs it.</summary>
        public void AddSmartModeCurve(string name, List<HydroCurvePoint> curve)
        {
            SmartModeCurveProfiles.Add(new HydroCurveProfile { Name = name, Curve = curve });
            SelectSmartModeCurve(name);
        }

        /// <summary>Stores an edit of the running profile. Default is read-only and stays as it is.</summary>
        public void EditSmartModeCurve(List<HydroCurvePoint> curve)
        {
            if (SmartModeCurveProfiles.Find(p => p.Name == SmartModeCurveProfile) is not { } profile)
                return;

            profile.Curve = curve;
            SmartModeCurve = curve;
        }

        /// <summary>Gives a custom profile a new, free name; it keeps running if it was.</summary>
        public void RenameSmartModeCurve(string from, string to)
        {
            if (SmartModeCurveProfiles.Find(p => p.Name == from) is not { } profile)
                return;

            profile.Name = to;
            if (SmartModeCurveProfile == from)
                SmartModeCurveProfile = to;
        }

        /// <summary>Deletes a custom profile; Default takes over if it was running.</summary>
        public void RemoveSmartModeCurve(string name)
        {
            SmartModeCurveProfiles.RemoveAll(p => p.Name == name);
            SelectSmartModeCurve(SmartModeCurveProfile);
        }

        /// <summary>
        /// A detached copy of what the Hydro UI page edits; the rest keeps its defaults. Changing
        /// the copy changes nothing here until <see cref="TakePageSettings"/> takes it over.
        /// </summary>
        public WaterCoolerSettings CopyPageSettings()
        {
            var copy = new WaterCoolerSettings();
            copy.TakePageSettings(this);
            return copy;
        }

        public void TakePageSettings(WaterCoolerSettings from)
        {
            PumpVoltage = from.PumpVoltage;
            FanSpeed = from.FanSpeed;
            RgbEnabled = from.RgbEnabled;
            RgbMode = from.RgbMode;
            RgbColor = from.RgbColor;
            SmartModeEnabled = from.SmartModeEnabled;
            SmartModeTempSource = from.SmartModeTempSource;
            SmartModeHysteresis = from.SmartModeHysteresis;
            SmartModeDwellSeconds = from.SmartModeDwellSeconds;
            SmartModeTemperatureRgb = from.SmartModeTemperatureRgb;
            SmartModeCurveProfiles = from.SmartModeCurveProfiles
                .Select(p => new HydroCurveProfile { Name = p.Name, Curve = p.Curve })
                .ToList();
            SelectSmartModeCurve(from.SmartModeCurveProfile);
        }

        /// <summary>Whether both hold the same values for everything the Hydro UI page edits.</summary>
        public bool HasSamePageSettings(WaterCoolerSettings other) =>
            JToken.DeepEquals(JToken.FromObject(CopyPageSettings()), JToken.FromObject(other.CopyPageSettings()));

        /// <summary>The curve Smart Mode follows; never null.</summary>
        public IReadOnlyList<HydroCurvePoint> GetSmartModeCurve() => SmartModeCurve ?? HydroSmartCurve.CreateDefault();

        private List<HydroCurvePoint> CurveFromThresholds() =>
            HydroSmartCurve.FromThresholds(
                SmartModeLowThreshold, SmartModeHighThreshold,
                GetSmartModeIdlePump(), GetSmartModeBoostPump(),
                GetSmartModeIdleFan(), GetSmartModeBoostFan());

        /// <summary>Returns the enum value for the stored idle pump speed in Smart Mode.</summary>
        public PumpVoltage GetSmartModeIdlePump()
        {
            return Enum.TryParse<PumpVoltage>(SmartModeIdlePump, true, out var v)
                ? v : Models.PumpVoltage.Off;
        }

        /// <summary>Returns the enum value for the stored boost pump speed in Smart Mode.</summary>
        public PumpVoltage GetSmartModeBoostPump()
        {
            return Enum.TryParse<PumpVoltage>(SmartModeBoostPump, true, out var v)
                ? v : Models.PumpVoltage.V11;
        }

        /// <summary>Returns the enum value for the stored idle fan speed in Smart Mode.</summary>
        public FanSpeed GetSmartModeIdleFan()
        {
            return Enum.TryParse<FanSpeed>(SmartModeIdleFan, true, out var f)
                ? f : Models.FanSpeed.Percent25;
        }

        /// <summary>Returns the enum value for the stored boost fan speed in Smart Mode.</summary>
        public FanSpeed GetSmartModeBoostFan()
        {
            return Enum.TryParse<FanSpeed>(SmartModeBoostFan, true, out var f)
                ? f : Models.FanSpeed.Percent100;
        }

        /// <summary>
        /// Returns the enum value for the stored pump voltage setting.
        /// </summary>
        public PumpVoltage GetPumpVoltage()
        {
            return Enum.TryParse<PumpVoltage>(PumpVoltage, true, out var v) ? v : Uniwill_Control_Utility.Models.PumpVoltage.Off;
        }

        /// <summary>
        /// Returns the enum value for the stored fan speed setting.
        /// </summary>
        public FanSpeed GetFanSpeed()
        {
            return Enum.TryParse<FanSpeed>(FanSpeed, true, out var f) ? f : Uniwill_Control_Utility.Models.FanSpeed.Off;
        }

        /// <summary>
        /// Returns the enum value for the stored RGB mode setting.
        /// </summary>
        public RgbState GetRgbMode()
        {
            return Enum.TryParse<RgbState>(RgbMode, true, out var m) ? m : Uniwill_Control_Utility.Models.RgbState.Static;
        }

        /// <summary>
        /// Returns the enum value for the stored RGB color setting.
        /// </summary>
        public RgbColor GetRgbColor()
        {
            return Enum.TryParse<RgbColor>(RgbColor, true, out var c) ? c : Uniwill_Control_Utility.Models.RgbColor.Red;
        }
    }
}
