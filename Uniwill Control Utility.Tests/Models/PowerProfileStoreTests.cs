using UCU.Storage;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Models;

public sealed class PowerProfileStoreTests
{
    private static SqliteConfigStore NewStore() =>
        new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));

    [Fact]
    public void Profiles_KeepTheirOrder_AndASaveDropsTheOnesLeftOut()
    {
        SqliteConfigStore store = NewStore();
        var max = new PowerProfile { Category = PresetCategory.Turbo, Name = "Max", Air = { CpuSustained = 145 } };
        var quiet = new PowerProfile { Category = PresetCategory.Office, Name = "Quiet" };
        var gone = new PowerProfile { Category = PresetCategory.Gaming, Name = "Gone" };

        PowerProfileStore.Save(store, new[] { quiet, gone, max });
        PowerProfileStore.Save(store, new[] { quiet, max });

        List<PowerProfile> read = PowerProfileStore.Load(store);
        Assert.Equal(new[] { "Quiet", "Max" }, read.Select(p => p.Name));
        Assert.Equal((max.Id, 145.0), (read[1].Id, read[1].Air.CpuSustained));
        Assert.Contains("\"Category\":\"Turbo\"", store.Read(PowerProfileStore.Section)[max.Id.ToString("D")]);
    }

    [Fact]
    public void TheOldFiles_MoveIn_OnlyWhileTheirSectionIsEmpty()
    {
        string roaming = Directory.CreateTempSubdirectory("ucu-roaming").FullName;
        string local = Directory.CreateTempSubdirectory("ucu-local").FullName;
        File.WriteAllText(Path.Combine(roaming, "adaptivePresets.json"), """{ "Doom": { "TuningEnabled": true } }""");
        File.WriteAllText(Path.Combine(roaming, "adaptive_removed_games.json"), """["Quake", "QUAKE"]""");
        File.WriteAllText(Path.Combine(roaming, "adaptive_custom_apps.json"), """[{ "Name": "Bench", "Path": "C:\\Bench\\bench.exe", "IsFolder": false }]""");
        File.WriteAllText(Path.Combine(local, "power_profiles.json"), System.Text.Json.JsonSerializer.Serialize(new[] { new PowerProfile { Name = "Max" } }));
        SqliteConfigStore store = NewStore();

        Assert.Equal(4, JsonFileImport.Run(store, roaming, local).Count);
        File.WriteAllText(Path.Combine(roaming, "adaptivePresets.json"), """{ "Hades": {} }""");
        Assert.Empty(JsonFileImport.Run(store, roaming, local));

        Assert.True(new AdaptivePresetManager(store).GetPreset("Doom")!.GpuTuningEnabled);
        Assert.Equal("Max", PowerProfileStore.Load(store).Single().Name);
        Assert.Single(store.Read(AdaptiveRemovedGames.Section));
        Assert.Contains("bench.exe", store.Read(AdaptiveCustomApps.Section)["Bench"]);
    }
    [Theory]
    [InlineData("Gaming", true)]
    [InlineData("turbo", true)]
    [InlineData("1", false)]
    [InlineData("Custom 1", false)]
    public void DefaultKeys_AreTheCategoryNames(string key, bool isDefault) =>
        Assert.Equal(isDefault, PowerProfileKey.TryParseDefault(key, out _));

    [Fact]
    public void Catalog_ResolvesDefaultsProfilesAndLegacyKeys()
    {
        var profile = new PowerProfile { Category = PresetCategory.Turbo, Name = "Max", LegacyKeys = { "Custom 1 (Boost)" } };
        var catalog = new PowerProfileCatalog(new[] { profile });

        Assert.Equal("Gaming (Default)", catalog.Resolve("Gaming")!.DisplayName);
        Assert.Equal("Turbo (Max)", catalog.Resolve(profile.Key)!.DisplayName);
        Assert.Same(profile, catalog.Resolve("custom 1 (boost)")!.Profile);
        Assert.Null(catalog.Resolve(PowerProfileKey.ForProfile(Guid.NewGuid())));
        Assert.Equal(new[] { "Turbo (Default)", "Turbo (Max)" }, catalog.In(PresetCategory.Turbo).Select(s => s.DisplayName));
    }

    [Fact]
    public void ProfileKeys_RoundTrip()
    {
        var id = Guid.NewGuid();

        Assert.True(PowerProfileKey.TryParseProfile(PowerProfileKey.ForProfile(id), out var parsed));
        Assert.Equal(id, parsed);
    }
}
