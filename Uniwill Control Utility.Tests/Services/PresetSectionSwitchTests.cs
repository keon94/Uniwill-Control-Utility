using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The Presets page's section switches: off, a profile runs the system's own CPU limits or
/// Curve Optimizer for that part, and keeps its own values for when the switch is on again.
/// </summary>
public sealed class PresetSectionSwitchTests
{
    private const long Mb = 1024L * 1024L;

    private static CpuTopology TwoByEight() =>
        CpuTopologyReader.Build(
            Enumerable.Range(0, 16).Select(i => (0b11UL << (i * 2), true)),
            new List<(ulong, long)> { (0x0000_FFFFUL, 96 * Mb), (0xFFFF_0000UL, 32 * Mb) });

    [Fact]
    public void SystemCurveOptimizer_WritesTheSystemsCurve_WhateverOffsetsTheHalfKeeps()
    {
        var system = new List<string>();
        PresetProfileApplier.AppendCoCommands(system,
            new CustomPreset { CpuCoMode = CpuCoMode.System, CpuCoCcd0 = -30, CpuCoUnifiedValue = -20, CpuCoPerCore = new[] { -40 } },
            TwoByEight());

        var own = new List<string>();
        PresetProfileApplier.AppendSystemCurve(own, TwoByEight());

        Assert.Equal(own, system);
    }

    [Fact]
    public void AUnifiedOffsetAlone_IsACpuEdit_TheSystemCurveAloneIsNot()
    {
        // Loaded as unedited, a half shows the defaults, and its next save writes them over it.
        Assert.Equal(TuningParts.Cpu, new CustomPreset { CpuCoMode = CpuCoMode.Unified, CpuCoUnifiedValue = -20 }.ChangedParts);
        Assert.Equal(TuningParts.None, new CustomPreset { CpuCoMode = CpuCoMode.System }.ChangedParts);
    }

    [Fact]
    public void PowerLimitsOff_RunTheCategorysStockLimits_AndTheHalfKeepsItsOwn()
    {
        var half = new CustomPreset { CpuPowerEnabled = false, CpuSustained = 160, CpuBoost = 170, CpuTjMax = 90 };

        CustomPreset applied = PresetProfileApplier.WithStockPower(half, PresetCategory.Office, CoolingVariant.Air);

        Assert.Equal((160, 170, 90), (half.CpuSustained, half.CpuBoost, half.CpuTjMax));
        Assert.True(applied.CpuSustained < 160);
        Assert.Equal(95, applied.CpuTjMax);
        Assert.Equal((applied.CpuSustained, applied.CpuBoost), (applied.IntelPl1, applied.IntelPl2));
        Assert.False(applied.CpuPowerEnabled);

        var on = new CustomPreset { CpuSustained = 160 };
        Assert.Same(on, PresetProfileApplier.WithStockPower(on, PresetCategory.Office, CoolingVariant.Air));
    }

    [Fact]
    public void AsApplied_CarriesTheSystemsValuesForSwitchedOffSections()
    {
        var profile = new PowerProfile
        {
            Category = PresetCategory.Office,
            Air = new CustomPreset { CpuPowerEnabled = false, CpuSustained = 160, CpuFrequencyEnabled = false, CpuMaxFrequencyMhz = 3000, GpuTgp = 120 },
        };

        CustomPreset shown = PresetProfileApplier.AsApplied(new PresetSelection(profile.Category, profile), CoolingVariant.Air);

        Assert.True(shown.CpuPowerEnabled && shown.CpuFrequencyEnabled);
        Assert.True(shown.CpuSustained < 160);
        Assert.Equal((0, 120), (shown.CpuMaxFrequencyMhz, shown.GpuTgp));
        Assert.Equal((160, 3000), (profile.Air.CpuSustained, profile.Air.CpuMaxFrequencyMhz));
    }
}
