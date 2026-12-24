using System.Collections.Generic;
using System.Collections.Immutable;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services;

/// <summary>
/// Which overlay the app in front gets: a running game with its own (Adaptive Mode) gets that
/// one, every other app the user's. Each is shown or hidden on its own.
/// </summary>
internal sealed record OverlayState
{
    public bool UserShown { get; init; }

    /// <summary>The running game's own overlay; null while it has none.</summary>
    public GameOverlay? Game { get; private init; }

    public bool GameShown { get; private init; }

    private IReadOnlySet<int> GameProcesses { get; init; } = ImmutableHashSet<int>.Empty;

    public bool AnyShown => UserShown || GameShown;

    /// <summary>What to show over a process; null for nothing.</summary>
    public OverlayMetrics? For(int processId, OverlayMetrics user) =>
        IsGame(processId) ? (GameShown ? Game : null)
        : UserShown ? user
        : null;

    /// <summary>The shortcut: shows or hides the overlay of the process in front, until the game ends or its settings change.</summary>
    public OverlayState Toggle(int processId, bool userEnabled) =>
        IsGame(processId)
            ? this with { GameShown = !GameShown }
            : this with { UserShown = !UserShown && userEnabled };

    /// <summary>The running game's overlay and processes. The same overlay again keeps what the shortcut did.</summary>
    public OverlayState WithGame(GameOverlay? game, IReadOnlySet<int> processes) =>
        game == Game && processes.SetEquals(GameProcesses)
            ? this
            : this with
            {
                Game = game,
                GameProcesses = processes,
                GameShown = game == Game ? GameShown : game?.Show == true,
            };

    private bool IsGame(int processId) => Game is not null && GameProcesses.Contains(processId);
}
