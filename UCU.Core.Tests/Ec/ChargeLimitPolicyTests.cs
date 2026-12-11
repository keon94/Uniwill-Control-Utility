using UCU.Core.Ec;

namespace UCU.Core.Tests.Ec;

/// <summary>
/// Holding a 5 % limit with the EC's three modes (0 / 1 / 2 = 100 / 80 / 60 % ceilings):
/// below the limit the mode above it charges, at the limit the mode below it holds.
/// </summary>
public sealed class ChargeLimitPolicyTests
{
    private const int Full = 0, Balanced = 1, Stationary = 2;

    [Theory]
    // 90 % with a 5-point gap: hold on the 80 % mode, charge on the 100 % mode.
    [InlineData(90, 100, Full, Balanced)]       // the field case: full battery, held where it is
    [InlineData(90, 90, Full, Balanced)]        // reached the limit: stop
    [InlineData(90, 87, Balanced, Balanced)]    // inside the gap while holding: keep holding
    [InlineData(90, 87, Full, Full)]            // inside the gap while charging: finish the charge
    [InlineData(90, 85, Balanced, Full)]        // at the restart point: charge
    [InlineData(90, -1, Full, Balanced)]        // unknown charge level: the safe side
    // 70 % sits between the 60 % and 80 % modes.
    [InlineData(70, 72, Balanced, Stationary)]
    [InlineData(70, 60, Stationary, Balanced)]
    // A firmware limit is just its mode, whatever the charge.
    [InlineData(80, 50, Full, Balanced)]
    [InlineData(80, 95, Full, Balanced)]
    public void ModeFor_HoldsAtTheLimit_AndChargesFromTheRestartPoint(int target, int charge, int current, int expected)
    {
        Assert.Equal(expected, ChargeLimitPolicy.ModeFor(new ChargeLimit(target, 5), charge, current));
    }

    [Theory]
    [InlineData(95, Balanced)]
    [InlineData(85, Balanced)]
    [InlineData(75, Stationary)]
    [InlineData(65, Stationary)]
    [InlineData(100, Full)]
    [InlineData(60, Stationary)]
    public void WhileAway_TheModeNeverChargesPastTheLimit(int target, int expected)
    {
        Assert.Equal(expected, ChargeLimitPolicy.ModeWhileAway(new ChargeLimit(target, 5)));
    }

    [Fact]
    public void Thresholds_UseTheOwnersGap_ExceptOnFirmwareLimits()
    {
        Assert.Equal((90, 82), ChargeLimitPolicy.Thresholds(new ChargeLimit(90, 8)));
        Assert.Equal(EcBatteryCodec.ThresholdsForMode(Balanced), ChargeLimitPolicy.Thresholds(new ChargeLimit(80, 8)));
    }

    [Fact]
    public void Choices_Are100To60InFiveSteps()
    {
        Assert.Equal(new[] { 100, 95, 90, 85, 80, 75, 70, 65, 60 }, ChargeLimit.Choices);
    }

    [Theory]
    [InlineData(72, 5)]
    [InlineData(55, 5)]
    [InlineData(90, 4)]
    [InlineData(90, 15)]
    public void Validate_RejectsOffGridLimitsAndGaps(int target, int delta)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChargeLimit(target, delta).Validate());
    }
}
