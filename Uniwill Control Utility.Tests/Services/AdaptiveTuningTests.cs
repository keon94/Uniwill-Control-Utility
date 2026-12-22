using System;
using System.IO;
using UCU.Storage;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// A game's CPU and GPU tuning is two Presets-style halves, each part switched on its own. Games in the file older
/// builds kept are read in the current shapes, and a game's row holds only those.
/// </summary>
public sealed class AdaptiveTuningTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ucu-adaptive-{Guid.NewGuid():N}.json");
    private readonly SqliteConfigStore _store = new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));

    public void Dispose() => File.Delete(_file);

    private AdaptivePreset FromOldFile(string json, string game)
    {
        File.WriteAllText(_file, json);
        return LegacyAdaptiveFile.Load(_file)[game];
    }

    private Newtonsoft.Json.Linq.JObject SavedRow(string game, AdaptivePreset preset)
    {
        new AdaptivePresetManager(_store).SavePreset(game, preset);
        return Newtonsoft.Json.Linq.JObject.Parse(_store.Read(AdaptivePresetManager.Section)[game]);
    }

    [Fact]
    public void AGameSavedWithTheOldFields_MovesIntoBothHalves()
    {
        AdaptivePreset game = FromOldFile("""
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
            """, "Doom");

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
    }

    [Fact]
    public void AGameSavedWithOneCpuGpuSwitch_LoadsWithBothParts_AndTheOldSwitchIsNotStored()
    {
        AdaptivePreset game = FromOldFile("""{ "Doom": { "TuningEnabled": true } }""", "Doom");

        Assert.Equal((true, true), (game.CpuTuningEnabled, game.GpuTuningEnabled));
        Assert.False(game.PresetEnabled);
        Assert.Null(SavedRow("Doom", game)["TuningEnabled"]);
    }

    [Fact]
    public void AGamesRow_IsItsOwn_AndDeletingOneLeavesTheOthers()
    {
        var manager = new AdaptivePresetManager(_store);
        manager.SavePreset("Hades", new AdaptivePreset { PresetEnabled = true, PresetKey = "Turbo" });
        manager.SavePreset("Doom", new AdaptivePreset());
        manager.DeletePreset("Doom");

        var fresh = new AdaptivePresetManager(_store);
        Assert.Equal(new[] { "Hades" }, fresh.GetPresetNames());
        AdaptivePreset read = fresh.GetPreset("Hades")!;
        Assert.Equal((true, "Turbo"), (read.PresetEnabled, read.PresetKey));
        Assert.NotSame(read, fresh.GetPreset("Hades"));
    }

    [Fact]
    public void AGameSavedBeforeBasePresets_RunsCurrentPreset_AndItsWindowTurnsFrequencyOn()
    {
        AdaptivePreset game = FromOldFile("""
            {
              "Doom": { "PresetEnabled": false, "PresetKey": "Turbo", "TuningEnabled": true,
                        "TuningAir": { "CpuSustained": 90, "CpuMaxFrequencyMhz": 4200 } }
            }
            """, "Doom");

        Assert.Null(game.PresetKey);
        Assert.Equal((true, 4200), (game.FrequencyEnabled, game.TuningAir.CpuMaxFrequencyMhz));
        Assert.Equal(90, game.TuningAir.CpuSustained);
    }

    [Fact]
    public void AGamesOwnWindow_GoesIntoBothHalves_AsTheirFrequencyPart_AndIsNotStored()
    {
        AdaptivePreset game = FromOldFile("""{ "Games": { "FrequencyEnabled": true, "CpuMinFrequencyMhz": 5450, "CpuKeepCoresAwake": true } }""", "Games");

        foreach (CustomPreset half in new[] { game.TuningAir, game.TuningWater })
        {
            Assert.Equal((5450, 0), (half.CpuMinFrequencyMhz, half.CpuMaxFrequencyMhz));
            Assert.Equal(TuningParts.Frequency, half.ChangedParts);
        }

        var saved = SavedRow("Games", game);
        Assert.Null(saved["CpuMinFrequencyMhz"]);
        Assert.Equal(5450, (int)saved["TuningWater"]!["CpuMinFrequencyMhz"]!);
    }

    [Fact]
    public void AGamesOwnCurves_GoIntoTheHalves_AsAPresetNamesThem_AndAreNotStored()
    {
        File.WriteAllText(_file, """
            {
              "Doom": { "EcFanEnabled": true, "EcFanUnifiedMode": true, "EcFanPreset": "Performance", "WcCoolingCurve": "Night" },
              "Hades": { "EcFanEnabled": true, "EcFanPreset": "Custom", "EcFanCpuPreset": "Custom", "EcFanCustomDuties": [1,2,3] },
              "Quake": { "EcFanEnabled": false, "EcFanUnifiedMode": true, "EcFanPreset": "Silent", "TuningAir": { "FanCurveProfile": "Mine" } }
            }
            """);
        var games = LegacyAdaptiveFile.Load(_file);

        AdaptivePreset doom = games["Doom"];
        Assert.Equal(("Performance", "Performance", "Night"), (doom.TuningAir.FanCurveProfile, doom.TuningWater.FanCurveProfile, doom.TuningWater.CoolingCurveProfile));
        Assert.Null(doom.TuningAir.CoolingCurveProfile);

        // A game's own Custom curve has no name to keep; a card that was off moves nothing.
        Assert.Null(games["Hades"].TuningWater.FanCurveProfile);
        Assert.Equal(("Mine", null), (games["Quake"].TuningAir.FanCurveProfile, games["Quake"].TuningWater.FanCurveProfile));

        var saved = SavedRow("Doom", doom);
        Assert.Null(saved["EcFanPreset"]);
        Assert.Null(saved["WcCoolingCurve"]);
        Assert.Equal("Night", (string)saved["TuningWater"]!["CoolingCurveProfile"]!);
    }

    [Fact]
    public void AGamesLighting_IsTheShapeAPresetHolds_StoredInTheSameFields()
    {
        var game = new AdaptivePreset
        {
            Keyboard = new KeyboardLighting { EffectMode = "Wave", EffectSpeed = 3, ColorR = 9, BetterRgb = new AdaptiveBetterRgbSettings { Enabled = true, Mode = "Flame" } },
            LightBar = new LightBarLighting { Power = false, Effect = 4, Speed = 9 },
        };

        var saved = SavedRow("Doom", game);
        Assert.Equal(("Wave", 9, 9), ((string)saved["KbEffectMode"]!, (int)saved["KbColorR"]!, (int)saved["LbSpeed"]!));
        Assert.Null(saved["Keyboard"]);
        Assert.Null(saved["LightBar"]);

        AdaptivePreset loaded = new AdaptivePresetManager(_store).GetPreset("Doom")!;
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
        var games = LegacyAdaptiveFile.Load(_file);

        AdaptivePreset untouched = games["Doom"];
        Assert.False(untouched.WcEnabled || untouched.Bs2ProEnabled || untouched.EcFanEnabled);
        Assert.True(games["Hades"].WcEnabled);
    }

    [Fact]
    public void TheHalves_SurviveASave_WithoutTheirComputedProperties()
    {
        var saved = SavedRow("Hades", new AdaptivePreset
        {
            CpuTuningEnabled = true,
            TuningAir = new CustomPreset { CpuSustained = 65, CpuCoMode = CpuCoMode.PerCore, CpuCoPerCore = new[] { -10, -15 } },
            TuningWater = new CustomPreset { GpuTgp = 175, GpuTunerProfileId = "max" },
        });

        AdaptivePreset game = new AdaptivePresetManager(_store).GetPreset("Hades")!;

        Assert.Equal(65, game.TuningAir.CpuSustained);
        Assert.Equal(new[] { -10, -15 }, game.TuningAir.CpuCoPerCore);
        Assert.Equal("max", game.TuningFor(CoolingVariant.Water).GpuTunerProfileId);
        Assert.DoesNotContain("HasChanges", saved.ToString(), StringComparison.Ordinal);
    }
}
