using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class PowerStateSettingsTests
{
    private static readonly PowerStateSettings PluggedIn = new("Gaming", GpuPowerSaving: 3, RefreshRateHz: 240);

    [Fact]
    public void UsbC_DefersEachRowToPluggedIn_UntilTheRowIsSet()
    {
        var sameAsAc = new PowerStateSettings(PowerStateSettings.SameAsAcPreset, PowerStateSettings.SameAsAc, PowerStateSettings.SameAsAc);
        Assert.Equal(PluggedIn, PluggedIn.OverriddenBy(sameAsAc));

        var ownRate = sameAsAc with { RefreshRateHz = 60 };
        Assert.Equal(PluggedIn with { RefreshRateHz = 60 }, PluggedIn.OverriddenBy(ownRate));
    }

    [Fact]
    public void UsbC_KeepCurrentPreset_IsItsOwnChoice_NotSameAsPluggedIn()
    {
        PowerStateSettings resolved = PluggedIn.OverriddenBy(new("None", PowerStateSettings.SameAsAc, PowerStateSettings.SameAsAc));

        Assert.Equal("None", resolved.Preset);
        Assert.False(resolved.HasPreset);
    }

    [Fact]
    public void UsbC_PresetDefaultsToOffice_NotThePluggedInPreset()
    {
        object? stored = Uniwill_Control_Utility.Properties.Settings.Default
            .Properties[nameof(Uniwill_Control_Utility.Properties.Settings.usbcPreset)]?.DefaultValue;

        Assert.Equal(PowerStateSettings.UsbCDefaultPreset, stored);
        Assert.Equal("Office", PowerStateSettings.UsbCDefaultPreset);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("None", false)]
    [InlineData("Gaming", true)]
    public void HasPreset_OnlyForANamedPreset(string preset, bool expected) =>
        Assert.Equal(expected, new PowerStateSettings(preset, 0, 0).HasPreset);
}
