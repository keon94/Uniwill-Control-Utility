using System;

namespace OpenChassis.Hardware.Ec
{
    /// <summary>
    /// The EC fan-duty registers read in one lock, shared by every consumer that
    /// shows fan state (dashboard, fan page, tray, overlay). Raw values are on the
    /// EC 0-200 scale; <see cref="CpuFanPercent"/> converts them for display. The RPMs
    /// are what the EC's tach registers say, plausible or not.
    /// </summary>
    public readonly record struct EcFanDutySnapshot(
        int CpuFanDuty,
        int GpuFanDuty,
        int CpuFanRpm,
        int GpuFanRpm)
    {
        public static EcFanDutySnapshot Empty { get; } = new();

        public int CpuFanPercent => DutyToPercent(CpuFanDuty);
        public int GpuFanPercent => DutyToPercent(GpuFanDuty);

        private static int DutyToPercent(int duty) =>
            (int)Math.Round(Math.Clamp(duty, 0, 200) * 100.0 / 200.0);
    }
}
