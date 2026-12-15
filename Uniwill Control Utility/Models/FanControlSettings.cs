using Newtonsoft.Json;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// One cooling's Fan Control page settings (its fan profile). The page keeps an Air and
    /// a Water profile in %APPDATA%\UCU\fancontrol_settings.json; see
    /// <see cref="Services.FanControlSettingsService"/>.
    /// </summary>
    public class FanControlSettings
    {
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
        /// Selected preset name for unified mode (Silent, Balanced, Performance, Full Speed, Off, Custom).
        /// </summary>
        public string UnifiedPreset { get; set; } = "Balanced";

        /// <summary>
        /// Custom duty values (0-100%) for unified mode, 11 zone indices.
        /// Only meaningful when UnifiedPreset == "Custom".
        /// </summary>
        public int[]? UnifiedDuties { get; set; }

        /// <summary>
        /// CPU preset name (Silent, Balanced, Performance, Full Speed, Off, Custom).
        /// Only used when UnifiedMode is false.
        /// </summary>
        public string CpuPreset { get; set; } = "Balanced";

        /// <summary>
        /// Custom duty values (0-100%) for CPU, 11 zone indices.
        /// Only meaningful when CpuPreset == "Custom".
        /// </summary>
        public int[]? CpuDuties { get; set; }

        /// <summary>
        /// GPU preset name (Silent, Balanced, Performance, Full Speed, Off, Custom).
        /// Only used when UnifiedMode is false.
        /// </summary>
        public string GpuPreset { get; set; } = "Balanced";

        /// <summary>
        /// Custom duty values (0-100%) for GPU, 11 zone indices.
        /// Only meaningful when GpuPreset == "Custom".
        /// </summary>
        public int[]? GpuDuties { get; set; }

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
        /// Brings loaded settings into the current shape: thresholds saved at the previous
        /// default take the current one (see <see cref="EcFanCurve.UpgradeDefaultTemperatures"/>).
        /// Idempotent; it never writes.
        /// </summary>
        public void Normalize()
        {
            CpuTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(CpuTempThresholds);
            GpuTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(GpuTempThresholds);
            UnifiedTempThresholds = EcFanCurve.UpgradeDefaultTemperatures(UnifiedTempThresholds);
        }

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
    }
}
