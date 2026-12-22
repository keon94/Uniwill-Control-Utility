using System;
using System.IO;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// A game's CPU and GPU tuning is two Presets-style halves, each part switched on its own. Games saved with the Adaptive
/// page's own CPU and GPU fields move over on load, and the halves survive a save.
/// </summary>
public sealed class AdaptiveTuningTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ucu-adaptive-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void AGameSavedWithTheOldFields_MovesIntoBothHalves()
    {
        File.WriteAllText(_file, """
            {
              "Doom": {
                "CpuEnabled": true, "CpuSustained": 90, "CpuBoost": 110, "CpuTjMax": 90,
                "CpuCoUnified": false, "CpuCoMode": 1, "CpuCoCcd0": -20, "CpuCoCcd1": -10,
                "GpuEnabled": false,
                "GpuNormal": { "Tgp": 140, "DynamicBoost": true, "DbOffset": 15, "CoreClock": 100, "MemClock": 500, "VfCurveOffsets": { "60": 75 } },
                "GpuBoost": { "Tgp": 200 },
                "GpuTunerWaterProfileId": "oc-water",
                "isAutoSwitch": true
              }
            }
            """);

        AdaptivePreset game = new AdaptivePresetManager(_file).GetPreset("Doom")!;

        Assert.Equal((true, false), (game.CpuTuningEnabled, game.GpuTuningEnabled));
        foreach (CustomPreset half in new[] { game.TuningAir, game.TuningWater })
        {
            Assert.Equal(90, half.CpuSustained);
            Assert.Equal(110, half.CpuBoost);
            Assert.Equal(-20, half.CpuCoCcd0);
            Assert.Equal(140, half.GpuTgp);
            Assert.True(half.GpuDynamicBoost);
            Assert.Equal(500, half.GpuMemOffset);
            Assert.Equal(75, half.VfCurveOffsets[60]);
        }
        Assert.Null(game.TuningAir.GpuTunerProfileId);
        Assert.Equal("oc-water", game.TuningWater.GpuTunerProfileId);
        Assert.DoesNotContain("\"CpuEnabled\"", File.ReadAllText(_file), StringComparison.Ordinal);
    }

    [Fact]
    public void AGameSavedWithOneCpuGpuSwitch_LoadsWithBothParts_AndTheOldSwitchIsNotWrittenBack()
    {
        File.WriteAllText(_file, """{ "Doom": { "TuningEnabled": true } }""");
        var manager = new AdaptivePresetManager(_file);

        AdaptivePreset game = manager.GetPreset("Doom")!;
        Assert.Equal((true, true), (game.CpuTuningEnabled, game.GpuTuningEnabled));

        manager.SavePreset("Doom", game);
        Assert.DoesNotContain("\"TuningEnabled\"", File.ReadAllText(_file), StringComparison.Ordinal);
    }

    [Fact]
    public void TheFileBuildsKeptByTheInstallFolder_MovesOnce_AndAFileAlreadyMovedWins()
    {
        string install = Path.Combine(Path.GetTempPath(), $"ucu-install-{Guid.NewGuid():N}", "current");
        Directory.CreateDirectory(install);
        string glued = install + "adaptivePresets.json";
        try
        {
            File.WriteAllText(glued, """{ "Doom": { "WcEnabled": true } }""");

            AdaptivePresetManager.MoveLegacyFile(install, _file);

            Assert.False(File.Exists(glued));
            Assert.True(new AdaptivePresetManager(_file).GetPreset("Doom")!.WcEnabled);

            File.WriteAllText(glued, "{}");
            AdaptivePresetManager.MoveLegacyFile(install, _file);
            Assert.True(File.Exists(glued));
            Assert.NotNull(new AdaptivePresetManager(_file).GetPreset("Doom"));
        }
        finally
        {
            File.Delete(glued);
            Directory.Delete(Path.GetDirectoryName(install)!, recursive: true);
        }
    }

    [Fact]
    public void UsePreset_IsSavedPerGame_AndOffForAGameSavedWithoutIt()
    {
        File.WriteAllText(_file, """{ "Doom": { "TuningEnabled": true } }""");
        var manager = new AdaptivePresetManager(_file);
        manager.SavePreset("Hades", new AdaptivePreset { PresetEnabled = true, PresetKey = "Turbo" });

        AdaptivePreset read = new AdaptivePresetManager(_file).GetPreset("Hades")!;
        Assert.Equal((true, "Turbo"), (read.PresetEnabled, read.PresetKey));
        Assert.False(new AdaptivePresetManager(_file).GetPreset("Doom")!.PresetEnabled);
    }

    [Fact]
    public void AGameSavedBeforeBasePresets_RunsCurrentPreset_AndItsWindowTurnsFrequencyOn()
    {
        File.WriteAllText(_file, """
            {
              "Doom": { "PresetEnabled": false, "PresetKey": "Turbo", "TuningEnabled": true,
                        "TuningAir": { "CpuSustained": 90, "CpuMaxFrequencyMhz": 4200 } }
            }
            """);

        AdaptivePreset game = new AdaptivePresetManager(_file).GetPreset("Doom")!;

        Assert.Null(game.PresetKey);
        Assert.Equal((true, 4200), (game.FrequencyEnabled, game.TuningAir.CpuMaxFrequencyMhz));
        Assert.Equal(90, game.TuningAir.CpuSustained);
    }

    [Fact]
    public void AGamesOwnWindow_GoesIntoBothHalves_AsTheirFrequencyPart_AndIsNotWrittenBack()
    {
        File.WriteAllText(_file, """{ "Games": { "FrequencyEnabled": true, "CpuMinFrequencyMhz": 5450, "CpuKeepCoresAwake": true } }""");
        var manager = new AdaptivePresetManager(_file);
        AdaptivePreset game = manager.GetPreset("Games")!;

        foreach (CustomPreset half in new[] { game.TuningAir, game.TuningWater })
        {
            Assert.Equal((5450, 0, true), (half.CpuMinFrequencyMhz, half.CpuMaxFrequencyMhz, half.CpuKeepCoresAwake));
            Assert.Equal(TuningParts.Frequency, half.ChangedParts);
        }

        manager.SavePreset("Games", game);
        var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(_file))["Games"]!;
        Assert.Null(saved["CpuMinFrequencyMhz"]);
        Assert.Equal(5450, (int)saved["TuningWater"]!["CpuMinFrequencyMhz"]!);
    }

    [Fact]
    public void AGamesOwnCurves_GoIntoTheHalves_AsAPresetNamesThem_AndAreNotWrittenBack()
    {
        File.WriteAllText(_file, """
            {
              "Doom": { "EcFanEnabled": true, "EcFanUnifiedMode": true, "EcFanPreset": "Performance", "WcCoolingCurve": "Night" },
              "Hades": { "EcFanEnabled": true, "EcFanPreset": "Custom", "EcFanCpuPreset": "Custom", "EcFanCustomDuties": [1,2,3] },
              "Quake": { "EcFanEnabled": false, "EcFanUnifiedMode": true, "EcFanPreset": "Silent", "TuningAir": { "FanCurveProfile": "Mine" } }
            }
            """);
        var manager = new AdaptivePresetManager(_file);

        AdaptivePreset doom = manager.GetPreset("Doom")!;
        Assert.Equal(("Performance", "Performance", "Night"), (doom.TuningAir.FanCurveProfile, doom.TuningWater.FanCurveProfile, doom.TuningWater.CoolingCurveProfile));
        Assert.Null(doom.TuningAir.CoolingCurveProfile);

        // A game's own Custom curve has no name to keep; a card that was off moves nothing.
        Assert.Null(manager.GetPreset("Hades")!.TuningWater.FanCurveProfile);
        AdaptivePreset quake = manager.GetPreset("Quake")!;
        Assert.Equal(("Mine", null), (quake.TuningAir.FanCurveProfile, quake.TuningWater.FanCurveProfile));

        manager.SavePreset("Doom", doom);
        var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(_file))["Doom"]!;
        Assert.Null(saved["EcFanPreset"]);
        Assert.Null(saved["WcCoolingCurve"]);
        Assert.Equal("Night", (string)saved["TuningWater"]!["CoolingCurveProfile"]!);
    }

    [Fact]
    public void AGamesLighting_IsTheShapeAPresetHolds_StoredInTheSameFields()
    {
        var manager = new AdaptivePresetManager(_file);
        var game = new AdaptivePreset
        {
            Keyboard = new KeyboardLighting { EffectMode = "Wave", EffectSpeed = 3, ColorR = 9, BetterRgb = new AdaptiveBetterRgbSettings { Enabled = true, Mode = "Flame" } },
            LightBar = new LightBarLighting { Power = false, Effect = 4, Speed = 9 },
        };

        manager.SavePreset("Doom", game);
        var saved = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(_file))["Doom"]!;
        Assert.Equal(("Wave", 9, 9), ((string)saved["KbEffectMode"]!, (int)saved["KbColorR"]!, (int)saved["LbSpeed"]!));
        Assert.Null(saved["Keyboard"]);
        Assert.Null(saved["LightBar"]);

        AdaptivePreset loaded = new AdaptivePresetManager(_file).GetPreset("Doom")!;
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(game.Keyboard), System.Text.Json.JsonSerializer.Serialize(loaded.Keyboard));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(game.LightBar), System.Text.Json.JsonSerializer.Serialize(loaded.LightBar));
        Assert.True(loaded.Keyboard.DrivesLightBar is false && loaded.Keyboard.BetterRgb.Mode == "Flame");
    }

    [Fact]
    public void CardsUcuOnceSwitchedOnForEveryGame_LoadAsOff_UnlessTheUserChangedTheGame()
    {
        const string written = """
            "WcEnabled": true, "WcPumpVoltage": "V7", "WcFanSpeed": "Percent50", "WcRgbMode": "Static", "WcRgbColor": "Red",
            "Bs2ProEnabled": true, "Bs2ProFanMode": "Off",
            "EcFanEnabled": true, "EcFanCpuPreset": "Balanced", "EcFanGpuPreset": "Balanced"
            """;
        File.WriteAllText(_file, $$"""{ "Doom": { {{written}} }, "Hades": { {{written}}, "TuningEnabled": true } }""");
        var manager = new AdaptivePresetManager(_file);

        AdaptivePreset untouched = manager.GetPreset("Doom")!;
        Assert.False(untouched.WcEnabled || untouched.Bs2ProEnabled || untouched.EcFanEnabled);
        Assert.True(manager.GetPreset("Hades")!.WcEnabled);
    }

    [Fact]
    public void TheHalves_SurviveASave_WithoutTheirComputedProperties()
    {
        var manager = new AdaptivePresetManager(_file);
        manager.SavePreset("Hades", new AdaptivePreset
        {
            CpuTuningEnabled = true,
            TuningAir = new CustomPreset { CpuSustained = 65, CpuCoMode = CpuCoMode.PerCore, CpuCoPerCore = new[] { -10, -15 } },
            TuningWater = new CustomPreset { GpuTgp = 175, GpuTunerProfileId = "max" },
        });

        AdaptivePreset game = new AdaptivePresetManager(_file).GetPreset("Hades")!;

        Assert.Equal(65, game.TuningAir.CpuSustained);
        Assert.Equal(new[] { -10, -15 }, game.TuningAir.CpuCoPerCore);
        Assert.Equal("max", game.TuningFor(CoolingVariant.Water).GpuTunerProfileId);
        Assert.DoesNotContain("HasChanges", File.ReadAllText(_file), StringComparison.Ordinal);
    }
}
