using UCU.Contracts;
using UCU.Hardware.Ec;

namespace UCU.Engine.Tests;

public sealed class ChargeLimitVerbTests
{
    [Fact]
    public async Task ALimitBetweenModes_HoldsAFullBattery_AndIsKeptForTheNextBoot()
    {
        var transport = new FakeEcTransport();
        transport.Preset(EcEngine.REG_BATTERY_SOC, 100);
        transport.Preset(EcEngine.REG_BATTERY_MODE, 0x08); // 100 % mode
        await using var host = await EngineHostFixture.StartAsync(transport: transport);

        await host.Battery.SetChargeLimitAsync(new ChargeLimitDto { TargetPercent = 90, RestartDelta = 5 });

        // At 100 % the 80 % mode holds the charge; the thresholds show the owner's gap.
        Assert.Equal((byte)0x18, host.Fake.LastWriteAt(EcEngine.REG_BATTERY_MODE)!.Value);
        BatteryThresholdsDto thresholds = await host.Battery.GetThresholdsAsync();
        Assert.Equal((90, 85), (thresholds.UpPercent, thresholds.DownPercent));
        Assert.True(File.Exists(Path.Combine(host.Options.LogDirectory!, "charge-limit.json")));
    }

    [Fact]
    public async Task AnOffGridLimit_IsRefused()
    {
        await using var host = await EngineHostFixture.StartAsync();

        EngineException ex = await Assert.ThrowsAsync<EngineException>(() =>
            host.Battery.SetChargeLimitAsync(new ChargeLimitDto { TargetPercent = 72, RestartDelta = 5 }));

        Assert.Equal(EngineErrorCode.InvalidValue, ex.Code);
    }
}
