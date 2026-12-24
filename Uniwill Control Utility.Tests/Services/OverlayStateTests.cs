using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>A running game's own overlay covers its processes; every other app keeps the user's.</summary>
public sealed class OverlayStateTests
{
    private const int Game = 10;
    private const int Other = 20;

    private static readonly OverlayOptions User = new() { Enabled = true };
    private static readonly GameOverlay FpsOnly = new() { ShowCpuRow = false, ShowGpuRow = false };
    private static readonly HashSet<int> Processes = new() { Game };

    [Fact]
    public void AGamesOwnOverlay_CoversItsProcessesOnly_AndGoesWithIt()
    {
        OverlayState state = new OverlayState { UserShown = true }.WithGame(FpsOnly, Processes);
        Assert.Same(FpsOnly, state.For(Game, User));
        Assert.Same(User, state.For(Other, User));

        Assert.Same(User, state.WithGame(null, new HashSet<int>()).For(Game, User));
    }

    [Fact]
    public void EitherOverlay_ShowsWithoutTheOther()
    {
        OverlayState gameOnly = new OverlayState().WithGame(FpsOnly, Processes);
        Assert.True(gameOnly.AnyShown);
        Assert.Same(FpsOnly, gameOnly.For(Game, User));
        Assert.Null(gameOnly.For(Other, User));

        OverlayState notInGame = new OverlayState { UserShown = true }.WithGame(new GameOverlay { Show = false }, Processes);
        Assert.Null(notInGame.For(Game, User));
        Assert.Same(User, notInGame.For(Other, User));
    }

    [Fact]
    public void TheShortcut_TogglesTheOverlayInFront_UntilTheGamesSettingsChange()
    {
        OverlayState hidden = new OverlayState { UserShown = true }.WithGame(FpsOnly, Processes).Toggle(Game, userEnabled: true);
        Assert.Null(hidden.For(Game, User));
        Assert.Same(User, hidden.For(Other, User));

        // The game started another process: still hidden. An edit shows it again.
        Assert.Null(hidden.WithGame(FpsOnly, new HashSet<int> { Game, 11 }).For(11, User));
        Assert.NotNull(hidden.WithGame(FpsOnly with { ShowRamRow = false }, Processes).For(Game, User));

        Assert.Null(hidden.Toggle(Other, userEnabled: true).For(Other, User));
        Assert.False(new OverlayState().Toggle(Other, userEnabled: false).UserShown);
    }
}
