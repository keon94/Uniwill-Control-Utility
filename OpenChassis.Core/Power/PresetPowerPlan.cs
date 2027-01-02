namespace OpenChassis.Core.Power
{
    /// <summary>
    /// The power state one preset apply is written for. The SMU limits, the Curve
    /// Optimizer and the EC limits of one apply must all belong to the same state: a
    /// preset's undervolt is tuned at its own power, and deep CO under the battery clamp
    /// is the unstable regime on the 9955HX3D. On 2026-12-10 at 22:57 an AC preset's
    /// −40/−25 stayed live while its EC write, reading a line that now reported battery,
    /// clamped the CPU to 40 W. The machine hard-reset within seconds.
    ///
    /// So the plan settles the state once, before the CO is written. When the battery
    /// envelope cuts the preset's limits, the preset's CO does not run: the stock curve
    /// (CO 0) does. A preset that fits the envelope, such as a battery preset, keeps its
    /// own CO, because its limits stand as it was tuned.
    /// </summary>
    public sealed record PresetPowerPlan(bool OnBattery, BatteryPowerPolicy.Verdict Limits, int CpuCeiling)
    {
        /// <summary>True when this apply must write the stock curve instead of the preset's
        /// CO: the battery envelope cut the limits the CO was tuned for.</summary>
        public bool UsesStockCurve => Limits.Clamped;

        /// <summary>The plan for a preset asking <paramref name="pl1"/>/<paramref name="pl2"/>
        /// watts with the line in the given state.</summary>
        public static PresetPowerPlan For(int pl1, int pl2, bool onBattery, int cpuCeiling) =>
            new(onBattery, BatteryPowerPolicy.ClampCpu(pl1, pl2, onBattery, cpuCeiling), cpuCeiling);

        /// <summary>
        /// The plan for the EC write, given the line as it reads now, seconds after the CO
        /// went out. A line that went to battery since makes the plan stricter: the clamp
        /// applies, and with it the stock curve (see <see cref="MustResetCurveFor"/>). A line
        /// that came back to AC never loosens it: the curve already written belongs to the
        /// battery plan, and the newer change re-applies the preset for AC.
        /// </summary>
        public PresetPowerPlan Recheck(bool liveOnBattery) =>
            OnBattery || !liveOnBattery
                ? this
                : For(Limits.RequestedPl1, Limits.RequestedPl2, onBattery: true, CpuCeiling);

        /// <summary>True when going from this plan (what the apply wrote) to
        /// <paramref name="next"/> needs the stock curve written before next's limits.</summary>
        public bool MustResetCurveFor(PresetPowerPlan next) => next.UsesStockCurve && !UsesStockCurve;
    }
}
