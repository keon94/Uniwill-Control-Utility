using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Services.MVolt;

public sealed class MVoltPresetTests
{
    /// <summary>
    /// A profile half whose only setting is its mVolt+ profile is still a tuned half: it
    /// loads into the editor, takes the fan snapshot on save, and applies.
    /// </summary>
    [Fact]
    public void AnMVoltProfileAlone_CountsAsTuning()
    {
        Assert.False(new CustomPreset().HasTuningChanges);
        Assert.True(new CustomPreset { MVoltProfileId = "C3A34CE4-506B-4E62-AA25-1DBBB52997DD" }.HasTuningChanges);
    }
}
