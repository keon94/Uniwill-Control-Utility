using System;
using System.Collections.Generic;
using System.Linq;
using UCU.Contracts;
using UCU.Core.Ec;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// Fan curve profile for the Uniwill EC (RAMFAN2 format).
    /// Per XMG Control Center UserFanTables JSON:
    ///   - The EC has 16 slots (IDs 0-15), but only 0-10 are active (11 points).
    ///   - ID 0: always Duty=0 (fan off below threshold).
    ///   - IDs 1-10: user-editable temperature thresholds, 30-97 °C by default.
    ///   - IDs 11-15: padded with 255 (inactive/reserved).
    ///   - Each point has UpT (ramp up), DownT (ramp down for hysteresis), and Duty (0-255, 255 = sentinel).
    /// </summary>
    public class EcFanCurve
    {
        /// <summary>
        /// The default temperature thresholds of the 11 EC zones (IDs 0-10), and what "Reset
        /// to Default" restores: the engine's own default, so the page shows what the EC uses.
        /// Zone 0 is below the curve (fan off, always 0% duty); zones 1-9 step 8 °C from 30 to
        /// 94 °C, so the curve is controlled from 30 °C; zone 10 is the overflow (97 °C).
        /// </summary>
        public static readonly int[] DefaultTemperatures = EcTemperatureCodec.DefaultTemperatureSteps;

        /// <summary>The CPU fan curve's default thresholds: <see cref="DefaultTemperatures"/>.</summary>
        public static readonly int[] CpuTemperatures = DefaultTemperatures;

        /// <summary>The GPU fan curve's default thresholds: <see cref="DefaultTemperatures"/>.</summary>
        public static readonly int[] GpuTemperatures = DefaultTemperatures;

        /// <summary>
        /// The default before thresholds started at 30 °C: XMG Control Center's 9-point scale,
        /// 55-95 °C in 5 °C steps plus the 97 °C overflow.
        /// </summary>
        private static readonly int[] PreviousDefaultTemperatures = { 0, 55, 60, 65, 70, 75, 80, 85, 90, 95, 97 };

        /// <summary>
        /// Thresholds as they should be read: a saved copy of the previous default becomes the
        /// current default, since it was only the default stored alongside a curve, never a
        /// choice. Anything else, null included, is returned as it is.
        /// </summary>
        public static int[]? UpgradeDefaultTemperatures(int[]? saved) =>
            saved is not null && saved.AsSpan().SequenceEqual(PreviousDefaultTemperatures)
                ? (int[])DefaultTemperatures.Clone()
                : saved;

        /// <summary>Duty percentage (0-100) for each zone index 0-10. Index 0 is always 0.</summary>
        public List<int> Duties { get; set; } = new();

        /// <summary>Human-readable name.</summary>
        public string Name { get; set; } = string.Empty;

        public EcFanCurve()
        {
            Duties = new List<int>(new int[CpuTemperatures.Length]);
        }

        /// <summary>Set duty (0-100%) for a given zone index (0-10).</summary>
        public void SetDuty(int zoneIndex, int percent)
        {
            Duties[zoneIndex] = Math.Clamp(percent, 0, 100);
        }

        /// <summary>Get duty (0-100%) for a given zone index.</summary>
        public int GetDuty(int zoneIndex) => Duties[zoneIndex];

        /// <summary>Enforce monotonically non-decreasing duty values.</summary>
        public void EnforceMonotonicity(int changedIndex, int newValue)
        {
            Duties[changedIndex] = newValue;
            for (int i = changedIndex + 1; i < Duties.Count; i++)
                if (Duties[i] < newValue) Duties[i] = newValue;
            for (int i = changedIndex - 1; i >= 0; i--)
                if (Duties[i] > Duties[i + 1]) Duties[i] = Duties[i + 1];
        }

        /// <summary>
        /// Converts this curve to the 16-byte RAMFAN2 duty table (0-200 scale).
        /// Zones 0-10 = user curve, zones 11-15 = max duty padding.
        /// Zone 0 is always 0 (fan off below threshold).
        /// </summary>
        public byte[] ToEcDutyTable()
        {
            var table = new byte[16];

            for (int i = 0; i < Duties.Count && i < 16; i++)
            {
                // Zone 0 is always 0 (fan off).
                // EC uses 0-200 scale; UI uses 0-100%.
                table[i] = (byte)(i == 0 ? 0 : Duties[i] * 2);
            }

            // Zones 11-15: pad with max duty.
            byte maxDuty = table.Max();
            for (int i = 11; i < 16; i++)
                table[i] = maxDuty;

            return table;
        }

        /// <summary>
        /// Converts to the shape the EC engine consumes: a name for the log plus the
        /// per-zone duty percentages. The engine derives the EC 0-200 duty table itself
        /// (UCU.Core's <c>EcDutyCodec</c>), so the hardware layer receives plain data
        /// and never depends on this UI/persistence model.
        /// </summary>
        public FanCurveDto ToCurveDto() => new FanCurveDto { Name = Name, DutyPercentByZone = Duties };

        /// <summary>Number of zones a curve sets, zone 0 (off) included.</summary>
        public const int ZoneCount = 11;

        /// <summary>A curve from stored duties, each brought into 0-100 %.</summary>
        public static EcFanCurve FromDuties(string name, IEnumerable<int> duties) => new()
        {
            Name = name,
            Duties = duties.Select(d => Math.Clamp(d, 0, 100)).ToList(),
        };

        #region Presets

        /// <summary>The read-only curves, in the order the pickers list them.</summary>
        public static readonly IReadOnlyList<string> DefaultNames =
            new[] { "Silent", "Balanced", "Performance", "Full Speed", "Off" };

        public static bool IsDefault(string? name) => name is not null && DefaultNames.Contains(name);

        /// <summary>The default curve of that name; Balanced for any other name.</summary>
        public static EcFanCurve CreateDefault(string? name) => name switch
        {
            "Silent" => CreateSilent(),
            "Performance" => CreatePerformance(),
            "Full Speed" => CreateFullSpeed(),
            "Off" => CreateOff(),
            _ => CreateBalanced(),
        };

        /// Each preset has 11 duty values for zones 0-10.
        /// Zone 0 is always 0 (fan off below zone 1's threshold).
        /// Zones 1-10 map to the thresholds, 30-97 °C by default.

        public static EcFanCurve CreateSilent() => new()
        {
            Name = "Silent",
            Duties = new List<int> { 0, 20, 25, 30, 38, 43, 48, 53, 58, 58, 58 }
        };

        public static EcFanCurve CreateBalanced() => new()
        {
            Name = "Balanced",
            Duties = new List<int> { 0, 30, 32, 36, 40, 47, 55, 62, 72, 84, 100 }
        };

        public static EcFanCurve CreatePerformance() => new()
        {
            Name = "Performance",
            Duties = new List<int> { 0, 40, 50, 60, 70, 80, 88, 95, 100, 100, 100 }
        };

        public static EcFanCurve CreateFullSpeed() => new()
        {
            Name = "Full Speed",
            Duties = new List<int> { 0, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100 }
        };

        public static EcFanCurve CreateOff() => new()
        {
            Name = "Off",
            Duties = new List<int> { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
        };

        #endregion
    }
}
