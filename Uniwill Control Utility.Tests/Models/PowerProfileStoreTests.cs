using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Tests.Models;

public sealed class PowerProfileStoreTests
{
    private static CustomPreset[] Slots(params CustomPreset?[] saved) =>
        Enumerable.Range(0, CustomPreset.MaxSlots)
            .Select(i => i < saved.Length && saved[i] is { } preset ? preset : new CustomPreset())
            .ToArray();

    private static CustomPreset Tuned(double sustained) => new() { CpuSustained = sustained, GpuCoreOffset = 275 };

    [Fact]
    public void Migration_MakesOneGamingProfilePerSavedSlot_WithBothVariantsSet()
    {
        var profiles = LegacyCustomPresetMigration.FromSlots(Slots(Tuned(145)), Slots(null, Tuned(125)));

        Assert.Equal(new[] { "Custom 1", "Custom 2 Boost" }, profiles.Select(p => p.Name));
        Assert.All(profiles, p => Assert.Equal(PresetCategory.Gaming, p.Category));
        Assert.Equal(145, profiles[0].Water.CpuSustained);
        Assert.NotSame(profiles[0].Air, profiles[0].Water);
        Assert.Equal(new[] { "Custom 2 (Boost)" }, profiles[1].LegacyKeys);
    }

    [Fact]
    public void Migration_MergesSlotsWithIdenticalSettings()
    {
        var profiles = LegacyCustomPresetMigration.FromSlots(Slots(), Slots(Tuned(125), Tuned(125), Tuned(125)));

        var profile = Assert.Single(profiles);
        Assert.Equal(new[] { "Custom 1 (Boost)", "Custom 2 (Boost)", "Custom 3 (Boost)" }, profile.LegacyKeys);
    }

    [Fact]
    public void LoadFrom_MigratesOnceThenReadsTheFile()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("ucu-profiles").FullName, "power_profiles.json");
        int migrations = 0;
        List<PowerProfile> Migrate()
        {
            migrations++;
            return LegacyCustomPresetMigration.FromSlots(Slots(Tuned(145)), Slots());
        }

        var first = PowerProfileStore.LoadFrom(path, Migrate);
        var second = PowerProfileStore.LoadFrom(path, Migrate);

        Assert.Equal(1, migrations);
        Assert.Equal(first.Single().Id, second.Single().Id);
        Assert.Equal(145, second.Single().Air.CpuSustained);
    }

    [Fact]
    public void TheFile_NamesTheCategory_AndStillReadsTheNumberAnEarlierBuildWrote()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("ucu-profiles").FullName, "power_profiles.json");
        PowerProfileStore.SaveTo(path, new[] { new PowerProfile { Category = PresetCategory.Turbo, Name = "Max" } });
        Assert.Contains("\"Category\": \"Turbo\"", File.ReadAllText(path));

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Turbo\"", "2"));

        Assert.Equal(PresetCategory.Turbo, PowerProfileStore.LoadFrom(path, () => new()).Single().Category);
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
