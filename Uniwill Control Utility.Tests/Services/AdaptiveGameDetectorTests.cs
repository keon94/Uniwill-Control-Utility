using System;
using System.Collections.Generic;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;
using Game = Uniwill_Control_Utility.Scripts.Game_Manager.GameLauncherItem;
using Running = Uniwill_Control_Utility.Services.AdaptiveGameDetector.RunningProcess;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// Adaptive Mode's choice of running game, unchanged by the move from a timer scan to
/// window events: a process match wins in list order, window titles count only when no
/// process matched (the longest game name wins), and an app added with Browse matches by
/// its .exe or folder alone.
/// </summary>
public sealed class AdaptiveGameDetectorTests
{
    private static readonly Func<Game, bool> Everyone = _ => true;

    private static readonly Game Doom = new() { gameName = "Doom Eternal", path = @"D:\Steam\steamapps\common\DOOMEternal", exe = "DOOMEternalx64vk" };
    private static readonly Game Hades = new() { gameName = "Hades", path = @"D:\Epic\Hades", exe = "Hades" };
    private static readonly Game Bench = new() { gameName = "Bench", appType = AdaptiveCustomApps.AppType, path = @"C:\Tools\bench.exe", exe = "bench" };

    [Fact]
    public void SeveralRunningGames_TheFirstInListOrderWins()
    {
        var processes = new List<Running>
        {
            new(@"D:\Epic\Hades\x64\Hades.exe", "Hades"),
            new(@"D:\Steam\steamapps\common\DOOMEternal\DOOMEternalx64vk.exe", "DOOMEternalx64vk"),
        };

        Assert.Equal("Doom Eternal", AdaptiveGameDetector.ByProcess(new[] { Doom, Hades }, Everyone, processes));
        Assert.Equal("Hades", AdaptiveGameDetector.ByProcess(new[] { Hades, Doom }, Everyone, processes));
    }

    [Fact]
    public void AGameExcludedFromSwitching_IsPassedOver()
    {
        var processes = new List<Running> { new(@"D:\Epic\Hades\Hades.exe", "Hades"), new(null, "DOOMEternalx64vk") };

        Assert.Equal("Hades", AdaptiveGameDetector.ByProcess(new[] { Doom, Hades }, game => game != Doom, processes));
    }

    [Fact]
    public void WindowTitles_TheLongestMatchingNameWins()
    {
        var titles = new List<string> { "Hades", "DOOM Eternal - Hades mod" };

        Assert.Equal("Doom Eternal", AdaptiveGameDetector.ByTitle(new[] { Hades, Doom }, Everyone, titles));
    }

    [Fact]
    public void AnAddedApp_MatchesByItsExeOnly_NeverByTitle()
    {
        Assert.True(AdaptiveGameDetector.MatchesProcess(Bench, new Running(@"C:\Tools\bench.exe", "bench")));
        Assert.False(AdaptiveGameDetector.MatchesProcess(Bench, new Running(@"C:\Other\bench.exe", "bench")));
        Assert.Null(AdaptiveGameDetector.ByTitle(new[] { Bench }, Everyone, new List<string> { "Bench results" }));
    }

    [Fact]
    public void AWindowCounts_WhenItsProcessOrItsTitleBelongsToAGame()
    {
        var games = new[] { Doom, Hades };

        Assert.True(AdaptiveGameDetector.IsGameWindow(games, Window("Launcher", "UnrealWindow", @"D:\Epic\Hades\Hades.exe")));
        Assert.True(AdaptiveGameDetector.IsGameWindow(games, Window("Hades", "SDL_app", @"C:\Other\game.exe")));
        Assert.False(AdaptiveGameDetector.IsGameWindow(games, Window("Hades wiki - Chrome", "Chrome_WidgetWin_1", @"C:\Chrome\chrome.exe")));
        Assert.False(AdaptiveGameDetector.IsGameWindow(games, Window("Notes", "Notepad", @"C:\Windows\notepad.exe")));
    }

    private static WindowFacts Window(string title, string className, string imagePath) =>
        new(IntPtr.Zero, title, className, imagePath, System.IO.Path.GetFileNameWithoutExtension(imagePath));
}
