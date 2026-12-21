using System.Threading.Tasks;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// A person picks a preset: Apply on the Presets page, the tray list, a shortcut. While a
    /// game's settings replace the user's preset, the pick waits for the game to end, except
    /// for the preset the game itself runs: that one is applied again with its latest values.
    /// </summary>
    internal static class PresetChoice
    {
        public static Task<PresetArbiterResult> RequestAsync(PresetArbiter arbiter, string key) =>
            arbiter.RequestAsync(IsGamePreset(key) ? PresetIntentSource.AdaptiveMode : PresetIntentSource.UserInterface, key);

        /// <summary>Whether picking <paramref name="key"/> now would wait for the running game to end.</summary>
        public static bool Waits(string key) => AdaptiveGame.ReplacesPreset && !IsGamePreset(key);

        /// <summary>What to tell the user; null when nothing came of the pick.</summary>
        public static string? Message(PresetArbiterResult result, string? displayName) =>
            result.Applied ? LocalizationService.Format("{0} Applied", displayName)
            : result.WaitsForGame ? LocalizationService.Format("{0} applies when the game closes", displayName)
            : null;

        private static bool IsGamePreset(string key) =>
            AdaptiveGame.Preset is { } game && PresetProfiles.Resolve(key)?.Key == game;
    }
}