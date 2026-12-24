using System;
using UCU.Storage;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// A game's CPU and GPU tuning is two Presets-style halves, each part switched on its own; each game is its own
/// row in the config store.
/// </summary>
public sealed class AdaptiveTuningTests
{
    private readonly SqliteConfigStore _store = new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));

    private Newtonsoft.Json.Linq.JObject SavedRow(string game, AdaptivePreset preset)
    {
        new AdaptivePresetManager(_store).SavePreset(game, preset);
        return Newtonsoft.Json.Linq.JObject.Parse(_store.Read(AdaptivePresetManager.Section)[game]);
    }

    [Fact]
    public void AGamesRow_IsItsOwn_AndDeletingOneLeavesTheOthers()
    {
        var manager = new AdaptivePresetManager(_store);
        manager.SavePreset("Hades", new AdaptivePreset { PresetKey = "Turbo" });
        manager.SavePreset("Doom", new AdaptivePreset());
        manager.DeletePreset("Doom");

        var fresh = new AdaptivePresetManager(_store);
        Assert.Equal(new[] { "Hades" }, fresh.GetPresetNames());
        AdaptivePreset read = fresh.GetPreset("Hades")!;
        Assert.Equal("Turbo", read.PresetKey);
        Assert.NotSame(read, fresh.GetPreset("Hades"));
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
    public void AGamesOverlay_SurvivesASave_AndAsksForRtssOnlyWhileItShows()
    {
        var manager = new AdaptivePresetManager(_store);
        var overlay = new GameOverlay { ShowGpuRow = false, ShowFpsCurrent = false };
        manager.SavePreset("Doom", new AdaptivePreset { OverlayEnabled = false, Overlay = overlay });
        Assert.False(manager.AnyGameShowsOverlay());

        manager.SavePreset("Hades", new AdaptivePreset { OverlayEnabled = true, Overlay = overlay });
        Assert.Equal(overlay, manager.GetPreset("Hades")!.Overlay);
        Assert.True(manager.AnyGameShowsOverlay());

        manager.SavePreset("Hades", new AdaptivePreset { OverlayEnabled = true, Overlay = overlay with { Show = false } });
        Assert.False(manager.AnyGameShowsOverlay());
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
