using System;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// The halves of a profile half's tuning: the CPU's (power and thermal limits, frequency
    /// window, Curve Optimizer) and the GPU's (power, clocks, V-F curve, external tuner profile).
    /// Adaptive Mode switches each on its own for a game.
    /// </summary>
    [Flags]
    public enum TuningParts
    {
        None = 0,
        Cpu = 1,
        Gpu = 2,
        All = Cpu | Gpu,
    }
}
