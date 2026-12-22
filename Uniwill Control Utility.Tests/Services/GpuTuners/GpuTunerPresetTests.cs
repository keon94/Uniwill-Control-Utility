using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Services.GpuTuners;

public sealed class GpuTunerPresetTests
{
    private const string LockedOc = "C3A34CE4-506B-4E62-AA25-1DBBB52997DD";

    /// <summary>
    /// A profile half whose only setting is its tuner profile is still a tuned half: it
    /// loads into the editor, takes the fan snapshot on save, and applies.
    /// </summary>
    [Fact]
    public void ATunerProfileAlone_CountsAsTuning()
    {
        Assert.False(new CustomPreset().HasTuningChanges);
        Assert.True(new CustomPreset { GpuTunerProfileId = LockedOc }.HasTuningChanges);
    }
}
