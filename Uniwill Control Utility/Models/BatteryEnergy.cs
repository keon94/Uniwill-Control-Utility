using System;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>What the battery holds, and the power into it (positive) or out of it (negative).</summary>
    public readonly record struct BatteryEnergy(double RemainingWh, double FullWh, double Watts)
    {
        /// <summary>Less than this is a battery at rest.</summary>
        private const double RestingWatts = 0.5;

        public bool IsCharging => Watts >= RestingWatts;
        public bool IsDischarging => Watts <= -RestingWatts;

        public double WattHoursPerMinute => Watts / 60;

        /// <summary>The charge the battery is heading for: its limit, or full when it is already past that.</summary>
        public int TargetPercent(int chargeLimitPercent) =>
            RemainingWh < FullWh * chargeLimitPercent / 100 ? chargeLimitPercent : 100;

        /// <summary>
        /// How long until the target while charging, or until empty while discharging, at the power
        /// of now; null at rest. Charging slows down near full, so the last part takes longer.
        /// </summary>
        public TimeSpan? TimeLeft(int chargeLimitPercent)
        {
            if (IsCharging)
                return TimeSpan.FromHours(Math.Max(0, FullWh * TargetPercent(chargeLimitPercent) / 100 - RemainingWh) / Watts);
            return IsDischarging ? TimeSpan.FromHours(RemainingWh / -Watts) : null;
        }

        /// <summary>
        /// This reading with its power evened out over the earlier ones, for figures that do not jump
        /// with every load. A change between charging and discharging starts over.
        /// </summary>
        public BatteryEnergy SmoothedFrom(BatteryEnergy? earlier)
        {
            const double weightOfNow = 0.1; // about the last 10 readings
            return earlier is { } last && last.IsCharging == IsCharging && last.IsDischarging == IsDischarging
                ? this with { Watts = last.Watts + weightOfNow * (Watts - last.Watts) }
                : this;
        }
    }
}