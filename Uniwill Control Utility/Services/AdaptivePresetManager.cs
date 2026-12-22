using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace Uniwill_Control_Utility.Services
{
    public class AdaptivePreset
    {
        // "Use Preset": the base preset (its stored key) that runs for this game in place of the
        // user's own; null is "Current", which switches nothing. The overrides (CPU/GPU tuning,
        // the frequency window, Hydro UI, EC fans) go on top of whichever preset runs.
        // PresetEnabled says a base preset is set, as older versions read it.
        public bool PresetEnabled { get; set; } = false;
        public string? PresetKey { get; set; }

        // The CPU frequency window over the base preset: the halves' window, as a preset's.
        public bool FrequencyEnabled { get; set; } = false;
        // The window as builds before kept it, the game's own (MHz, 0 = none at that end):
        // read into both halves on load (Normalize), never written.
        public int CpuMinFrequencyMhz { get; set; }
        public int CpuMaxFrequencyMhz { get; set; }
        public bool ShouldSerializeCpuMinFrequencyMhz() => false;
        public bool ShouldSerializeCpuMaxFrequencyMhz() => false;
        // The logical processors the game's processes may run on, as Windows numbers them; the
        // frequency window still applies to every core.
        public bool AffinityEnabled { get; set; }
        public List<int>? AffinityThreads { get; set; }
        // The physical cores (CpuCore.Index) builds before saved: read into AffinityThreads on
        // load (Normalize), never written.
        public List<int>? AffinityCores { get; set; }
        public bool ShouldSerializeAffinityCores() => false;

        // Hydro UI: the Water half's cooling curve (CustomPreset.CoolingCurveProfile) and the
        // game's own RGB.
        public bool WcEnabled { get; set; } = false;
        public string WcRgbMode { get; set; } = "Static";
        public string WcRgbColor { get; set; } = "Red";

        // Fan Control: each half's fan curve (CustomPreset.FanCurveProfile).
        public bool EcFanEnabled { get; set; } = false;

        // The cards as builds before kept them, the game's own: read into the halves on load
        // (Normalize), never written. Fixed pump and fan speeds, split CPU and GPU curves and a
        // game's own Custom fan curve have no named curve to become, and are dropped.
        public string? WcPumpVoltage { get; set; }
        public string? WcFanSpeed { get; set; }
        public string? WcCoolingCurve { get; set; }
        public bool EcFanUnifiedMode { get; set; }
        public string? EcFanPreset { get; set; }
        public string? EcFanCpuPreset { get; set; }
        public string? EcFanGpuPreset { get; set; }
        public bool ShouldSerializeWcPumpVoltage() => false;
        public bool ShouldSerializeWcFanSpeed() => false;
        public bool ShouldSerializeWcCoolingCurve() => false;
        public bool ShouldSerializeEcFanUnifiedMode() => false;
        public bool ShouldSerializeEcFanPreset() => false;
        public bool ShouldSerializeEcFanCpuPreset() => false;
        public bool ShouldSerializeEcFanGpuPreset() => false;

        // BS2 Pro per-game settings
        public bool Bs2ProEnabled { get; set; } = false;
        public string Bs2ProFanMode { get; set; } = "Off"; // "Off", "Gear", "Rpm", "Curve"
        public int Bs2ProGear { get; set; } = 1;           // 1-4 (Quiet/Standard/Strong/Overclock)
        public ushort Bs2ProRpm { get; set; } = 2000;      // 1300-4000 manual RPM
        public string Bs2ProCurveProfileId { get; set; } = string.Empty; // GUID of active curve profile
        public string Bs2ProCurvePointsJson { get; set; } = string.Empty; // JSON of curve points for per-game Custom curve

        // BS2 Pro RGB per-game settings
        public string Bs2ProRgbMode { get; set; } = "Static"; // "Off", "SmartTemp", "Static", "Flowing", "Breathing"
        public byte Bs2ProRgbR { get; set; } = 0;
        public byte Bs2ProRgbG { get; set; } = 0;
        public byte Bs2ProRgbB { get; set; } = 255;
        public byte Bs2ProBrightness { get; set; } = 100;
        public byte Bs2ProRgbSpeed { get; set; } = 5;

        // Keyboard RGB per-game settings
        public bool KbEnabled { get; set; } = false;
        public bool KbPerKeyMode { get; set; } = false;
        public int KbBrightness { get; set; } = 5;
        public bool KbIdleTimerEnabled { get; set; } = false;
        public int KbIdleTimerMinutes { get; set; } = 10;
        public string KbEffectMode { get; set; } = "Static";
        public byte KbEffectSpeed { get; set; } = 5;
        public string KbDirection { get; set; } = "LeftRight";
        public byte KbColorR { get; set; } = 0;
        public byte KbColorG { get; set; } = 255;
        public byte KbColorB { get; set; } = 255;
        public string KbMultiColors { get; set; } = "";
        public string? KbPerKeyColors { get; set; }

        // BetterRGB streamer per-game settings - full mirror of the Keyboard page's
        // BetterRGB card (nested so the preset carries every per-effect parameter)
        public AdaptiveBetterRgbSettings KbBetterRgb { get; set; } = new();

        /// <summary>The keyboard fields above as one value, the shape a preset holds; not stored.</summary>
        [JsonIgnore]
        public Models.KeyboardLighting Keyboard
        {
            get => new()
            {
                PerKeyMode = KbPerKeyMode,
                Brightness = KbBrightness,
                EffectMode = KbEffectMode,
                EffectSpeed = KbEffectSpeed,
                Direction = KbDirection,
                ColorR = KbColorR,
                ColorG = KbColorG,
                ColorB = KbColorB,
                MultiColors = KbMultiColors,
                PerKeyColors = KbPerKeyColors,
                BetterRgb = KbBetterRgb ?? new(),
            };
            set
            {
                (KbPerKeyMode, KbBrightness, KbEffectMode, KbEffectSpeed, KbDirection) =
                    (value.PerKeyMode, value.Brightness, value.EffectMode, value.EffectSpeed, value.Direction);
                (KbColorR, KbColorG, KbColorB) = (value.ColorR, value.ColorG, value.ColorB);
                (KbMultiColors, KbPerKeyColors, KbBetterRgb) = (value.MultiColors, value.PerKeyColors, value.BetterRgb);
            }
        }

        // CPU and GPU per-game tuning: an extension of the running preset, one half per
        // cooling mode, edited with the Presets page's editor. While the game runs, the half
        // for the cooling now replaces the preset's CPU values, its GPU values, or both, each
        // with its own switch; the preset's firmware mode and fans stay. A part never edited
        // (no changes) leaves the preset's values.
        public bool CpuTuningEnabled { get; set; }
        public bool GpuTuningEnabled { get; set; }

        // One switch for both, before the CPU and GPU cards: read, moved to the two, never written.
        public bool TuningEnabled { get; set; }
        public bool ShouldSerializeTuningEnabled() => false;

        [JsonConverter(typeof(CustomPresetJsonConverter))]
        public Models.CustomPreset TuningAir { get; set; } = new();

        [JsonConverter(typeof(CustomPresetJsonConverter))]
        public Models.CustomPreset TuningWater { get; set; } = new();

        public Models.CustomPreset TuningFor(Models.CoolingVariant variant) =>
            variant == Models.CoolingVariant.Water ? TuningWater : TuningAir;

        /// <summary>Shapes the halves' legacy fields on load (see <see cref="Models.CustomPreset.Normalize"/>).</summary>
        public void Normalize()
        {
            TuningAir ??= new Models.CustomPreset();
            TuningWater ??= new Models.CustomPreset();
            TuningAir.Normalize();
            TuningWater.Normalize();
            if (!PresetEnabled)
                PresetKey = null;
            if (TuningEnabled)
                CpuTuningEnabled = GpuTuningEnabled = true;
            MoveWindowIntoHalves();
            TuningEnabled = false;
            if (IsOldStartingPoint)
                WcEnabled = Bs2ProEnabled = EcFanEnabled = false;
            MoveCurvesIntoHalves();
            MoveCoresIntoThreads(MachineTopology.Current);
        }

        /// <summary>A pick of physical cores from builds before becomes their logical processors.</summary>
        internal void MoveCoresIntoThreads(CpuTopology topology)
        {
            if (AffinityCores is { Count: > 0 } cores && AffinityThreads is null && topology.ThreadsOf(cores) is { Count: > 0 } threads)
                AffinityThreads = threads;
            AffinityCores = null;
        }

        /// <summary>
        /// The fan and cooling curves are the halves' own, as a preset's. Builds before kept the
        /// game's: its stock fan curve (the unified one, else the CPU fan's) goes into both halves
        /// if the card was on, and its cooling curve into Water. A half that names one keeps it.
        /// </summary>
        private void MoveCurvesIntoHalves()
        {
            string? fanCurve = EcFanUnifiedMode ? EcFanPreset : EcFanCpuPreset;
            if (EcFanEnabled && Models.EcFanCurve.IsDefault(fanCurve))
            {
                TuningAir.FanCurveProfile ??= fanCurve;
                TuningWater.FanCurveProfile ??= fanCurve;
            }

            TuningWater.CoolingCurveProfile ??= WcCoolingCurve;
            (WcPumpVoltage, WcFanSpeed, WcCoolingCurve) = (null, null, null);
            (EcFanUnifiedMode, EcFanPreset, EcFanCpuPreset, EcFanGpuPreset) = (false, null, null, null);
        }

        /// <summary>
        /// The frequency window is the halves' own, as a preset's. Builds before kept it as the
        /// game's: that goes into both halves. Builds before those kept it in the halves already,
        /// switched with the one tuning switch: that turns the Frequency switch on.
        /// </summary>
        private void MoveWindowIntoHalves()
        {
            Models.CustomPreset[] halves = { TuningAir, TuningWater };
            if (CpuMinFrequencyMhz != 0 || CpuMaxFrequencyMhz != 0)
            {
                foreach (Models.CustomPreset half in halves)
                    (half.CpuMinFrequencyMhz, half.CpuMaxFrequencyMhz) = (CpuMinFrequencyMhz, CpuMaxFrequencyMhz);
                (CpuMinFrequencyMhz, CpuMaxFrequencyMhz) = (0, 0);
            }
            else if (TuningEnabled && halves.Any(h => h.ChangedParts.HasFlag(Models.TuningParts.Frequency)))
            {
                FrequencyEnabled = true;
            }
        }

        /// <summary>
        /// What UCU used to write for every game it found: three cards on that nobody switched
        /// on. Harmless while Adaptive Mode had to be started; now it would take over the coolers.
        /// </summary>
        private bool IsOldStartingPoint =>
            WcEnabled && Bs2ProEnabled && EcFanEnabled
            && !PresetEnabled && !KbEnabled && !CpuTuningEnabled && !GpuTuningEnabled && !LbEnabled
            && WcPumpVoltage == "V7" && WcFanSpeed == "Percent50" && WcRgbMode == "Static" && WcRgbColor == "Red"
            && Bs2ProFanMode == "Off" && !EcFanUnifiedMode && EcFanCpuPreset == "Balanced" && EcFanGpuPreset == "Balanced";

        // Light Bar per-game settings
        public bool LbEnabled { get; set; } = false;
        public bool LbPower { get; set; } = true;
        public byte LbColorR { get; set; } = 0;
        public byte LbColorG { get; set; } = 255;
        public byte LbColorB { get; set; } = 255;
        public int LbBrightness { get; set; } = 100;   // 0-100
        public int LbEffect { get; set; } = 0;          // 0=Static, 1=Breathing, 2=Wave, 3=Loading, 4=Marquee, 5=Meteor
        public int LbSpeed { get; set; } = 5;           // 0-11

        /// <summary>The light bar fields above as one value, the shape a preset holds; not stored.</summary>
        [JsonIgnore]
        public Models.LightBarLighting LightBar
        {
            get => new()
            {
                Power = LbPower,
                ColorR = LbColorR,
                ColorG = LbColorG,
                ColorB = LbColorB,
                Brightness = LbBrightness,
                Effect = LbEffect,
                Speed = LbSpeed,
            };
            set
            {
                (LbPower, LbColorR, LbColorG, LbColorB) = (value.Power, value.ColorR, value.ColorG, value.ColorB);
                (LbBrightness, LbEffect, LbSpeed) = (value.Brightness, value.Effect, value.Speed);
            }
        }
        [DefaultValue(true)]
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Populate)]
        public bool isAutoSwitch { get; set; }
    }

    /// <summary>
    /// Writes a tuning half the way the Presets store does (System.Text.Json), so a half
    /// reads and writes alike in both files: its JSON attributes (the ignored computed
    /// properties, the legacy mVolt+ name) are System.Text.Json's.
    /// </summary>
    internal sealed class CustomPresetJsonConverter : JsonConverter<Models.CustomPreset>
    {
        public override Models.CustomPreset? ReadJson(JsonReader reader, Type objectType, Models.CustomPreset? existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            var token = Newtonsoft.Json.Linq.JToken.Load(reader);
            return token.Type == Newtonsoft.Json.Linq.JTokenType.Null
                ? null
                : System.Text.Json.JsonSerializer.Deserialize<Models.CustomPreset>(token.ToString(Newtonsoft.Json.Formatting.None));
        }

        public override void WriteJson(JsonWriter writer, Models.CustomPreset? value, JsonSerializer serializer) =>
            writer.WriteRawValue(System.Text.Json.JsonSerializer.Serialize(value));
    }
    /// <summary>
    /// BetterRGB streamer settings for a single adaptive per-game profile - mirrors
    /// every control on the Keyboard page's BetterRGB card so the override applies
    /// the full per-effect parameter set, not just effect/colors/FPS/brightness.
    /// </summary>
    public class AdaptiveBetterRgbSettings
    {
        public bool Enabled { get; set; } = false;
        public string Mode { get; set; } = "Breathing";       // display name (Keyboard page list)
        public int Fps { get; set; } = 30;                    // 15-60
        public int BrightnessPercent { get; set; } = 100;     // software 3-100
        public bool LightBarSync { get; set; } = false;   // strip mirrors the streamed frame

        // Breathing
        public int BreathSpeed { get; set; } = 5;            // 1-5
        public int BreathSmooth { get; set; } = 60;           // 2-150
        public bool BreathRandom { get; set; } = false;
        public string BreathColor { get; set; } = "#0078FF";

        // Wave
        public int WaveAngle { get; set; } = 180;             // 0-315, 45-degree steps (left-to-right default)
        public int WaveSpeed { get; set; } = 4;               // 1-5 (renderer clamps to 1-10)

        // Sparkle
        public int SparkleSpeed { get; set; } = 5;            // 1-5
        public int SparkleDensity { get; set; } = 8;          // 3-20

        // Reactive
        public bool ReactiveRandom { get; set; } = true;
        public int ReactiveDuration { get; set; } = 20;       // 10 / 20 / 45
        public string ReactiveColor { get; set; } = "#FFFFFF";

        // Wheel
        public bool WheelReverse { get; set; } = false;
        public int WheelSpeed { get; set; } = 4;              // 1-5 (renderer clamps to 1-10)

        // Lightning
        public int LightningSpeed { get; set; } = 5;          // 1-5
        public int LightningSmooth { get; set; } = 10;        // 1-20
        public int LightningWidth { get; set; } = 2;          // 1-4
        public int LightningConcurrent { get; set; } = 1;     // 1-4

        // Flame
        public int FlameSpeed { get; set; } = 5;              // 1-5
        public int FlameSmooth { get; set; } = 8;             // 1-10 (UCU cap; reference allows 1-20)

        // Raindrop
        public int RainSpeed { get; set; } = 5;               // 1-5
        public int RainDensity { get; set; } = 3;             // 1-5
        public string RainColors { get; set; } = "";          // CSV, up to 5

        // Matrix
        public int MatrixStyle { get; set; } = 0;             // 0 Diagonal / 1 Columns / 2 Lasers / 3 Rings
        public int MatrixSpeed { get; set; } = 5;             // 1-5
        public int MatrixDensity { get; set; } = 2;           // 1-5
        public string MatrixColors { get; set; } = "";        // CSV, up to 3

        // Static
        public int StaticLayout { get; set; } = 0;            // 0 Horizontal / 1 Vertical
        public int StaticZones { get; set; } = 1;             // 1-7
        public string StaticZoneColors { get; set; } = "";    // CSV, up to 7

        // Ripple
        public bool RippleRandom { get; set; } = true;
        public int RippleSpeed { get; set; } = 5;             // 1-5
        public int RippleWidth { get; set; } = 2;             // 1-4
        public string RippleColor { get; set; } = "#00B4FF";

        // Rainbow
        public int RainbowSpeed { get; set; } = 5;            // 1-5

        // Quicksand
        public int QuicksandSpeed { get; set; } = 5;          // 1-5
        public int QuicksandScale { get; set; } = 5;          // 1-10
        public string QuicksandColors { get; set; } = "";     // CSV, up to 3

        // Current
        public int CurrentSpeed { get; set; } = 5;            // 1-5
        public int CurrentWidth { get; set; } = 4;            // 2-8
        public string CurrentColors { get; set; } = "";       // CSV, up to 3

    }

    public class AdaptivePresetManager
    {
        private const string FileName = "adaptivePresets.json";

        /// <summary>
        /// Where the games' settings live: in %APPDATA%\UCU with Adaptive Mode's other files,
        /// outside the install folder an update replaces.
        /// </summary>
        public static string DefaultFilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU", FileName);

        private static int _legacyLooked;

        private readonly string _filePath;
        private Dictionary<string, AdaptivePreset> _presets;

        /// <summary>
        /// The games' settings at <see cref="DefaultFilePath"/>, moved there from the install
        /// folder (<paramref name="installPath"/>) the first time.
        /// </summary>
        public static AdaptivePresetManager OpenDefault(string? installPath)
        {
            if (System.Threading.Interlocked.Exchange(ref _legacyLooked, 1) == 0)
                MoveLegacyFile(installPath, DefaultFilePath);
            return new AdaptivePresetManager(File.Exists(DefaultFilePath) ? DefaultFilePath : LegacyFile(installPath) ?? DefaultFilePath);
        }

        /// <summary>
        /// Builds before kept the file by the install path, which has no trailing separator: the
        /// name glued on ("...\currentadaptivePresets.json"), or inside it. The first found moves
        /// to <paramref name="target"/> unless a file is there already. A source that cannot be
        /// removed stays behind; with the target in place it is never read again.
        /// </summary>
        internal static void MoveLegacyFile(string? installPath, string target)
        {
            if (File.Exists(target) || LegacyFile(installPath) is not { } legacy)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(legacy, target);
                Scripts.Misc.DiagnosticLogger.LogInfo($"[Adaptive] games' settings moved from {legacy} to {target}");
            }
            catch (Exception ex)
            {
                Scripts.Misc.DiagnosticLogger.LogError(ex, $"[Adaptive] moving the games' settings from {legacy} failed; reading them there");
                return;
            }

            try
            {
                File.Delete(legacy);
            }
            catch (Exception ex)
            {
                Scripts.Misc.DiagnosticLogger.LogWarning($"[Adaptive] the old games' settings file {legacy} stays: {ex.Message}");
            }
        }

        private static string? LegacyFile(string? installPath) =>
            string.IsNullOrEmpty(installPath)
                ? null
                : new[] { installPath + FileName, Path.Combine(installPath, FileName) }.FirstOrDefault(File.Exists);

        public AdaptivePresetManager(string filePath)
        {
            _filePath = filePath;
            _presets = new Dictionary<string, AdaptivePreset>();
            LoadPresets();
        }

        public IEnumerable<string> GetPresetNames()
        {
            return _presets.Keys;
        }

        public AdaptivePreset? GetPreset(string presetName)
        {
            return _presets.TryGetValue(presetName, out var preset) ? preset : null;
        }

        public void SavePreset(string name, AdaptivePreset preset)
        {
            _presets[name] = preset;
            SavePresets();
        }

        public void DeletePreset(string name)
        {
            _presets.Remove(name);
            SavePresets();
        }

        private void LoadPresets()
        {
            if (File.Exists(_filePath))
            {
                try
                {
                    string json = File.ReadAllText(_filePath, Encoding.UTF8);
                    string migrated = AdaptiveTuningMigration.Migrate(
                        MigrateBetterRgbFieldsToJson(MigrateGpuFieldsToJson(json)));
                    _presets = JsonConvert.DeserializeObject<Dictionary<string, AdaptivePreset>>(migrated)
                        ?? new Dictionary<string, AdaptivePreset>();

                    // Shape the tuning halves in memory only (bool -> mode, offsets clamped
                    // to -50..0); a read never rewrites the file for that.
                    foreach (AdaptivePreset preset in _presets.Values)
                        preset.Normalize();

                    // If migration rewrites happened, persist the new format back to disk
                    if (migrated != json)
                        SavePresets();
                }
                catch (Exception ex)
                {
                    // A truncated file used to throw out of the field initializer and
                    // permanently brick the Adaptive page. Keep the bad file for support.
                    try { File.Move(_filePath, _filePath + ".bak", overwrite: true); } catch { }
                    _presets = new Dictionary<string, AdaptivePreset>();
                    Scripts.Misc.DiagnosticLogger.LogError(ex, "adaptive presets unreadable; starting empty (bad file kept as .bak)");
                }
            }
            else
            {
                _presets = new Dictionary<string, AdaptivePreset>();
            }
        }

        /// <summary>
        /// Migrates old flat BetterRGB fields (KbBetterRgbEnabled, ...) to the nested
        /// KbBetterRgb object in the raw JSON before deserialization.
        /// </summary>
        private static string MigrateBetterRgbFieldsToJson(string json)
        {
            // Quick check: if the JSON already has the nested object, it's already migrated
            if (json.Contains("\"KbBetterRgb\":"))
                return json;

            // Check if there are any old-format BetterRGB fields to migrate
            if (!json.Contains("\"KbBetterRgbEnabled\""))
                return json;

            var tokens = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(json);
            if (tokens == null)
                return json;

            bool changed = false;

            foreach (var property in tokens.Properties())
            {
                var preset = property.Value as Newtonsoft.Json.Linq.JObject;
                if (preset == null)
                    continue;

                if (preset["KbBetterRgbEnabled"] == null)
                    continue;

                // Carry the flat fields over; per-effect params start at defaults
                var br = new Newtonsoft.Json.Linq.JObject
                {
                    ["Enabled"] = preset["KbBetterRgbEnabled"],
                    ["Mode"] = preset["KbBetterRgbMode"] ?? "Breathing",
                    ["Fps"] = preset["KbBetterRgbFps"] ?? 30,
                    ["BrightnessPercent"] = preset["KbBetterRgbBrightness"] ?? 100,
                    ["BreathColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["ReactiveColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["RippleColor"] = preset["KbBetterRgbColor"] ?? "#FFFFFF",
                    ["RainColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["MatrixColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["StaticZoneColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["QuicksandColors"] = preset["KbBetterRgbMultiColors"] ?? "",
                    ["CurrentColors"] = preset["KbBetterRgbMultiColors"] ?? ""
                };

                preset.Remove("KbBetterRgbEnabled");
                preset.Remove("KbBetterRgbMode");
                preset.Remove("KbBetterRgbFps");
                preset.Remove("KbBetterRgbBrightness");
                preset.Remove("KbBetterRgbColor");
                preset.Remove("KbBetterRgbMultiColors");

                preset["KbBetterRgb"] = br;
                changed = true;
            }

            if (!changed)
                return json;

            return JsonConvert.SerializeObject(tokens, Newtonsoft.Json.Formatting.Indented);
        }

        /// <summary>
        /// Migrates old flat GPU fields (GpuTgp, GpuDynamicBoost, etc.) to the new
        /// mode-aware GpuNormal/GpuBoost structure in the raw JSON before deserialization.
        /// </summary>
        private static string MigrateGpuFieldsToJson(string json)
        {
            // Quick check: if the JSON already has GpuNormal, it's already migrated
            if (json.Contains("\"GpuNormal\""))
                return json;

            // Check if there are any old-format GPU fields to migrate
            if (!json.Contains("\"GpuTgp\""))
                return json;

            var tokens = JsonConvert.DeserializeObject<Newtonsoft.Json.Linq.JObject>(json);
            if (tokens == null)
                return json;

            bool changed = false;

            foreach (var property in tokens.Properties())
            {
                var preset = property.Value as Newtonsoft.Json.Linq.JObject;
                if (preset == null)
                    continue;

                var gpuTgp = preset["GpuTgp"];
                if (gpuTgp == null)
                    continue;

                // Build GpuNormal from old flat fields - migrate VfCurveName to empty VfCurveOffsets dict
                var gpuNormal = new Newtonsoft.Json.Linq.JObject
                {
                    ["Tgp"] = preset["GpuTgp"] ?? new Newtonsoft.Json.Linq.JValue(150),
                    ["DynamicBoost"] = preset["GpuDynamicBoost"] ?? false,
                    ["DbOffset"] = preset["GpuDbOffset"] ?? 5,
                    ["CoreClock"] = preset["GpuCoreClock"] ?? 0,
                    ["MemClock"] = preset["GpuMemClock"] ?? 0,
                    ["VfCurveOffsets"] = new Newtonsoft.Json.Linq.JObject()
                };

                // GpuBoost starts with defaults (Tgp=200, no DB)
                var gpuBoost = new Newtonsoft.Json.Linq.JObject
                {
                    ["Tgp"] = new Newtonsoft.Json.Linq.JValue(200),
                    ["DynamicBoost"] = false,
                    ["DbOffset"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["CoreClock"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["MemClock"] = new Newtonsoft.Json.Linq.JValue(0),
                    ["VfCurveOffsets"] = new Newtonsoft.Json.Linq.JObject()
                };

                // Remove old flat fields
                preset.Remove("GpuTgp");
                preset.Remove("GpuDynamicBoost");
                preset.Remove("GpuDbOffset");
                preset.Remove("GpuCoreClock");
                preset.Remove("GpuMemClock");
                preset.Remove("GpuVfCurveName");

                // Add new mode-aware fields
                preset["GpuNormal"] = gpuNormal;
                preset["GpuBoost"] = gpuBoost;
                changed = true;
            }

            if (!changed)
                return json;

            return JsonConvert.SerializeObject(tokens, Newtonsoft.Json.Formatting.Indented);
        }


        private void SavePresets()
        {
            string json = JsonConvert.SerializeObject(_presets, Newtonsoft.Json.Formatting.Indented);
            AtomicJsonFile.Write(_filePath, json);
        }
    }
}
