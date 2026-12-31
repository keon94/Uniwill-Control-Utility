using System.Text.Json;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>Parent Mode: which entries can be a game's parent, and what the game then runs.</summary>
public sealed class AdaptiveParentsTests
{
    private static readonly GameLauncherItem[] Games =
    {
        Folder("Games", @"C:\Games"),
        Folder("Old", @"C:\Games\Old"),
        Folder("GTA San Andreas", @"C:\Games\Old\GTA San Andreas"),
        Folder("Games 2", @"C:\Games 2"),
        new() { gameName = "Launcher", appType = AdaptiveCustomApps.AppType, path = @"c:\games\old\launcher.exe" },
        new() { gameName = "Scanned", appType = "Epic Games", path = "C:/Games/Scanned/" },
        new() { gameName = "Nowhere", appType = "Steam" },
    };

    private readonly Dictionary<string, AdaptivePreset> _saved = new();

    private static GameLauncherItem Folder(string name, string path) =>
        new() { gameName = name, appType = AdaptiveCustomApps.FolderType, path = path };

    private AdaptivePreset Run(string game) => AdaptiveParents.SettingsOf(game, Games, _saved.GetValueOrDefault);

    [Theory]
    [InlineData("GTA San Andreas", "Old", "Games")]
    [InlineData("Launcher", "Old", "Games")]
    [InlineData("Scanned", "Games")]
    [InlineData("Games")]
    [InlineData("Games 2")]
    [InlineData("Nowhere")]
    [InlineData("Not listed")]
    public void Parents_AreTheEntriesWhoseFolderHoldsTheGame_NearestFirst(string game, params string[] parents) =>
        Assert.Equal(parents, AdaptiveParents.Of(game, Games));

    [Fact]
    public void AGame_RunsItsOwnSections_ThenItsParents_UpToTheOutermostPreset()
    {
        _saved["Games"] = new AdaptivePreset
        {
            PresetKey = "Turbo", FrequencyEnabled = true, KbEnabled = true, KbProfile = "Wave", LbProfile = "Night",
            TuningAir = new CustomPreset { CpuMinFrequencyMhz = 2000 },
        };
        _saved["Old"] = new AdaptivePreset { ParentMode = "Games", OverlayEnabled = true, Overlay = new GameOverlay { Show = false } };
        _saved["GTA San Andreas"] = new AdaptivePreset
        {
            ParentMode = "Old", CpuTuningEnabled = true, KbEnabled = true, KbProfile = "Default",
            TuningAir = new CustomPreset { CpuSustained = 60, CpuMinFrequencyMhz = 3000 },
        };

        AdaptivePreset run = Run("GTA San Andreas");

        Assert.Equal("Turbo", run.PresetKey);
        Assert.Equal((60, 2000), (run.TuningAir.CpuSustained, run.TuningAir.CpuMinFrequencyMhz));
        Assert.Equal(TuningParts.Cpu | TuningParts.Frequency, run.TuningOn);
        Assert.True(run is { OverlayEnabled: true, Overlay.Show: false, KbEnabled: true, KbProfile: "Default", LbEnabled: false });
    }

    [Fact]
    public void AnUneditedPart_IsTheParents_AndAPartTheParentHasOffIsNobodys()
    {
        _saved["Games"] = new AdaptivePreset
        {
            CpuTuningEnabled = true,
            TuningWater = new CustomPreset { CpuSustained = 110, GpuTgp = 175 },
        };
        _saved["Old"] = new AdaptivePreset { ParentMode = "Games", CpuTuningEnabled = true, GpuTuningEnabled = true };

        CustomPreset water = Run("Old").TuningWater;

        Assert.Equal(110, water.CpuSustained);
        Assert.Equal(TuningParts.Cpu, water.ChangedParts);
    }

    [Fact]
    public void WithoutItsParent_AGameRunsItsOwnSections_OverTheCurrentPreset()
    {
        _saved["Games"] = new AdaptivePreset { PresetKey = "Turbo", KbEnabled = true };
        _saved["Games 2"] = new AdaptivePreset { ParentMode = "Games", LbEnabled = true }; // moved out of it

        Assert.True(Run("Games 2") is { PresetKey: null, KbEnabled: false, LbEnabled: true });
        Assert.Null(Run("Old").PresetKey); // never saved
    }

    /// <summary>A field added to a section must be inherited with it.</summary>
    [Fact]
    public void EverySetting_IsInherited()
    {
        var parent = new AdaptivePreset();
        Fill(parent);
        Fill(parent.TuningAir);
        Fill(parent.TuningWater);

        AdaptivePreset run = new AdaptivePreset { isAutoSwitch = true }.Over(parent);
        run.ParentMode = parent.ParentMode; // the base, not a section

        Assert.Equal(AdaptivePresetManager.Serialize(parent), AdaptivePresetManager.Serialize(run));
    }

    /// <summary>Puts every plain property off its default.</summary>
    private static void Fill(object settings)
    {
        foreach (var property in settings.GetType().GetProperties().Where(p => p.CanWrite))
        {
            object? value = property.GetValue(settings) switch
            {
                bool => true,
                int => 7,
                byte => (byte)7,
                ushort => (ushort)7,
                double => 7.0,
                null or string when property.PropertyType == typeof(string) => property.Name,
                int[] => new[] { -7 },
                Dictionary<int, int> => new Dictionary<int, int> { [7] = 7 },
                _ when property.PropertyType == typeof(List<int>) => new List<int> { 7 },
                _ => null,
            };
            if (value is not null)
                property.SetValue(settings, value);
        }
    }
}
