using UCU.Contracts;
using UCU.Contracts.Capabilities;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>The CPU fan's increase sits on top of whichever curve runs, up to that curve's own maximum.</summary>
public sealed class RaisedFanCapabilityTests
{
    private static readonly FanCurveDto Curve = new()
    {
        Name = "Quiet",
        DutyPercentByZone = [0, 30, 60, 80],
        MaxDutyPercentByZone = [0, 30, 75, 100],
    };

    private static readonly int[] Temps = [0, 30, 60, 86];

    private readonly FakeFan _fan = new();
    private readonly RaisedFanCapability _raised;

    public RaisedFanCapabilityTests() => _raised = new RaisedFanCapability(_fan);

    [Fact]
    public async Task AnIncrease_RewritesTheRunningCurve_ForTheCpuFanOnly_UpToItsMaximum()
    {
        await _raised.ApplyCurveAsync(Curve, Curve);
        await _raised.SetCpuIncreaseAsync(10);
        await _raised.SetCpuIncreaseAsync(20);
        await _raised.SetCpuIncreaseAsync(0);

        Assert.Equal(["0,30,60,80 / 0,30,60,80", "0,30,70,90 / 0,30,60,80", "0,30,75,100 / 0,30,60,80", "0,30,60,80 / 0,30,60,80"], _fan.Writes);
    }

    [Fact]
    public async Task ACurveWrittenMeanwhile_IsRaisedToItsOwnMaximum()
    {
        await _raised.SetCpuIncreaseAsync(20);
        await _raised.ApplyCurveAsync(Curve with { MaxDutyPercentByZone = [] }, Curve);
        _raised.SmartFanCeiling = 110;
        await _raised.ApplySmartFanDutyAsync([0, 90, 200], [0, 90, 200]);

        Assert.Equal(["0,30,60,80 / 0,30,60,80", "0,110,200 / 0,90,200"], _fan.Writes);
    }

    [Theory]
    [InlineData(20, 0, 0)]
    [InlineData(59, 0, 30)]
    [InlineData(70, 15, 70)]
    [InlineData(95, 20, 90)]
    public async Task TheRoomLeft_AndTheDuty_AreThoseAtThatTemperature(int celsius, int room, int dutyWithTenMore)
    {
        await _raised.ApplyCurveAsync(Curve, Curve, Temps, Temps);
        Assert.Equal(room, _raised.CpuHeadroomAt(celsius));
        Assert.Equal(dutyWithTenMore, _raised.CpuDutyAt(celsius, 10));
    }

    [Fact]
    public async Task OnceTheFirmwareRunsTheFans_NoCurveComesBack()
    {
        await _raised.ApplyCurveAsync(Curve, Curve, Temps, Temps);
        await _raised.RestoreAutoControlAsync();
        await _raised.SetCpuIncreaseAsync(10);

        Assert.Equal(0, _raised.CpuHeadroomAt(95));
        Assert.Null(_raised.CpuDutyAt(95, 10));
        Assert.Equal(["0,30,60,80 / 0,30,60,80", "firmware"], _fan.Writes);
    }

    private sealed class FakeFan : IFanCapability
    {
        public List<string> Writes { get; } = [];

        private Task Note(string write)
        {
            Writes.Add(write);
            return Task.CompletedTask;
        }

        public Task ApplyCurveAsync(FanCurveDto cpu, FanCurveDto gpu, int[]? cpuTemps = null, int[]? gpuTemps = null, CancellationToken cancellationToken = default) =>
            Note($"{string.Join(',', cpu.DutyPercentByZone)} / {string.Join(',', gpu.DutyPercentByZone)}");

        public Task ApplySmartFanDutyAsync(byte[] cpuDuty, byte[] gpuDuty, CancellationToken cancellationToken = default) =>
            Note($"{string.Join(',', cpuDuty)} / {string.Join(',', gpuDuty)}");

        public Task RestoreAutoControlAsync(CancellationToken cancellationToken = default) => Note("firmware");

        public Task<FanStatusDto> GetStatusAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ToggleTurboAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ResetStateAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> SetFanBoostAsync(bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ApplySmartFanCurveAsync(SmartFanCurveDto curve, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UnlockManualModeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
