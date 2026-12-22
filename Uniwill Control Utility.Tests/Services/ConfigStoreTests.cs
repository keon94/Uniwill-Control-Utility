using UCU.Storage;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>The config store, and the app settings kept in it.</summary>
public sealed class ConfigStoreTests
{
    private static SqliteConfigStore NewStore() =>
        new(Path.Combine(Path.GetTempPath(), "ucu-tests", $"{Guid.NewGuid():N}.db"));

    /// <summary>A document in a throwaway store of its own.</summary>
    internal static ConfigDocument NewDocument(string name) => new(NewStore(), name);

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
    public void TheOldFiles_MoveIn_OnlyWhileTheirDocumentIsAbsent()
    {
        string roaming = Directory.CreateTempSubdirectory("ucu-roaming").FullName;
        string local = Directory.CreateTempSubdirectory("ucu-local").FullName;
        File.WriteAllText(Path.Combine(roaming, "watercooler_settings.json"), """{ "pumpVoltage": 7 }""");
        File.WriteAllText(Path.Combine(local, "overlay.json"), """{ "Enabled": true }""");
        SqliteConfigStore store = NewStore();

        Assert.Equal(2, JsonFileImport.Run(store, roaming, local).Count);
        File.WriteAllText(Path.Combine(local, "overlay.json"), "{}");
        Assert.Empty(JsonFileImport.Run(store, roaming, local));

        Assert.Equal("""{ "pumpVoltage": 7 }""", new ConfigDocument(store, "hydro-ui").Read());
        Assert.Equal("""{ "Enabled": true }""", new ConfigDocument(store, "overlay").Read());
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
}
