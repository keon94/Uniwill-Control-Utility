using UCU.Storage;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>The config store, and the app settings and the user.config import kept in it.</summary>
public sealed class ConfigStoreTests
{
    private static SqliteConfigStore NewStore() =>
        new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));

    [Fact]
    public void Writes_LandPerKey_AndNullRemoves()
    {
        SqliteConfigStore store = NewStore();
        store.Write("s", new Dictionary<string, string?> { ["a"] = "1", ["b"] = "2" });
        store.Write("s", new Dictionary<string, string?> { ["a"] = null, ["c"] = "3" });
        store.Write("other", new Dictionary<string, string?> { ["a"] = "x" });

        Assert.Equal(new Dictionary<string, string> { ["b"] = "2", ["c"] = "3" }, store.Read("s"));
    }

    [Fact]
    public async Task Updates_FromManyThreads_LoseNone()
    {
        SqliteConfigStore store = NewStore();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 25; i++)
                store.Update("s", "n", value => ((value is null ? 0 : int.Parse(value)) + 1).ToString());
        })));

        Assert.Equal("200", store.Read("s")["n"]);
    }

    [Fact]
    public void TwoHoldersOfTheSettings_SavingDifferentOnes_KeepBoth()
    {
        // Each instance loaded everything; each saves only what it changed.
        var first = new Settings();
        var second = new Settings();
        bool startOnBoot = !first.StartOnBoot;
        first.StartOnBoot = startOnBoot;
        second.Language = "de-DE";
        first.Save();
        second.Save();

        var fresh = new Settings();
        Assert.Equal((startOnBoot, "de-DE"), (fresh.StartOnBoot, fresh.Language));
    }

    [Fact]
    public void UserConfigValues_AreReadAsStored()
    {
        string file = Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.config");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration><userSettings><Uniwill_Control_Utility.Properties.Settings>
              <setting name="StartOnBoot" serializeAs="String"><value>True</value></setting>
              <setting name="Language" serializeAs="String"><value /></setting>
            </Uniwill_Control_Utility.Properties.Settings></userSettings></configuration>
            """);

        Assert.Equal(new Dictionary<string, string> { ["StartOnBoot"] = "True", ["Language"] = "" }, UserConfigImport.Values(file));
    }

    [Fact]
    public void Import_LeavesAStoreThatHasSettingsAlone()
    {
        SqliteConfigStore store = NewStore();
        store.Write(StoreSettingsProvider.Section, new Dictionary<string, string?> { ["StartOnBoot"] = "False" });

        Assert.Null(UserConfigImport.Run(store, new[] { "StartOnBoot" }));
        Assert.Equal("False", store.Read(StoreSettingsProvider.Section)["StartOnBoot"]);
    }
}
