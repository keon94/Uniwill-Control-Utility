using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// Apps added with Browse share the game list with scanned games, and presets are keyed by
/// name: these pin that every added app gets a name of its own and wins over a scanned one.
/// </summary>
public sealed class AdaptiveCustomAppsTests
{
    [Fact]
    public void AnAddedAppIsNamedByItsDescriptionThenItsFile()
    {
        Assert.Equal("Cinebench", AdaptiveCustomApps.NameFor(@"C:\Bench\Cinebench.exe", "Cinebench", new string[0]));
        Assert.Equal("Tool", AdaptiveCustomApps.NameFor(@"C:\Tools\Tool.exe", " ", new string[0]));
    }

    [Fact]
    public void ATakenNameIsQualifiedByTheFileThenNumbered()
    {
        var taken = new[] { "Game", "Game (game)" };

        Assert.Equal("Game (game) 2", AdaptiveCustomApps.NameFor(@"D:\Other\game.exe", "Game", taken));
        Assert.Equal("game (launcher)", AdaptiveCustomApps.NameFor(@"D:\launcher.exe", "game", new[] { "GAME" }));
    }

    [Fact]
    public void AnAddedAppReplacesAScannedGameOfTheSameName()
    {
        var scanned = new List<Game_Manager.GameLauncherItem>
        {
            new() { gameName = "Doom Eternal", appType = "Steam" },
            new() { gameName = "Cinebench", appType = "Microsoft Store" },
        };
        var added = new List<Game_Manager.GameLauncherItem>
        {
            new() { gameName = "cinebench", appType = AdaptiveCustomApps.AppType },
        };

        List<Game_Manager.GameLauncherItem> merged = Game_Manager.WithCustomApps(scanned, added);

        Assert.Equal(new[] { "Doom Eternal", "cinebench" }, merged.Select(g => g.gameName));
        Assert.True(AdaptiveCustomApps.IsCustom(merged[1]));
    }
}
