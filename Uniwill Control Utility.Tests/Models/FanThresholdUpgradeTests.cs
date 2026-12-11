using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Models;

public sealed class FanThresholdUpgradeTests
{
    private static readonly int[] PreviousDefault = { 0, 55, 60, 65, 70, 75, 80, 85, 90, 95, 97 };

    [Fact]
    public void ASavedPreviousDefault_ReadsAsTheCurrentOne_AndChoicesStay()
    {
        int[]? upgraded = EcFanCurve.UpgradeDefaultTemperatures((int[])PreviousDefault.Clone());
        Assert.Equal(EcFanCurve.DefaultTemperatures, upgraded);
        Assert.NotSame(EcFanCurve.DefaultTemperatures, upgraded);

        int[] chosen = { 0, 40, 50, 60, 65, 70, 75, 80, 85, 90, 97 };
        Assert.Same(chosen, EcFanCurve.UpgradeDefaultTemperatures(chosen));
        Assert.Null(EcFanCurve.UpgradeDefaultTemperatures(null));
    }

    [Fact]
    public void LoadingAPresetOrTheFanSettings_UpgradesEveryThresholdSet()
    {
        var preset = new CustomPreset
        {
            FanUnifiedTempThresholds = (int[])PreviousDefault.Clone(),
            FanCpuTempThresholds = (int[])PreviousDefault.Clone(),
            FanGpuTempThresholds = (int[])PreviousDefault.Clone(),
        };
        preset.Normalize();
        Assert.Equal(30, preset.FanUnifiedTempThresholds![1]);
        Assert.Equal(30, preset.FanCpuTempThresholds![1]);
        Assert.Equal(30, preset.FanGpuTempThresholds![1]);

        var settings = new FanControlSettings
        {
            UnifiedTempThresholds = (int[])PreviousDefault.Clone(),
            CpuTempThresholds = (int[])PreviousDefault.Clone(),
            GpuTempThresholds = (int[])PreviousDefault.Clone(),
        };
        settings.Normalize();
        Assert.Equal(30, settings.UnifiedTempThresholds![1]);
        Assert.Equal(30, settings.CpuTempThresholds![1]);
        Assert.Equal(30, settings.GpuTempThresholds![1]);
    }
}
