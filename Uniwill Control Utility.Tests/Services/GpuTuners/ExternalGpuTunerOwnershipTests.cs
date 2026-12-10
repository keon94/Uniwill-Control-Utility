using System.Text.RegularExpressions;

namespace Uniwill_Control_Utility.Tests.Services.GpuTuners;

/// <summary>
/// While GPU tuning is External, UCU must write nothing to the GPU, from any page. Every GPU
/// write ends in an NvTuning Set/Apply/Reset method, so each one checks the gate first.
/// </summary>
public sealed class ExternalGpuTunerOwnershipTests
{
    // These only call a gated writer: ResetMaxGPUClock -> SetMaxGPUClock,
    // ResetPowerLimitToDefault -> SetPowerLimit.
    private static readonly string[] Delegating = { "ResetMaxGPUClock", "ResetPowerLimitToDefault" };

    [Fact]
    public void EveryNvTuningWriter_StepsAsideForAnExternalTuner()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(),
            "Uniwill Control Utility", "Scripts", "GPUs", "NVIDIA", "NvTuning.cs"));

        var writers = Regex.Matches(source, @"public static int ((?:Set|Apply|Reset)\w*)\([^)]*\)\s*\{\s*([^\r\n]*)")
            .Where(m => !Delegating.Contains(m.Groups[1].Value))
            .ToList();

        Assert.NotEmpty(writers);
        Assert.All(writers, m => Assert.True(
            m.Groups[2].Value.StartsWith($"if (HandedToExternalTuner(nameof({m.Groups[1].Value})))", StringComparison.Ordinal),
            $"{m.Groups[1].Value} writes to the GPU without checking HandedToExternalTuner first"));
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Uniwill Control Utility")) &&
                Directory.Exists(Path.Combine(dir.FullName, "Uniwill Control Utility.Tests")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
