using System.ComponentModel;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.ViewModels
{
    /// <summary>
    /// The running preset as the title bar, the tray window and the tray menu show it
    /// (<see cref="Views.Controls.RunningPresetLabel"/>). The main window refreshes it on every
    /// event that can change it.
    /// </summary>
    public sealed class RunningPreset : INotifyPropertyChanged
    {
        // The Presets page's Air and Water glyphs.
        private const string AirGlyph = "\uE9CA";
        private const string WaterGlyph = "\uEB42";

        public static RunningPreset Current { get; } = new();

        private RunningPreset()
        {
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>The preset's name, with "for {game}" while a game replaces the user's preset.</summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>The icon of the cooling half it was applied with; null before the first apply.</summary>
        public string? CoolingGlyph { get; private set; }

        /// <summary>Reads the running preset again. UI thread only.</summary>
        public void Refresh()
        {
            string preset = PresetProfileApplier.DisplayName(PresetProfiles.RunningKey);
            Text = AdaptiveGame.Current is { } game && AdaptiveGame.ReplacesPreset
                ? LocalizationService.Format("{0} for {1}", preset, game)
                : preset;

            CoolingGlyph = PresetProfileApplier.LastAppliedVariant switch
            {
                CoolingVariant.Water => WaterGlyph,
                CoolingVariant.Air => AirGlyph,
                _ => null,
            };

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // all of them
        }
    }
}
