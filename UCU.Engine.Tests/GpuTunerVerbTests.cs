namespace UCU.Engine.Tests;

/// <summary>
/// gpu.apply_tuner_profile end to end, client proxy to the (overridden) run. The run is the
/// security-relevant edge: a LocalSystem service starting a program with the user's full
/// token. So the test pins the guard: only mVolt+, only a GUID, passed in canonical form.
/// </summary>
public sealed class GpuTunerVerbTests
{
    [Fact]
    public async Task Apply_RunsOnlyAGuidProfileOfMVolt_AndAnswersTheExitCode()
    {
        var runs = new List<string>();
        await using var host = await EngineHostFixture.StartAsync(o => o with
        {
            GpuTunerRunOverride = id =>
            {
                lock (runs)
                    runs.Add(id);
                return (true, 0);
            },
        });

        var applied = await host.Gpu.ApplyTunerProfileAsync("mvolt", "c3a34ce4-506b-4e62-aa25-1dbbb52997dd");
        var notAGuid = await host.Gpu.ApplyTunerProfileAsync("mvolt", "x --boost-lock on");
        var otherTuner = await host.Gpu.ApplyTunerProfileAsync("afterburner", "C3A34CE4-506B-4E62-AA25-1DBBB52997DD");

        Assert.True(applied.Ran);
        Assert.Equal(0, applied.ExitCode);
        Assert.False(notAGuid.Ran);
        Assert.False(otherTuner.Ran);
        Assert.Equal(new[] { "C3A34CE4-506B-4E62-AA25-1DBBB52997DD" }, runs);
    }
}
