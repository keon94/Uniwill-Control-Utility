using System;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// The parts of a profile half's tuning: the CPU's power and thermal limits and Curve
    /// Optimizer, the GPU's power, clocks, V-F curve and external tuner profile, and the CPU
    /// frequency window. Adaptive Mode switches each on its own for a game.
    /// </summary>
    [Flags]
    public enum TuningParts
    {
        None = 0,
        Cpu = 1,
        Gpu = 2,
        Frequency = 4,
        All = Cpu | Gpu | Frequency,
    }
}
