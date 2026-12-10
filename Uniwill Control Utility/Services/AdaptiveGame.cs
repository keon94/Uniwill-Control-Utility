using System;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The game Adaptive Mode is tuning for right now: set by the Adaptive page when it
    /// detects one, cleared when the game ends or Adaptive Mode stops. Read by the title
    /// bar's "Active Preset" box.
    /// </summary>
    public static class AdaptiveGame
    {
        /// <summary>The game's name; null while no game is being tuned for.</summary>
        public static string? Current { get; private set; }

        /// <summary>Raised when <see cref="Current"/> changes, on the thread that changed it.</summary>
        public static event EventHandler? Changed;

        public static void Set(string? game)
        {
            if (string.IsNullOrEmpty(game))
                game = null;
            if (game == Current)
                return;

            Current = game;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
