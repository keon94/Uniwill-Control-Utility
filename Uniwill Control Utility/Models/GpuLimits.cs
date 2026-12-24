using System;
using System.Collections.Generic;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>What holds the GPU's clocks back (PerfCap reasons). Several can hold at once.</summary>
    [Flags]
    public enum GpuLimits
    {
        None = 0,
        Power = 1,
        PowerBrake = 2,
        Thermal = 4,
        Reliability = 8,
        BoardLimit = 16,
        Hardware = 32,
        Idle = 64,
    }

    public static class GpuLimitsExtensions
    {
        /// <summary>The limits in NVML's clocks event reasons bit mask; its bits for clocks set by software are not limits.</summary>
        public static GpuLimits FromNvml(ulong reasons)
        {
            const ulong idle = 0x1, softwarePower = 0x4, hardware = 0x8, softwareThermal = 0x20,
                hardwareThermal = 0x40, powerBrake = 0x80, boardLimit = 0x200, reliability = 0x400;

            var limits = GpuLimits.None;
            if ((reasons & softwarePower) != 0) limits |= GpuLimits.Power;
            if ((reasons & powerBrake) != 0) limits |= GpuLimits.PowerBrake;
            if ((reasons & (softwareThermal | hardwareThermal)) != 0) limits |= GpuLimits.Thermal;
            if ((reasons & reliability) != 0) limits |= GpuLimits.Reliability;
            if ((reasons & boardLimit) != 0) limits |= GpuLimits.BoardLimit;
            if ((reasons & idle) != 0) limits |= GpuLimits.Idle;

            // Set along with its own cause, when the driver knows it.
            if ((reasons & hardware) != 0 && (reasons & (hardwareThermal | powerBrake)) == 0)
                limits |= GpuLimits.Hardware;

            return limits;
        }

        /// <summary>Short names, as GPU-Z shows them.</summary>
        public static string ToShortText(this GpuLimits limits)
        {
            var names = new List<string>();
            if (limits.HasFlag(GpuLimits.Power)) names.Add("Pwr");
            if (limits.HasFlag(GpuLimits.PowerBrake)) names.Add("Brake");
            if (limits.HasFlag(GpuLimits.Thermal)) names.Add("Thrm");
            if (limits.HasFlag(GpuLimits.Reliability)) names.Add("VRel");
            if (limits.HasFlag(GpuLimits.BoardLimit)) names.Add("Board");
            if (limits.HasFlag(GpuLimits.Hardware)) names.Add("HW");
            if (limits.HasFlag(GpuLimits.Idle)) names.Add("Idle");
            return names.Count > 0 ? string.Join(" ", names) : "None";
        }
    }
}
