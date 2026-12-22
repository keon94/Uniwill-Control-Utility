using UCU.Storage;
using Uniwill_Control_Utility.Models;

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

    [Theory]
    [InlineData("Gaming", true)]
    [InlineData("turbo", true)]
    [InlineData("1", false)]
    [InlineData("Custom 1", false)]
    public void DefaultKeys_AreTheCategoryNames(string key, bool isDefault) =>
        Assert.Equal(isDefault, PowerProfileKey.TryParseDefault(key, out _));

    [Fact]
    public void Catalog_ResolvesDefaultsAndProfiles()
    {
        var profile = new PowerProfile { Category = PresetCategory.Turbo, Name = "Max" };
        var catalog = new PowerProfileCatalog(new[] { profile });

        Assert.Equal("Gaming (Default)", catalog.Resolve("Gaming")!.DisplayName);
        Assert.Equal("Turbo (Max)", catalog.Resolve(profile.Key)!.DisplayName);
        Assert.Null(catalog.Resolve("Custom 1 (Boost)"));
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
