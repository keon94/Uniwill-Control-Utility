using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// What a game runs over, one or the other. A preset: "Current preset" switches nothing;
    /// another one runs in place of the user's own while the game does. Or Parent Mode: the settings
    /// of a listed entry whose folder holds this one (<see cref="AdaptiveParents"/>), and that
    /// entry's preset. The game's own sections each go on top, switched on one by one.
    /// </summary>
    public partial class Adaptive
    {
        /// <summary>The last preset switch. The tick waits for it, so a game's own settings land after it.</summary>
        private Task _presetSwitch = Task.CompletedTask;
        private bool _fillingBase;

        /// <summary>The chosen parent's settings, as they run; null while the base is a preset.</summary>
        private AdaptivePreset? _parent;

        /// <summary>A base preset in the list; a null key is "Current preset".</summary>
        private sealed record BasePreset(string? Key, string DisplayName);

        /// <summary>The chosen base preset's key; null for "Current preset", and in Parent Mode.</summary>
        private string? BasePresetKey => ParentName is null ? (cbxGamePreset.SelectedItem as BasePreset)?.Key : null;

        /// <summary>The chosen parent; null while the base is a preset.</summary>
        private string? ParentName => rbBaseParent.IsChecked == true ? cbxGameParent.SelectedItem as string : null;

        /// <summary>The key of the preset the shown game runs, its own or its parent's; null for "Current preset".</summary>
        private string? GamePresetKey => _parent is { } parent ? PresetProfiles.Resolve(parent.PresetKey)?.Key : BasePresetKey;

        /// <summary>A saved game's settings as they run, with what it takes from its parents.</summary>
        private AdaptivePreset SavedAsRun(string game) =>
            AdaptiveParents.SettingsOf(game, Game_Manager.AdaptiveGames, adaptivePresetManager.GetPreset);

        private void LoadBaseToUI(AdaptivePreset game)
        {
            FillGamePresets(game.PresetKey);
            FillGameParents(game.ParentMode);
            ReadParent();
            SyncGamePreset();
        }

        private void ReadParent() => _parent = ParentName is { } parent ? SavedAsRun(parent) : null;

        /// <summary>Lists the entries this one lies in, the nearest first. Without the saved one the base is a preset.</summary>
        private void FillGameParents(string? parent)
        {
            IReadOnlyList<string> parents = ShownGame is { } shown
                ? AdaptiveParents.Of(shown, Game_Manager.AdaptiveGames)
                : Array.Empty<string>();
            bool listed = parent is not null && parents.Contains(parent);

            _fillingBase = true;
            cbxGameParent.ItemsSource = parents;
            cbxGameParent.SelectedItem = listed ? parent : parents.FirstOrDefault();
            rbBaseParent.IsEnabled = parents.Count > 0;
            tbBaseParentHint.Text = LocalizationService.Get(parents.Count > 0
                ? "Sections without Override run as the parent does."
                : "To use this, add a folder that holds this game or app.");
            (listed ? rbBaseParent : rbBasePreset).IsChecked = true;
            _fillingBase = false;
            GreyOtherBase();
        }

        /// <summary>Only the chosen kind of base has a live list.</summary>
        private void GreyOtherBase()
        {
            cbxGamePreset.EnableOrGrey(rbBaseParent.IsChecked != true);
            cbxGameParent.EnableOrGrey(rbBaseParent.IsChecked == true);
        }

        /// <summary>Lists "Current preset" and every preset, and selects one: "Current preset" when none is saved, or that one was deleted.</summary>
        private void FillGamePresets(string? key)
        {
            BasePreset[] presets = PresetProfiles.Catalog.All()
                .Select(p => new BasePreset(p.Key, p.DisplayName))
                .Prepend(new BasePreset(null, LocalizationService.Get("Current preset")))
                .ToArray();
            string? selected = PresetProfiles.Resolve(key)?.Key;

            _fillingBase = true;
            cbxGamePreset.ItemsSource = presets;
            cbxGamePreset.SelectedItem = presets.First(p => p.Key == selected);
            _fillingBase = false;
        }

        private void OnPresetProfilesChanged(object? sender, EventArgs e) =>
            Dispatcher.InvokeAsync(() =>
            {
                FillGamePresets((cbxGamePreset.SelectedItem as BasePreset)?.Key);
                SyncGamePreset();
                ShowBaseChange();
            });

        private void cbxBase_SelectionChanged(object sender, SelectionChangedEventArgs e) => BaseChosen();

        private void rbBase_Checked(object sender, RoutedEventArgs e) => BaseChosen();

        /// <summary>Another base: greyed sections show it, and the running game runs over it at once.</summary>
        private void BaseChosen()
        {
            if (_fillingBase)
                return;

            GreyOtherBase();
            ReadParent();
            SyncGamePreset();
            ShowBaseChange();
            if (!Live)
                return;

            // A parent may take over devices, cores and the overlay, or give them back.
            ResetDiffTracking();
            _ = SyncDevicesAsync();
            _ = RefreshRunningAppsAsync();
        }

        /// <summary>Runs the game's preset while the game does, else the user's own.</summary>
        private void SyncGamePreset()
        {
            if (!Live)
                return;

            string? key = GamePresetKey;
            if (_deviceApplier is not null && key != AdaptiveGame.Preset)
                _presetSwitch = _deviceApplier.SetGamePresetAsync(key);
        }

        /// <summary>
        /// A whole preset apply (a base preset switch, a cooler change, a charger change) writes
        /// the preset's own CPU, frequency and curves over the game's overrides: the next tick
        /// puts back the ones that are on.
        /// </summary>
        private void OnPresetApplied(object? sender, EventArgs e) =>
            Dispatcher.InvokeAsync(() =>
            {
                ShowBaseChange();
                if (!Live)
                    return;

                _lastTuningKey = null;
                _tuningApplied = default;
                lastWcRgbMode = RgbState.Off;
                lastWcRgbColor = RgbColor.Red;
                ResetCurveTracking();

                // A CCD choice in the preset has just reached every process, the game's too.
                _affinityGiven.Clear();
                _ = RefreshRunningAppsAsync();
            });
    }
}
