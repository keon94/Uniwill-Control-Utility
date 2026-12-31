using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Tests.Views;

public sealed class FanSpeedTextTests
{
    [Fact]
    public void TheRpm_ShowsOnlyWhereTheLaptopReportsIt()
    {
        Assert.Equal($"43% · {2585:N0} RPM", FanSpeedText.For(43, 2585));
        Assert.Equal("43%", FanSpeedText.For(43, 0));
        Assert.Equal("43%", FanSpeedText.For(43, -1));
        Assert.Equal("--", FanSpeedText.For(0, -1));
    }
}
