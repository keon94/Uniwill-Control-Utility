using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Tests.Services.Hydro;

public sealed class HydroTemperatureGateTests
{
    private const double Hysteresis = 5;
    private static readonly TimeSpan Dwell = TimeSpan.FromSeconds(30);
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly HydroTemperatureGate _gate = new();

    private double Feed(double readingC, double atSeconds) =>
        _gate.Update(readingC, T0.AddSeconds(atSeconds), Hysteresis, Dwell);

    [Fact]
    public void FollowsARiseImmediately()
    {
        Feed(60, 0);

        Assert.Equal(85, Feed(85, 2));
    }

    [Fact]
    public void HoldsThroughADipSmallerThanTheHysteresis()
    {
        Feed(85, 0);

        Assert.Equal(85, Feed(81, 60));
    }

    [Fact]
    public void StepsDownOnlyAfterTheFallHasLastedTheDwellTime()
    {
        Feed(85, 0);

        Assert.Equal(85, Feed(70, 2));
        Assert.Equal(85, Feed(70, 31));
        Assert.Equal(70, Feed(70, 32));
    }

    [Fact]
    public void AReadingBackInsideTheBandRestartsTheDwell()
    {
        Feed(85, 0);
        Feed(70, 2);
        Feed(82, 20);   // a spike back within the hysteresis band

        Assert.Equal(85, Feed(70, 40));
        Assert.Equal(70, Feed(70, 70));
    }

    [Fact]
    public void AfterALoadTheTemperatureStepsDownOneDwellAtATime()
    {
        Feed(85, 0);
        Feed(72, 2);
        Assert.Equal(72, Feed(72, 32));

        Feed(60, 34);
        Assert.Equal(72, Feed(60, 50));
        Assert.Equal(60, Feed(60, 64));
    }
}
