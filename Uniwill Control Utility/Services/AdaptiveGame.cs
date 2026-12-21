using System;
using UCU.Core.Supervision;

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

        /// <summary>
        /// The key of the preset "Use Preset" runs in place of the user's own; null while the
        /// user's runs. Set through <see cref="DeviceApplier.SetGamePresetAsync"/>.
        /// </summary>
        public static string? Preset { get; private set; }

        /// <summary>
        /// Who asks when the running preset is re-applied: Adaptive Mode for its own preset, as
        /// the arbiter holds back most re-applies of the user's while Adaptive Mode runs.
        /// </summary>
        public static PresetIntentSource SourceFor(PresetIntentSource source) =>
            Preset is null ? source : PresetIntentSource.AdaptiveMode;

        /// <summary>Raised when <see cref="Current"/> or <see cref="Preset"/> changes, on the thread that changed it.</summary>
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

        internal static void SetPreset(string? key)
        {
            if (key == Preset)
                return;

            Preset = key;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
