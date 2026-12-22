namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The tuning editor's values as a status readout shows them: the power numbers last loaded
    /// or written (not the sliders mid-edit), and the Curve Optimizer offset and GPU clock offsets
    /// as they stand, already formatted ("-5", "-20 | -15", "Curve"). With
    /// <paramref name="CpuPowerFromSystem"/> the CPU limits are the system's own, not the numbers.
    /// </summary>
    public sealed record PresetTuningSummary(
        double CpuSustained,
        double CpuBoost,
        int CpuTjMax,
        double IntelPl1,
        double IntelPl2,
        string CoOffset,
        double GpuTgp,
        bool GpuDynamicBoost,
        double GpuDbOffset,
        string GpuCoreClock,
        string GpuMemClock,
        bool CpuPowerFromSystem);
}
