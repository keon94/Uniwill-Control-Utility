using System;
using System.IO;
using UCU.Platform.Devices;
using UCU.Storage;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>A lighting page holds one of its profiles; presets put theirs on it for as long as they run.</summary>
public sealed class LightingProfilesTests
{
    private readonly SqliteConfigStore _store = new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));
    private readonly LightingProfiles<LightBarLighting> _profiles;
    private LightingProfile<LightBarLighting> _page = new("Default", new LightBarLighting { Speed = 1 });

    public LightingProfilesTests() =>
        _profiles = new(new(() => _page, page => _page = page, () => { }), name => new ConfigDocument(_store, name), "light-bar-profiles");

    private void Edit(int speed)
    {
        _page = _page with { Look = new LightBarLighting { Speed = speed } };
        _profiles.KeepPage();
    }

    [Fact]
    public void AnEdit_GoesIntoTheSelectedProfileOnly()
    {
        Assert.Equal(new[] { "Default" }, _profiles.Names); // before anything was stored

        _profiles.Add("Night");
        Edit(speed: 9);

        Assert.Equal(("Night", 1, 9), (_profiles.Selected, _profiles.Find("Default")!.Look.Speed, _profiles.Find("Night")!.Look.Speed));
        _profiles.Select("Default");
        Assert.Equal(1, _page.Look.Speed);
    }

    [Fact]
    public void APresetsProfile_RunsUntilAPresetNamesNone()
    {
        _profiles.Add("Night");
        Edit(speed: 9);
        _profiles.Add("Game");
        _profiles.Select("Default");

        _profiles.SelectForPreset("Night");
        _profiles.SelectForPreset("Game");
        Assert.Equal(("Game", "Default"), (_profiles.Selected, _profiles.BeforePreset));

        _profiles.SelectForPreset("Deleted since");
        Assert.Equal(("Default", 1, null), (_profiles.Selected, _page.Look.Speed, _profiles.BeforePreset));
    }

    [Fact]
    public void RenamedOrDeleted_TheUsersOwnProfile_StillComesBackAfterAPreset()
    {
        _profiles.Add("Night");
        _profiles.Select("Default");
        _profiles.SelectForPreset("Night");

        _profiles.Rename("Default", "Mine");
        _profiles.Rename("Night", "Late");
        Assert.Equal(("Late", "Mine"), (_profiles.Selected, _profiles.BeforePreset));

        _profiles.Remove("Mine");
        _profiles.SelectForPreset(null);
        Assert.Equal("Late", _profiles.Selected);

        _profiles.Remove("Late"); // the last one stays
        Assert.Equal(new[] { "Late" }, _profiles.Names);
    }

    [Fact]
    public void AKeyboardProfile_HoldsTheLook_NotThePagesOwnSettings()
    {
        var page = new KeyboardSettings { IdleTimerEnabled = true, IdleTimerMinutes = 30, BetterRgbFps = 60, EffectMode = KeyboardEffect.Static };
        KeyboardLook look = new KeyboardSettings { IdleTimerMinutes = 5, BetterRgbFps = 15, EffectMode = KeyboardEffect.Wave, PowerOn = false }.CopyLook();

        KeyboardSettings shown = page.With(new("Night", look));

        Assert.True(shown is { Profile: "Night", EffectMode: KeyboardEffect.Wave, PowerOn: false, IdleTimerEnabled: true, IdleTimerMinutes: 30, BetterRgbFps: 60 });
        Assert.DoesNotMatch("IdleTimer|Fps", Newtonsoft.Json.JsonConvert.SerializeObject(look));
    }
}
