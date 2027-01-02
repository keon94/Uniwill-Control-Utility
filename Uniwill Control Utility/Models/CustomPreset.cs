using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// How the CPU's Curve Optimizer offsets are addressed. Unified writes one value for the
    /// whole package; PerCcd writes one per CCD; PerCore writes one per physical core.
    /// Per-core is the only mode that needs a topology to know how many cores exist. System
    /// sets no offset: every core runs the stock curve, as under a Default.
    /// </summary>
    public enum CpuCoMode
    {
        Unified,
        PerCcd,
        PerCore,
        System
    }

    /// <summary>
    /// One set of tuning controls (CPU + GPU + V-F curve): a power profile's Air or Water half,
    /// or an Adaptive game's.
    /// </summary>
    public class CustomPreset
    {
        /// <summary> CPU Sustained (SPL) in watts </summary>
        public double CpuSustained { get; set; } = 75;

        /// <summary> CPU Boost (FPL) in watts </summary>
        public double CpuBoost { get; set; } = 85;

        /// <summary> CPU TjMax in degrees Celsius </summary>
        public double CpuTjMax { get; set; } = 95;

        /// <summary>
        /// How far CPU Throttling Prevention may raise <see cref="CpuSustained"/> for a while, in watts;
        /// at or below it, not at all.
        /// </summary>
        public double CpuSustainedCeiling { get; set; } = 0;

        /// <summary>The same for <see cref="CpuTjMax"/>, in degrees Celsius.</summary>
        public double CpuTjMaxCeiling { get; set; } = 0;

        /// <summary>
        /// Whether this half sets the CPU power and thermal limits above. Off, the profile runs its
        /// category's stock limits and leaves the EC limits to the firmware mode, as its Default does;
        /// the values above are kept for when it is on again.
        /// </summary>
        public bool CpuPowerEnabled { get; set; } = true;

        /// <summary>Whether this half sets the frequency window below. Off lifts the floor and the cap.</summary>
        public bool CpuFrequencyEnabled { get; set; } = true;

        /// <summary>
        /// Highest CPU clock in MHz while this half applies, through the Windows power plan's
        /// Maximum processor frequency on AC and battery; 0 is no limit.
        /// </summary>
        public int CpuMaxFrequencyMhz { get; set; } = 0;

        /// <summary>
        /// Lowest CPU clock in MHz while this half applies, through the Windows power plan's
        /// Minimum processor state on AC and battery; 0 is no floor. Windows holds no floor
        /// above the base clock, so one above it applies as the base clock.
        /// </summary>
        public int CpuMinFrequencyMhz { get; set; } = 0;

        /// <summary> CPU Curve Optimizer offset for CCD0 (signed, -50 to 0) </summary>
        public double CpuCoCcd0 { get; set; } = 0;

        /// <summary> CPU Curve Optimizer offset for CCD1 (signed, -50 to 0) </summary>
        public double CpuCoCcd1 { get; set; } = 0;

        /// <summary>How the Curve Optimizer offsets are addressed.</summary>
        public CpuCoMode CpuCoMode { get; set; } = CpuCoMode.PerCcd;

        /// <summary>
        /// Per-core offsets, indexed by <c>CpuCore.Index</c> from the topology, clamped to
        /// -50..0. Shorter than the core count (or empty) means "not configured": the missing
        /// cores fall back to their CCD's value when the map is built.
        /// </summary>
        public int[] CpuCoPerCore { get; set; } = Array.Empty<int>();


        /// <summary> Unified CO offset value (signed, -50 to 0) </summary>
        public double CpuCoUnifiedValue { get; set; } = 0;

        /// <summary> Intel PL1 in watts </summary>
        public double IntelPl1 { get; set; } = 45;

        /// <summary> Intel PL2 in watts </summary>
        public double IntelPl2 { get; set; } = 60;

        /// <summary> Intel CPU Undervolt in mV </summary>
        public double IntelVolt { get; set; } = 0;

        /// <summary> GPU TGP in watts </summary>
        public double GpuTgp { get; set; } = 150;

        /// <summary> GPU Dynamic Boost enabled </summary>
        public bool GpuDynamicBoost { get; set; } = false;

        /// <summary> GPU Dynamic Boost Offset in watts </summary>
        public double GpuDbOffset { get; set; } = 0;

        /// <summary> GPU Core Clock Offset in MHz </summary>
        public double GpuCoreOffset { get; set; } = 0;

        /// <summary> GPU Memory Clock Offset in MHz </summary>
        public double GpuMemOffset { get; set; } = 0;

        /// <summary> V-F curve offsets: pointIndex → frequencyOffsetMHz </summary>
        public Dictionary<int, int> VfCurveOffsets { get; set; } = new();

        /// <summary>
        /// The external GPU tuner's profile (by id) this half applies while GPU tuning is
        /// External; null leaves the GPU as it is. Ignored while tuning is App-based.
        /// </summary>
        public string? GpuTunerProfileId { get; set; }


        /// <summary>
        /// The fan curve (by name, from this cooling's list on the Fan Control page) that both
        /// fans go back to whenever this half applies; null leaves the page's choice alone.
        /// </summary>
        public string? FanCurveProfile { get; set; }

        /// <summary>
        /// The pump's Smart Mode curve (by name, from the Hydro UI page) that runs again whenever
        /// this half applies; null leaves the page's choice alone. Only a Water half names one.
        /// </summary>
        public string? CoolingCurveProfile { get; set; }

        private static bool Differs(double value, double defaultValue) => Math.Abs(value - defaultValue) > 1e-9;

        /// <summary>
        /// Lowest Curve Optimizer offset the models and the UI accept. AMD's CO is a
        /// reduction only: a positive offset asks for more voltage, which no AGESA version
        /// this app targets documents, and an out-of-range value is the classic way to wedge
        /// a core. The app accepted -30 before the per-core work; -50 is the floor the field
        /// firmware accepts.
        /// </summary>
        public const int CoMinimum = -50;

        /// <summary>Clamps a Curve Optimizer offset to -50..0.</summary>
        public static int ClampCo(int value) => Math.Clamp(value, CoMinimum, 0);

        /// <summary>Clamps a Curve Optimizer offset to -50..0.</summary>
        public static double ClampCo(double value) => Math.Clamp(value, CoMinimum, 0);

        /// <summary>
        /// Keeps a deserialized preset in range: every offset clamped to -50..0, no negative
        /// clock, a null per-core array empty. Pure and idempotent - it runs on load and never writes.
        /// </summary>
        public void Normalize()
        {
            CpuCoUnifiedValue = ClampCo(CpuCoUnifiedValue);
            CpuCoCcd0 = ClampCo(CpuCoCcd0);
            CpuCoCcd1 = ClampCo(CpuCoCcd1);
            CpuMaxFrequencyMhz = Math.Max(0, CpuMaxFrequencyMhz);
            CpuMinFrequencyMhz = Math.Max(0, CpuMinFrequencyMhz);

            if (CpuCoPerCore is null || CpuCoPerCore.Length == 0)
            {
                CpuCoPerCore = Array.Empty<int>();
                return;
            }

            for (int i = 0; i < CpuCoPerCore.Length; i++)
                CpuCoPerCore[i] = ClampCo(CpuCoPerCore[i]);
        }

        /// <summary>
        /// The per-core offsets to write: one entry per topology core, in core order. A value
        /// the preset stores wins; a missing one falls back to its CCD's offset, so a preset
        /// authored under per-CCD keeps its meaning when the user switches to per-core and no
        /// core is left at a stale value. Parts with more than two CCDs (not a target) take
        /// CCD0's value above index 1.
        /// </summary>
        public int[] BuildPerCoreMap(CpuTopology topology)
        {
            ArgumentNullException.ThrowIfNull(topology);

            var map = new int[topology.CoreCount];
            foreach (CpuCore core in topology.Cores)
            {
                int fallback = ClampCo((int)(core.CcdIndex == 0 ? CpuCoCcd0 : CpuCoCcd1));
                map[core.Index] = core.Index < CpuCoPerCore.Length
                    ? ClampCo(CpuCoPerCore[core.Index])
                    : fallback;
            }

            return map;
        }

        /// <summary>Copies the tuning in <paramref name="parts"/>, and nothing else, from another half.</summary>
        public void CopyTuning(CustomPreset from, TuningParts parts)
        {
            if (parts.HasFlag(TuningParts.Cpu))
            {
                (CpuPowerEnabled, CpuSustained, CpuBoost, CpuTjMax) = (from.CpuPowerEnabled, from.CpuSustained, from.CpuBoost, from.CpuTjMax);
                (CpuSustainedCeiling, CpuTjMaxCeiling) = (from.CpuSustainedCeiling, from.CpuTjMaxCeiling);
                (CpuCoMode, CpuCoUnifiedValue, CpuCoCcd0, CpuCoCcd1) = (from.CpuCoMode, from.CpuCoUnifiedValue, from.CpuCoCcd0, from.CpuCoCcd1);
                CpuCoPerCore = (int[])from.CpuCoPerCore.Clone();
                (IntelPl1, IntelPl2, IntelVolt) = (from.IntelPl1, from.IntelPl2, from.IntelVolt);
            }

            if (parts.HasFlag(TuningParts.Gpu))
            {
                (GpuTgp, GpuDynamicBoost, GpuDbOffset) = (from.GpuTgp, from.GpuDynamicBoost, from.GpuDbOffset);
                (GpuCoreOffset, GpuMemOffset, GpuTunerProfileId) = (from.GpuCoreOffset, from.GpuMemOffset, from.GpuTunerProfileId);
                VfCurveOffsets = new Dictionary<int, int>(from.VfCurveOffsets);
            }

            if (parts.HasFlag(TuningParts.Frequency))
                (CpuFrequencyEnabled, CpuMinFrequencyMhz, CpuMaxFrequencyMhz) = (from.CpuFrequencyEnabled, from.CpuMinFrequencyMhz, from.CpuMaxFrequencyMhz);
        }

        /// <summary>True when any CPU/GPU/V-F tuning control differs from its default.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasTuningChanges => ChangedParts != TuningParts.None;

        /// <summary>The parts with a control off its default.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public TuningParts ChangedParts =>
            (HasCpuChanges ? TuningParts.Cpu : TuningParts.None) | (HasGpuChanges ? TuningParts.Gpu : TuningParts.None) |
            (HasFrequencyChanges ? TuningParts.Frequency : TuningParts.None);

        // Every stored offset counts, whatever the mode: a half whose only edit is one of them must
        // load as edited, or the editor shows the defaults and its next save writes them back. The
        // System mode is the stock curve, the default, so it is no change on its own.
        private bool HasCpuChanges => !CpuPowerEnabled ||
            Differs(CpuSustained, 75) || Differs(CpuBoost, 85) || Differs(CpuTjMax, 95) ||
            Differs(CpuSustainedCeiling, 0) || Differs(CpuTjMaxCeiling, 0) ||
            Differs(CpuCoCcd0, 0) || Differs(CpuCoCcd1, 0) || Differs(CpuCoUnifiedValue, 0) ||
            (CpuCoPerCore is not null && CpuCoPerCore.Any(value => value != 0)) ||
            Differs(IntelPl1, 45) || Differs(IntelPl2, 60) || Differs(IntelVolt, 0);

        private bool HasFrequencyChanges => !CpuFrequencyEnabled || CpuMaxFrequencyMhz != 0 || CpuMinFrequencyMhz != 0;

        private bool HasGpuChanges => Differs(GpuTgp, 150) || GpuDynamicBoost || Differs(GpuDbOffset, 0) ||
            Differs(GpuCoreOffset, 0) || Differs(GpuMemOffset, 0) ||
            VfCurveOffsets.Any(p => p.Value != 0) || !string.IsNullOrEmpty(GpuTunerProfileId);

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasChanges => HasTuningChanges;
    }
}
