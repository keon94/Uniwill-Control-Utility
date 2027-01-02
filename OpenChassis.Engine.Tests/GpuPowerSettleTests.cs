using Microsoft.Extensions.Logging.Abstractions;
using OpenChassis.Contracts;

namespace OpenChassis.Engine.Tests;

/// <summary>
/// When the laptop's power budget counts as settled, on a scripted clock: every wait moves it
/// by one read interval, and <see cref="At"/> plays what the firmware does meanwhile.
/// </summary>
public sealed class GpuPowerSettleTests
{
    private readonly FakePowerBudget _budget = new();
    private readonly SortedDictionary<int, Action> _script = new();
    private readonly GpuPowerSettle _settle;
    private int _seconds;

    public GpuPowerSettleTests()
    {
        _settle = new GpuPowerSettle(_budget, NullLogger<GpuPowerSettle>.Instance, () => TimeSpan.FromSeconds(_seconds), (_, _) =>
        {
            _seconds++;
            if (_script.TryGetValue(_seconds, out Action? step))
                step();
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task SettlesFiveSecondsAfterTheLastF7Change()
    {
        _settle.NoteModeWrite("stock mode 2");
        At(8, () => _budget.F7 = 175_000);

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(13, _seconds);
    }

    [Fact]
    public async Task ASteadyF7_StillWaitsTenSecondsAfterAModeWrite()
    {
        _settle.NoteModeWrite("stock mode 2");

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(10, _seconds);
    }

    [Fact]
    public async Task AnotherModeWrite_StartsTheWaitAgain()
    {
        _settle.NoteModeWrite("stock mode 2");
        At(5, () => _settle.NoteModeWrite("stock mode 1"));

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(15, _seconds);
    }

    [Fact]
    public async Task WithNoModeWrite_FiveSteadySecondsAreEnough()
    {
        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(5, _seconds);
    }

    [Fact]
    public async Task AnUnreadableBudget_IsNeverSettled()
    {
        _budget.F7 = null;

        PowerSettleDto answer = await WaitAsync();

        Assert.False(answer.Settled);
        Assert.Contains("could not be read", answer.Reason);
        Assert.Equal(PowerSettleDto.MaxWaitSeconds, _seconds);
    }

    [Fact]
    public async Task ANewerWait_EndsTheOlderOne()
    {
        Task<PowerSettleDto>? newer = null;
        At(2, () => newer = WaitAsync());

        Assert.False((await WaitAsync()).Settled);
        Assert.True((await newer!).Settled);
    }

    [Fact]
    public async Task OverThePipe_AModeWriteIsFollowedToItsEnd()
    {
        await using var host = await EngineHostFixture.StartAsync();
        await host.Power.ApplyOemStockModeAsync(2);
        var waited = System.Diagnostics.Stopwatch.StartNew();

        Assert.True((await host.Gpu.WaitPowerSettledAsync()).Settled);
        Assert.True(waited.Elapsed > TimeSpan.FromSeconds(8), $"settled after {waited.Elapsed}: the mode write was not noted");
    }

    private void At(int second, Action step) => _script[second] = step;

    private Task<PowerSettleDto> WaitAsync() => _settle.WaitAsync(CancellationToken.None);
}
