using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services.Hydro
{
    /// <summary>What Smart Mode asks the water cooler to run at.</summary>
    public readonly record struct HydroCoolingTarget(int FanPercent, PumpVoltage Pump)
    {
        /// <summary>
        /// The fan duty as the protocol's <see cref="FanSpeed"/> byte. The enum names only
        /// the presets, but the frame carries the raw percentage, so any 1–100 value is sent as-is.
        /// </summary>
        public FanSpeed Fan => FanPercent <= 0 ? FanSpeed.Off : (FanSpeed)Math.Min(FanPercent, 100);
    }

    /// <summary>
    /// The Smart Mode curve: fan duty and pump voltage per temperature, on a fixed
    /// 5 °C grid from 30 °C to 100 °C. The fan is interpolated linearly between grid
    /// points; the pump is a staircase (each point's voltage holds until the next point).
    /// </summary>
    public static class HydroSmartCurve
    {
        public const int MinTempC = 30;
        public const int MaxTempC = 100;
        public const int StepC = 5;

        /// <summary>Smallest fan duty change the cooler honours; targets are snapped to it.</summary>
        public const int FanStepPercent = 1;

        /// <summary>Pump voltages from weakest to strongest (their protocol byte codes are not ordered).</summary>
        public static readonly IReadOnlyList<PumpVoltage> PumpLadder =
            new[] { PumpVoltage.Off, PumpVoltage.V7, PumpVoltage.V8, PumpVoltage.V11 };

        /// <summary>
        /// The read-only Default curve: a quiet, always-running pump up to 65 °C, then a steep
        /// fan ramp with full pump voltage from 85 °C. Tuned on a HYDROC-16 G2 with an LCT22002.
        /// </summary>
        public static List<HydroCurvePoint> CreateDefault() =>
            Normalize(new[]
            {
                new HydroCurvePoint(30, 20, PumpVoltage.V7),
                new HydroCurvePoint(65, 20, PumpVoltage.V7),
                new HydroCurvePoint(70, 42, PumpVoltage.V8),
                new HydroCurvePoint(75, 73, PumpVoltage.V8),
                new HydroCurvePoint(80, 81, PumpVoltage.V8),
                new HydroCurvePoint(85, 90, PumpVoltage.V11),
                new HydroCurvePoint(90, 91, PumpVoltage.V11),
            })!;

        public static bool AreEqual(IReadOnlyList<HydroCurvePoint> a, IReadOnlyList<HydroCurvePoint> b) =>
            a.Select(p => (p.TempC, p.FanPercent, p.GetPump())).SequenceEqual(b.Select(p => (p.TempC, p.FanPercent, p.GetPump())));

        public static IEnumerable<int> GridTemperatures()
        {
            for (int t = MinTempC; t <= MaxTempC; t += StepC)
                yield return t;
        }

        /// <summary>
        /// Builds a curve from the pre-curve settings (two thresholds with an idle and a boost
        /// speed): idle at or below <paramref name="lowC"/>, boost at or above
        /// <paramref name="highC"/>, and an even ramp in between, so the fan and pump step
        /// through their intermediate values instead of jumping.
        /// </summary>
        public static List<HydroCurvePoint> FromThresholds(
            int lowC, int highC,
            PumpVoltage idlePump, PumpVoltage boostPump,
            FanSpeed idleFan, FanSpeed boostFan)
        {
            if (lowC > highC)
                (lowC, highC) = (highC, lowC);

            int idleFanPercent = FanPercentOf(idleFan);
            int boostFanPercent = FanPercentOf(boostFan);

            return GridTemperatures()
                .Select(t =>
                {
                    double progress = RampProgress(t, lowC, highC);
                    int fan = (int)Math.Round(Lerp(idleFanPercent, boostFanPercent, progress), MidpointRounding.AwayFromZero);
                    return new HydroCurvePoint(t, fan, PumpAlongLadder(idlePump, boostPump, progress));
                })
                .ToList();
        }

        /// <summary>
        /// Returns a curve with exactly one point per grid temperature and values in range.
        /// Missing grid points are filled from their neighbours, so a hand-edited or partial
        /// settings file cannot break the control loop. Returns null for an empty curve.
        /// </summary>
        public static List<HydroCurvePoint>? Normalize(IReadOnlyList<HydroCurvePoint>? points)
        {
            var known = points?
                .GroupBy(p => p.TempC)
                .Select(g => g.Last())
                .OrderBy(p => p.TempC)
                .ToList();

            if (known is not { Count: > 0 })
                return null;

            return GridTemperatures()
                .Select(t =>
                {
                    var target = Evaluate(known, t);
                    return new HydroCurvePoint(t, target.FanPercent, target.Pump);
                })
                .ToList();
        }

        /// <summary>
        /// The target for <paramref name="tempC"/> on a curve sorted by temperature.
        /// Temperatures outside the curve use its first or last point.
        /// </summary>
        public static HydroCoolingTarget Evaluate(IReadOnlyList<HydroCurvePoint> curve, double tempC)
        {
            if (curve.Count == 0)
                throw new ArgumentException("The curve has no points.", nameof(curve));

            int lower = LastIndexAtOrBelow(curve, tempC);
            if (lower < 0)
                return TargetOf(curve[0], curve[0].FanPercent);

            var from = curve[lower];
            if (lower == curve.Count - 1)
                return TargetOf(from, from.FanPercent);

            var to = curve[lower + 1];
            double fraction = (tempC - from.TempC) / (to.TempC - from.TempC);
            return TargetOf(from, Lerp(from.FanPercent, to.FanPercent, fraction));
        }

        /// <summary>
        /// The temperature-RGB colour for a fan duty: green at the curve's quietest fan,
        /// red at its loudest, white anywhere in between.
        /// </summary>
        public static RgbColor RgbFor(IReadOnlyList<HydroCurvePoint> curve, int fanPercent)
        {
            int quietest = curve.Min(p => p.FanPercent);
            int loudest = curve.Max(p => p.FanPercent);

            if (fanPercent <= quietest) return RgbColor.Green;
            if (fanPercent >= loudest) return RgbColor.Red;
            return RgbColor.White;
        }

        public static int FanPercentOf(FanSpeed speed) => speed == FanSpeed.Off ? 0 : (int)speed;

        private static HydroCoolingTarget TargetOf(HydroCurvePoint stair, double fanPercent) =>
            new(SnapFan(fanPercent), stair.GetPump());

        private static int SnapFan(double fanPercent)
        {
            int snapped = (int)Math.Round(fanPercent / FanStepPercent, MidpointRounding.AwayFromZero) * FanStepPercent;
            return Math.Clamp(snapped, 0, 100);
        }

        private static int LastIndexAtOrBelow(IReadOnlyList<HydroCurvePoint> curve, double tempC)
        {
            int index = -1;
            for (int i = 0; i < curve.Count && curve[i].TempC <= tempC; i++)
                index = i;
            return index;
        }

        private static double RampProgress(int tempC, int lowC, int highC)
        {
            if (highC == lowC)
                return tempC >= highC ? 1 : 0;
            return Math.Clamp((tempC - lowC) / (double)(highC - lowC), 0, 1);
        }

        private static PumpVoltage PumpAlongLadder(PumpVoltage from, PumpVoltage to, double progress)
        {
            int fromRung = RungOf(from);
            int toRung = RungOf(to);
            int rung = (int)Math.Round(Lerp(fromRung, toRung, progress), MidpointRounding.AwayFromZero);
            return PumpLadder[rung];
        }

        /// <summary>The pump's position on <see cref="PumpLadder"/>, weakest first.</summary>
        public static int RungOf(PumpVoltage pump)
        {
            for (int i = 0; i < PumpLadder.Count; i++)
                if (PumpLadder[i] == pump) return i;
            return 1; // unknown code: treat as the lowest running voltage
        }

        private static double Lerp(double from, double to, double fraction) => from + (to - from) * fraction;
    }
}
