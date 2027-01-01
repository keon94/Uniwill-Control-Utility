using UCU.Contracts;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class ThisLaptopFeaturesTests : IDisposable
{
    public void Dispose() => ThisLaptop.Learn(Report(LaptopFeatures.All));

    [Fact]
    public void UntilTheEngineReports_EverythingIsOffered()
    {
        ThisLaptop.Learn(Report(LaptopFeatures.Battery, ecAvailable: false)); // the EC did not answer
        ThisLaptop.Learn(Report(LaptopFeatures.None));                        // an older engine

        Assert.True(ThisLaptop.Supports(LaptopFeatures.All));
    }

    [Fact]
    public void ThePagesFollowTheReport()
    {
        int changes = 0;
        void Count() => changes++;
        ThisLaptop.FeaturesChanged += Count;

        ThisLaptop.Learn(Report(LaptopFeatures.Battery | LaptopFeatures.FanCurves));
        ThisLaptop.Learn(Report(LaptopFeatures.Battery | LaptopFeatures.FanCurves));
        ThisLaptop.FeaturesChanged -= Count;

        Assert.Equal(1, changes);
        Assert.True(ThisLaptop.Supports(LaptopFeatures.FanCurves));
        Assert.False(ThisLaptop.Supports(LaptopFeatures.GpuMux));
    }

    private static EngineInfoDto Report(LaptopFeatures features, bool ecAvailable = true) =>
        new() { EcAvailable = ecAvailable, Features = features };
}
