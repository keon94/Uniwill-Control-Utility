using OpenChassis.Contracts;
using OpenChassis.Core.Ec;
using OpenChassis.Core.Ec.Generated;
using OpenChassis.Hardware.Ec;
using OpenChassis.Platform;

namespace OpenChassis.Engine.Tests;

/// <summary>A laptop's EC offers what its vendor implements; the engine reports it and refuses the rest.</summary>
public sealed class LaptopCapabilityTests
{
    [Fact]
    public async Task TheEngineReports_WhatTheLaptopOffers()
    {
        await using var host = await StartWithBatteryOnlyAsync();

        EngineInfoDto info = await host.Engine.GetInfoAsync();

        Assert.True(info.EcAvailable);
        Assert.Equal(LaptopFeatures.Battery, info.Features);
        Assert.Equal(1, await host.Battery.GetModeAsync());
    }

    [Fact]
    public async Task ACallTheLaptopCannotServe_IsNotSupported()
    {
        await using var host = await StartWithBatteryOnlyAsync();
        var curve = new FanCurveDto { Name = "Custom", DutyPercentByZone = new[] { 0, 50, 100 } };

        foreach (Func<Task> call in new Func<Task>[]
        {
            () => host.Fan.ApplyCurveAsync(curve, curve),
            () => host.Fan.SetFanBoostAsync(true),
            () => host.Fan.GetStatusAsync(),
            () => host.Power.SetPerformanceModeAsync(1),
            () => host.Power.ApplyCpuPowerLimitsAsync(55, 65),
            () => host.Power.GetGpuPowerInfoAsync(),
            () => host.Mux.GetModeAsync(),
            () => host.Keyboard.GetWinLockAsync(),
            () => host.Device.GetMiniLedDimmingAsync(),
        })
        {
            EngineException ex = await Assert.ThrowsAsync<EngineException>(call);
            Assert.Equal(EngineErrorCode.NotSupported, ex.Code);
        }
    }

    [Theory]
    [InlineData(0x02, true)]
    [InlineData(0xFD, false)]
    public async Task LocalDimming_IsReadFromTheEc(byte raw, bool on)
    {
        var transport = new FakeEcTransport();
        transport.Preset(EcVault.REG_LOCAL_DIMMING, raw);
        await using var host = await EngineHostFixture.StartAsync(transport: transport);

        Assert.Equal(on, await host.Device.GetMiniLedDimmingAsync());
    }

    [Theory]
    [InlineData("INOU0000", "Uniwill")]
    [InlineData("PNP0C09", "Generic")]
    public void TheVendor_IsRecognisedByTheLaptopsHardware(string acpiDevice, string vendor)
    {
        Machine machine = Machine.Unknown with { AcpiDevices = new HashSet<string> { acpiDevice } };

        Assert.Equal(vendor, Laptop.Identify(machine).Vendor.Name);
    }

    [Fact]
    public async Task AGenericLaptop_IsAvailable_AndSupportsNothing()
    {
        await using var host = await EngineHostFixture.StartAsync(
            configure: o => o with { EcOverride = Laptop.Identify(Machine.Unknown).CreateEc });

        EngineInfoDto info = await host.Engine.GetInfoAsync();

        Assert.True(info.EcAvailable);
        Assert.Equal(LaptopFeatures.None, info.Features);
        EngineException ex = await Assert.ThrowsAsync<EngineException>(() => host.Device.SetMiniLedDimmingAsync(true));
        Assert.Equal(EngineErrorCode.NotSupported, ex.Code);
    }

    private static Task<EngineHostFixture> StartWithBatteryOnlyAsync() =>
        EngineHostFixture.StartAsync(configure: o => o with { EcOverride = () => new BatteryOnlyEc() });

    private sealed class BatteryOnlyEc : ILaptopEc, IEcBattery
    {
        public IEcBattery Battery => this;

        public EcPlatform Platform => EcPlatform.Amd;
        public bool Open() => true;
        public void Activate() { }
        public void ResetActivation() { }
        public bool IsManualControlOn() => true;
        public void Dispose() { }

        public BatteryTelemetry? ReadBatteryTelemetry() => null;
        public int ReadBatteryTemperatureC() => 30;
        public int GetBatteryMode() => 1;
        public void SetBatteryMode(int mode) { }
        public bool GetBatteryGateStatus() => false;
        public (int UpPercent, int DownPercent) GetBatteryThresholds() => (80, 75);
    }
}
