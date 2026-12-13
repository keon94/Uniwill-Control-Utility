using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class PowerStateSettingsTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("None", false)]
    [InlineData("Gaming", true)]
    public void HasPreset_OnlyForANamedPreset(string preset, bool expected) =>
        Assert.Equal(expected, new PowerStateSettings(preset, 0, 0).HasPreset);
}
