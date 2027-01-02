using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace OpenChassis.Services
{
    public class AdaptivePreset
    {
        // The base preset (its stored key) that runs for this game in place of the
        // user's own; null is "Current", which switches nothing. The overrides (CPU/GPU tuning,
        // the frequency window, Hydro UI, EC fans) go on top of whichever preset runs.
        public string? PresetKey { get; set; }

        // Parent Mode, in place of a base preset: the name of the entry (its folder holds this
        // one's) whose settings run where this game overrides nothing. Null while the base is a preset.
        public string? ParentMode { get; set; }

        // The CPU frequency window over the base preset: the halves' window, as a preset's.
        public bool FrequencyEnabled { get; set; } = false;
        // The logical processors the game's processes may run on, as Windows numbers them; the
        // frequency window still applies to every core.
        public bool AffinityEnabled { get; set; }
        public List<int>? AffinityThreads { get; set; }

        // The game's own overlay, in place of the Overlay page's.
        public bool OverlayEnabled { get; set; }
        public Models.GameOverlay Overlay { get; set; } = new();

        // Hydro UI: the Water half's cooling curve (CustomPreset.CoolingCurveProfile) and the
        // game's own RGB.
        public bool WcEnabled { get; set; } = false;
        public string WcRgbMode { get; set; } = "Static";
        public string WcRgbColor { get; set; } = "Red";

        // Fan Control: each half's fan curve (CustomPreset.FanCurveProfile).
        public bool EcFanEnabled { get; set; } = false;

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

        // Lighting: the profiles of the Keyboard and Light Bar pages this game runs
        public bool KbEnabled { get; set; }
        public string? KbProfile { get; set; }
        public bool LbEnabled { get; set; }
        public string? LbProfile { get; set; }
        // CPU and GPU per-game tuning: an extension of the running preset, one half per
        // cooling mode, edited with the Presets page's editor. While the game runs, the half
        // for the cooling now replaces the preset's CPU values, its GPU values, or both, each
        // with its own switch; the preset's firmware mode and fans stay. A part never edited
        // (no changes) leaves the preset's values.
        public bool CpuTuningEnabled { get; set; }
        public bool GpuTuningEnabled { get; set; }


        [JsonConverter(typeof(CustomPresetJsonConverter))]
        public Models.CustomPreset TuningAir { get; set; } = new();

        [JsonConverter(typeof(CustomPresetJsonConverter))]
        public Models.CustomPreset TuningWater { get; set; } = new();

        public Models.CustomPreset TuningFor(Models.CoolingVariant variant) =>
            variant == Models.CoolingVariant.Water ? TuningWater : TuningAir;

        /// <summary>
        /// These settings laid over <paramref name="parent"/>'s, as a new record: a section is on when
        /// either has it on, with this game's values where its own Override is, else the parent's.
        /// The preset underneath is the parent's.
        /// </summary>
        public AdaptivePreset Over(AdaptivePreset parent)
        {
            AdaptivePreset From(bool own) => own ? this : parent;
            AdaptivePreset cooler = From(WcEnabled), flydigi = From(Bs2ProEnabled);

            return new AdaptivePreset
            {
                isAutoSwitch = isAutoSwitch,
                PresetKey = parent.PresetKey,

                CpuTuningEnabled = CpuTuningEnabled || parent.CpuTuningEnabled,
                GpuTuningEnabled = GpuTuningEnabled || parent.GpuTuningEnabled,
                FrequencyEnabled = FrequencyEnabled || parent.FrequencyEnabled,
                EcFanEnabled = EcFanEnabled || parent.EcFanEnabled,
                TuningAir = HalfOver(parent, Models.CoolingVariant.Air),
                TuningWater = HalfOver(parent, Models.CoolingVariant.Water),

                AffinityEnabled = AffinityEnabled || parent.AffinityEnabled,
                AffinityThreads = From(AffinityEnabled).AffinityThreads,
                OverlayEnabled = OverlayEnabled || parent.OverlayEnabled,
                Overlay = From(OverlayEnabled).Overlay,
                KbEnabled = KbEnabled || parent.KbEnabled,
                KbProfile = From(KbEnabled).KbProfile,
                LbEnabled = LbEnabled || parent.LbEnabled,
                LbProfile = From(LbEnabled).LbProfile,

                WcEnabled = WcEnabled || parent.WcEnabled,
                WcRgbMode = cooler.WcRgbMode,
                WcRgbColor = cooler.WcRgbColor,

                Bs2ProEnabled = Bs2ProEnabled || parent.Bs2ProEnabled,
                Bs2ProFanMode = flydigi.Bs2ProFanMode,
                Bs2ProGear = flydigi.Bs2ProGear,
                Bs2ProRpm = flydigi.Bs2ProRpm,
                Bs2ProCurveProfileId = flydigi.Bs2ProCurveProfileId,
                Bs2ProCurvePointsJson = flydigi.Bs2ProCurvePointsJson,
                Bs2ProRgbMode = flydigi.Bs2ProRgbMode,
                Bs2ProRgbR = flydigi.Bs2ProRgbR,
                Bs2ProRgbG = flydigi.Bs2ProRgbG,
                Bs2ProRgbB = flydigi.Bs2ProRgbB,
                Bs2ProBrightness = flydigi.Bs2ProBrightness,
                Bs2ProRgbSpeed = flydigi.Bs2ProRgbSpeed,
            };
        }

        private Models.CustomPreset HalfOver(AdaptivePreset parent, Models.CoolingVariant cooling)
        {
            Models.CustomPreset own = TuningFor(cooling), inherited = parent.TuningFor(cooling);

            // A CPU or GPU part switched on but never edited sets nothing: the parent's runs.
            Models.TuningParts mine = TuningOn & (own.ChangedParts | Models.TuningParts.Frequency);
            var half = new Models.CustomPreset
            {
                FanCurveProfile = (EcFanEnabled ? own : inherited).FanCurveProfile,
                CoolingCurveProfile = (WcEnabled ? own : inherited).CoolingCurveProfile,
            };
            half.CopyTuning(inherited, parent.TuningOn & ~mine);
            half.CopyTuning(own, mine);
            return half;
        }

        /// <summary>The parts of the tuning halves switched on.</summary>
        [JsonIgnore]
        public Models.TuningParts TuningOn =>
            (CpuTuningEnabled ? Models.TuningParts.Cpu : 0)
            | (GpuTuningEnabled ? Models.TuningParts.Gpu : 0)
            | (FrequencyEnabled ? Models.TuningParts.Frequency : 0);

        /// <summary>Gives a stored game both halves and clamps their values (see <see cref="Models.CustomPreset.Normalize"/>).</summary>
        public void Normalize()
        {
            TuningAir ??= new Models.CustomPreset();
            TuningWater ??= new Models.CustomPreset();
            TuningAir.Normalize();
            TuningWater.Normalize();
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
    /// The games' Adaptive settings in the config store, section <see cref="Section"/>: one row
    /// per game, keyed by its name. Every read comes from the store, so each caller gets its own
    /// copy and sees every save; saving or deleting a game writes only that game's row.
    /// </summary>
    public class AdaptivePresetManager
    {
        public const string Section = "adaptive-games";

        private readonly OpenChassis.Storage.IConfigStore _store;

        public static AdaptivePresetManager Default { get; } = new(ConfigDatabase.Store);

        public AdaptivePresetManager(OpenChassis.Storage.IConfigStore store) => _store = store;

        public IEnumerable<string> GetPresetNames() => _store.Read(Section).Keys;

        public AdaptivePreset? GetPreset(string presetName) =>
            _store.Read(Section).TryGetValue(presetName, out string? json) ? Deserialize(presetName, json) : null;

        /// <summary>Whether a game's own overlay needs RTSS running before the game starts.</summary>
        public bool AnyGameShowsOverlay() =>
            GetPresetNames().Any(name => GetPreset(name) is { OverlayEnabled: true, Overlay.Show: true });

        public void SavePreset(string name, AdaptivePreset preset) => SavePresets(new Dictionary<string, AdaptivePreset> { [name] = preset });

        /// <summary>Saves several games in one transaction (a backup restore).</summary>
        public void SavePresets(IReadOnlyDictionary<string, AdaptivePreset> presets) =>
            _store.Write(Section, presets.ToDictionary(game => game.Key, game => (string?)Serialize(game.Value)));

        public void DeletePreset(string name) => _store.Write(Section, new Dictionary<string, string?> { [name] = null });

        /// <summary>A stored game; null, logged, when its row no longer reads.</summary>
        private static AdaptivePreset? Deserialize(string name, string json)
        {
            try
            {
                AdaptivePreset? preset = JsonConvert.DeserializeObject<AdaptivePreset>(json);
                preset?.Normalize();
                return preset;
            }
            catch (JsonException ex)
            {
                Scripts.Misc.DiagnosticLogger.LogError(ex, $"[Adaptive] game '{name}' is unreadable; skipped");
                return null;
            }
        }

        internal static string Serialize(AdaptivePreset preset) => JsonConvert.SerializeObject(preset);
    }
}