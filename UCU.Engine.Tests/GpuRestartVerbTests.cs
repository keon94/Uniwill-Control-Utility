using UCU.Contracts;
using UCU.Hardware.Gpu;

namespace UCU.Engine.Tests;

/// <summary>gpu.restart_adapters end to end, client proxy to the scripted restarter.</summary>
public sealed class GpuRestartVerbTests
{
    private readonly FakeGpuRestarter _restarter = new();

    [Fact]
    public async Task ARunningAdapter_IsRestarted()
    {
        await using var host = await StartAsync(running: true);

        Assert.True(await host.Gpu.RestartAdaptersAsync());
        Assert.Equal(new[] { "PCI\\GPU" }, _restarter.Restarted);
    }

    [Fact]
    public async Task ADisabledAdapter_IsLeftAlone()
    {
        await using var host = await StartAsync(running: false);

        await Assert.ThrowsAsync<EngineException>(() => host.Gpu.RestartAdaptersAsync());
        Assert.Empty(_restarter.Restarted);
    }

    [Fact]
    public async Task AFailedRestart_AnswersWhy()
    {
        _restarter.Error = "pnputil /restart-device exited with 5";
        await using var host = await StartAsync(running: true);

        var fault = await Assert.ThrowsAsync<EngineException>(() => host.Gpu.RestartAdaptersAsync());
        Assert.Contains("exited with 5", fault.Message);
    }

    private Task<EngineHostFixture> StartAsync(bool running) => EngineHostFixture.StartAsync(o => o with
    {
        PnpDeviceOverride = new FakePnpDeviceService().With("Display", "PCI\\GPU", running: running),
        GpuRestarterOverride = _restarter,
    });
}

/// <summary>Records the adapters it was asked to restart.</summary>
public sealed class FakeGpuRestarter : IGpuRestarter
{
    public List<string?> Restarted { get; } = new();

    public string? Error { get; set; }

    public bool Restart(string? instanceId)
    {
        if (Error is not null)
            throw new InvalidOperationException(Error);

        Restarted.Add(instanceId);
        return true;
    }
}