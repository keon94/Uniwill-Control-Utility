using System;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The game Adaptive Mode is tuning for right now: set by the Adaptive page when it
    /// detects one, cleared when it ends. With no game, Adaptive Mode touches nothing.
    /// </summary>
    public static class AdaptiveGame
    {
        /// <summary>The game's name; null while no game is being tuned for.</summary>
        public static string? Current { get; private set; }

        /// <summary>
        /// The key of the preset a game's base preset runs in place of the user's own; null while the
        /// user's runs. Set through <see cref="DeviceApplier.SetGamePresetAsync"/>.
        /// </summary>
        public static string? Preset { get; private set; }

        /// <summary>
        /// The preset the game's own CPU and GPU values are in force over; null without such
        /// values. The user may meanwhile choose another one for after the game.
        /// </summary>
        public static string? TunedPreset { get; private set; }

        /// <summary>Whether the game's own CPU and GPU values are in force.</summary>
        public static bool TunesCpuGpu => TunedPreset is not null;

        /// <summary>
        /// Whether the game holds the preset's place. Only then do preset picks, charger changes,
        /// the Performance button and the power guardian yield to Adaptive Mode.
        /// </summary>
        public static bool ReplacesPreset => Preset is not null || TunesCpuGpu;

        /// <summary>
        /// Who asks when the running preset is re-applied: Adaptive Mode for its own preset, as
        /// the arbiter holds back most re-applies of the user's while a game replaces it.
        /// </summary>
        public static PresetIntentSource SourceFor(PresetIntentSource source) =>
            Preset is null ? source : PresetIntentSource.AdaptiveMode;

        /// <summary>Raised when <see cref="Current"/>, <see cref="Preset"/> or <see cref="TunesCpuGpu"/> changes, on the thread that changed it.</summary>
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

        internal static void SetTunesCpuGpu(bool tunes)
        {
            if (tunes == TunesCpuGpu)
                return;

            TunedPreset = tunes ? Properties.Settings.Default.presetProfile : null;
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
