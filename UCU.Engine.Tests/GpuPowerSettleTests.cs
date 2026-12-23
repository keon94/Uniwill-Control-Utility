using Microsoft.Extensions.Logging.Abstractions;
using UCU.Contracts;
using UCU.Hardware.Devices;

namespace UCU.Engine.Tests;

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
        At(1, ModeEvent);
        At(3, () => _budget.F7 = 175_000);

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(8, _seconds);
    }

    [Fact]
    public async Task WithoutTheFirmwaresEvent_WaitsOutTheGracePeriod()
    {
        _settle.NoteModeWrite("stock mode 2");

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(10, _seconds);
    }

    [Fact]
    public async Task AnotherModeEvent_StartsTheWaitAgain()
    {
        _settle.NoteModeWrite("stock mode 2");
        At(1, ModeEvent);
        At(5, ModeEvent);

        Assert.True((await WaitAsync()).Settled);
        Assert.Equal(10, _seconds);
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
        var events = new FakeFirmwareEvents();
        await using var host = await EngineHostFixture.StartAsync(o => o with { FirmwareEventsOverride = events });
        await host.Power.ApplyOemStockModeAsync(2);
        Assert.True(SpinWait.SpinUntil(() => events.Listening, TimeSpan.FromSeconds(5)));
        events.Raise(AcpiFirmwareEvents.ModeStateWritten);

        Assert.True((await host.Gpu.WaitPowerSettledAsync()).Settled);
    }

    private void At(int second, Action step) => _script[second] = step;

    private void ModeEvent() => _settle.NoteFirmwareEvent(AcpiFirmwareEvents.ModeStateWritten);

    private Task<PowerSettleDto> WaitAsync() => _settle.WaitAsync(CancellationToken.None);
}
