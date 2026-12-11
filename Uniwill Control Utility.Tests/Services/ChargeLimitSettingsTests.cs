using UCU.Core.Ec;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class ChargeLimitSettingsTests
{
    [Theory]
    [InlineData(0, 5, 1, 80)]   // before custom limits: the saved firmware mode (80 %)
    [InlineData(0, 5, 2, 60)]
    [InlineData(90, 5, 1, 90)]  // a custom limit wins over the old mode
    [InlineData(72, 5, 0, 100)] // off the grid (hand-edited): back to the firmware default
    public void ReadsTheLimit_FallingBackToTheOldModeThenToFull(int percent, int delta, int legacyMode, int expected)
    {
        ChargeLimit limit = ChargeLimitSettings.FromSettings(percent, delta, legacyMode);

        Assert.Equal(expected, limit.TargetPercent);
    }

    [Fact]
    public void AGapOffTheList_FallsBackToTheDefault_KeepingTheLimit()
    {
        Assert.Equal(new ChargeLimit(90, 5), ChargeLimitSettings.FromSettings(90, 7, 0));
    }
}
