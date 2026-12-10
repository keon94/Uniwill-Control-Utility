using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// A profile stores one TGP and one Dynamic Boost offset for both power modes. Power
/// Boost mode has no Dynamic Boost, so there the offset folds into the TGP instead of
/// being dropped: the GPU gets the same total either way.
/// </summary>
public sealed class PresetGpuPowerTests
{
    [Theory]
    [InlineData(150, true, 25, false, 175, 25)]
    [InlineData(150, true, 25, true, 175, 0)]
    [InlineData(150, false, 25, false, 150, 0)]
    [InlineData(150, false, 25, true, 150, 0)]
    public void PowerBoostMode_FoldsTheDynamicBoostShareIntoTheTgp(
        int tgp, bool dynamicBoost, int offset, bool powerBoostMode, int expectedTotal, int expectedDb)
    {
        var preset = new CustomPreset { GpuTgp = tgp, GpuDynamicBoost = dynamicBoost, GpuDbOffset = offset };

        (int total, int db) = PresetProfileApplier.GpuPowerFor(preset, powerBoostMode);

        Assert.Equal(expectedTotal, total);
        Assert.Equal(expectedDb, db);
    }
}
