using System.Text.Json;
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

    /// <summary>A half saved before GPU tuners kept its mVolt+ choice as MVoltProfileId; it still reads, and is written back under the new name.</summary>
    [Fact]
    public void AnEarlierMVoltChoice_Reads_AndIsWrittenUnderTheNewName()
    {
        var preset = JsonSerializer.Deserialize<CustomPreset>($$"""{"MVoltProfileId":"{{LockedOc}}"}""")!;
        string written = JsonSerializer.Serialize(preset);

        Assert.Equal(LockedOc, preset.GpuTunerProfileId);
        Assert.Contains($"\"GpuTunerProfileId\":\"{LockedOc}\"", written);
        Assert.DoesNotContain("MVoltProfileId", written);
    }
}
