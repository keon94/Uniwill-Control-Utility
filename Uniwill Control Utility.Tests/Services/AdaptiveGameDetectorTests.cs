using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;
using Game = Uniwill_Control_Utility.Scripts.Game_Manager.GameLauncherItem;
using Running = Uniwill_Control_Utility.Services.AdaptiveGameDetector.RunningProcess;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// Adaptive Mode's choice of running game, unchanged by the move from a timer scan to
/// window events: a process match wins in list order (the most specific of nested entries), window titles count only when no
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
    public void NestedEntries_TheMostSpecificWins_WhateverTheListOrder()
    {
        Game games = new() { gameName = "Games", appType = AdaptiveCustomApps.FolderType, path = @"D:\Games" };
        Game foo = new() { gameName = "Foo", appType = AdaptiveCustomApps.FolderType, path = @"D:\Games\Foo" };
        Game fooExe = new() { gameName = "foo", appType = AdaptiveCustomApps.AppType, path = @"D:\Games\Foo\foo.exe", exe = "foo" };
        var fooRunning = new List<Running> { new(@"D:\Games\Foo\foo.exe", "foo") };
        var barRunning = new List<Running> { new(@"D:\Games\Bar\bar.exe", "bar") };

        Assert.Equal("foo", AdaptiveGameDetector.ByProcess(new[] { games, foo, fooExe }, Everyone, fooRunning));
        Assert.Equal("Foo", AdaptiveGameDetector.ByProcess(new[] { games, foo }, Everyone, fooRunning));
        Assert.Equal("Games", AdaptiveGameDetector.ByProcess(new[] { fooExe, games }, Everyone, barRunning));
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

    [Fact]
    public void AdaptedProcesses_AreTheGamesMatches_ElseTheProcessesShowingItsName()
    {
        var processes = new List<Running>
        {
            new(@"D:\Epic\Hades\Hades.exe", "Hades", 30),
            new(@"D:\Epic\Hades\x64\CrashHandler.exe", "CrashHandler", 12),
            new(@"C:\Chrome\chrome.exe", "chrome", 7),
        };
        var windows = new List<WindowFacts>
        {
            Window("Hades", "SDL_app", @"C:\Other\game.exe", 40),
            Window("Hades wiki - Chrome", "Chrome_WidgetWin_1", @"C:\Chrome\chrome.exe", 7),
        };

        Assert.Equal(new[] { "CrashHandler.exe (12)", "Hades.exe (30)" },
            AdaptiveGameDetector.ProcessesOf(Hades, processes, windows).Select(p => p.ToString()));
        Assert.Equal(new[] { "game.exe (40)" },
            AdaptiveGameDetector.ProcessesOf(Hades, new List<Running>(), windows).Select(p => p.ToString()));
    }

    private static WindowFacts Window(string title, string className, string imagePath, int processId = 0) =>
        new(IntPtr.Zero, title, className, imagePath, System.IO.Path.GetFileNameWithoutExtension(imagePath), processId);
}
