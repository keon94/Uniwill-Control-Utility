using UCU.GpuTuners;

namespace Uniwill_Control_Utility.Tests.Services.GpuTuners;

/// <summary>A third-party tuner that throws must never reach a page or a preset apply.</summary>
public sealed class ContainedGpuTunerTests
{
    private sealed class ThrowingTuner : IExternalGpuTuner
    {
        public string Id => "broken";
        public string DisplayName => "Broken Tool";
        public bool IsInstalled => throw new IOException("install moved");
        public bool SupportsProfiles => true;
        public IReadOnlyList<GpuTunerProfile> Profiles() => throw new DirectoryNotFoundException("profiles gone");
        public Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("tool crashed");
    }

    [Fact]
    public async Task EveryThrow_ReadsAsTheHarmlessAnswer_AndIsReported()
    {
        var faults = new List<GpuTunerFault>();
        IExternalGpuTuner tuner = new ContainedGpuTuner(new ThrowingTuner(), faults.Add);

        Assert.False(tuner.IsInstalled);
        Assert.Empty(tuner.Profiles());
        GpuTunerApplyResult result = await tuner.ApplyAsync("id");

        Assert.Equal(GpuTunerApplyStatus.Failed, result.Status);
        Assert.Contains("tool crashed", result.Detail);
        Assert.Equal(new[] { "IsInstalled", "Profiles", "ApplyAsync" }, faults.Select(f => f.Operation));
    }

    [Fact]
    public void TheShippedTunersAreAllContained()
    {
        Assert.All(ExternalGpuTuners.All, tuner => Assert.IsType<ContainedGpuTuner>(tuner));
    }
}
