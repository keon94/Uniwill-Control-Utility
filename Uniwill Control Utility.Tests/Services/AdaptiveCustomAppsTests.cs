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
    public void AFolderMatchesAnyExeBelowItAndNothingBesideIt()
    {
        var folder = new Game_Manager.GameLauncherItem { appType = AdaptiveCustomApps.FolderType, path = @"D:\Games\Emu" };

        Assert.True(AdaptiveCustomApps.Matches(folder, @"D:\Games\Emu\emu.exe", "emu"));
        Assert.True(AdaptiveCustomApps.Matches(folder, @"d:\games\emu\bin\x64\Helper.exe", "Helper"));
        Assert.False(AdaptiveCustomApps.Matches(folder, @"D:\Games\EmuTools\emu.exe", "emu"));
        Assert.False(AdaptiveCustomApps.Matches(folder, null, "emu"));
        Assert.Equal("Emu", AdaptiveCustomApps.NameFor(folder.path, null, new string[0]));
    }

    [Fact]
    public void AnExeMatchesItsOwnPathOrItsNameWhenThePathIsHidden()
    {
        var exe = new Game_Manager.GameLauncherItem { appType = AdaptiveCustomApps.AppType, path = @"C:\Bench\bench.exe", exe = "bench" };

        Assert.True(AdaptiveCustomApps.Matches(exe, @"C:\Bench\bench.exe", "bench"));
        Assert.False(AdaptiveCustomApps.Matches(exe, @"C:\Other\bench.exe", "bench"));
        Assert.True(AdaptiveCustomApps.Matches(exe, null, "bench"));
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

    [Fact]
    public void ARemovedNameHidesTheScannedGame_ButNotAnAppAddedUnderIt()
    {
        var removed = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "Doom" };

        Assert.True(AdaptiveRemovedGames.IsRemoved(new() { gameName = "DOOM", appType = "Steam" }, removed));
        Assert.False(AdaptiveRemovedGames.IsRemoved(new() { gameName = "Doom", appType = AdaptiveCustomApps.AppType }, removed));
        Assert.False(AdaptiveRemovedGames.IsRemoved(new() { gameName = "Hades", appType = "Steam" }, removed));
    }

    [Fact]
    public void TheOneAddDialog_TakesAnExe_OrTheFolderItWasOpenOn()
    {
        string folder = System.IO.Directory.CreateTempSubdirectory("ucu-add-").FullName;
        try
        {
            string exe = System.IO.Path.Combine(folder, "game.exe");
            string text = System.IO.Path.Combine(folder, "readme.txt");
            System.IO.File.WriteAllText(exe, "");
            System.IO.File.WriteAllText(text, "");

            Assert.Equal((exe, false), AdaptiveCustomApps.Picked(exe));
            Assert.Equal((folder, true), AdaptiveCustomApps.Picked(System.IO.Path.Combine(folder, "Use this folder")));
            Assert.Equal((folder, true), AdaptiveCustomApps.Picked(folder));
            Assert.Null(AdaptiveCustomApps.Picked(text));
            Assert.Null(AdaptiveCustomApps.Picked(System.IO.Path.Combine(folder, "missing", "x.exe")));
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }
}
