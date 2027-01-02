using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenChassis.Platform.Devices;
using OpenChassis.Services.Hydro;

namespace OpenChassis.Models
{
    /// <summary>
    /// Persistent settings for watercooler control.
    /// Stored as JSON alongside other OpenChassis configuration files.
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
        /// The running temperature → fan/pump curve on the <see cref="HydroSmartCurve"/> grid:
        /// the selected profile's, or the Default. Not stored; see <see cref="EnsureSmartModeCurve"/>.
        /// </summary>
        [JsonIgnore]
        public List<HydroCurvePoint>? SmartModeCurve { get; private set; }

        /// <summary>The read-only profile, <see cref="HydroSmartCurve.CreateDefault"/>.</summary>
        public const string DefaultCurveProfile = "Default";

        /// <summary>The user's own curves.</summary>
        [JsonProperty("smartModeCurveProfiles", NullValueHandling = NullValueHandling.Ignore)]
        public List<HydroCurveProfile> SmartModeCurveProfiles { get; set; } = new();

        /// <summary>The selected profile's name; null or an unknown name runs the Default.</summary>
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

        /// <summary>When true, Smart Mode controls RGB based on temperature: green (idle), white (transition), red (boost).</summary>
        [JsonProperty("smartModeTemperatureRgb", NullValueHandling = NullValueHandling.Ignore)]
        public bool SmartModeTemperatureRgb { get; set; }

        /// <summary>
        /// Makes the profiles usable and runs the selected one. Call once after deserialization.
        /// </summary>
        public void EnsureSmartModeCurve()
        {
            foreach (HydroCurveProfile profile in SmartModeCurveProfiles)
                profile.Curve = HydroSmartCurve.Normalize(profile.Curve) ?? HydroSmartCurve.CreateDefault();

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

        /// <summary>
        /// Returns the enum value for the stored pump voltage setting.
        /// </summary>
        public PumpVoltage GetPumpVoltage()
        {
            return Enum.TryParse<PumpVoltage>(PumpVoltage, true, out var v) ? v : OpenChassis.Platform.Devices.PumpVoltage.Off;
        }

        /// <summary>
        /// Returns the enum value for the stored fan speed setting.
        /// </summary>
        public FanSpeed GetFanSpeed()
        {
            return Enum.TryParse<FanSpeed>(FanSpeed, true, out var f) ? f : OpenChassis.Platform.Devices.FanSpeed.Off;
        }

        /// <summary>
        /// Returns the enum value for the stored RGB mode setting.
        /// </summary>
        public RgbState GetRgbMode()
        {
            return Enum.TryParse<RgbState>(RgbMode, true, out var m) ? m : OpenChassis.Platform.Devices.RgbState.Static;
        }

        /// <summary>
        /// Returns the enum value for the stored RGB color setting.
        /// </summary>
        public RgbColor GetRgbColor()
        {
            return Enum.TryParse<RgbColor>(RgbColor, true, out var c) ? c : OpenChassis.Platform.Devices.RgbColor.Red;
        }
    }
}
