using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services.Cooling
{
    /// <summary>
    /// A liquid cooler whose link UCU holds. While any one is attached, presets apply their
    /// Water half; otherwise their Air half. Each cooler driver implements this and is
    /// registered as an <see cref="ILiquidCooler"/> singleton; nothing else in the preset
    /// pipeline knows which vendor or transport is behind it.
    /// </summary>
    public interface ILiquidCooler
    {
        /// <summary>For logs: what the cooler is.</summary>
        string Name { get; }

        /// <summary>True while UCU holds a working link to the cooler.</summary>
        bool IsAttached { get; }

        /// <summary>Raised when <see cref="IsAttached"/> flips, from any thread.</summary>
        event EventHandler? AttachedChanged;
    }

    /// <summary>Which half of a profile the attached coolers call for.</summary>
    public static class LiquidCoolers
    {
        public static CoolingVariant VariantFor(IEnumerable<ILiquidCooler> coolers) =>
            coolers.Any(c => c.IsAttached) ? CoolingVariant.Water : CoolingVariant.Air;
    }
}
