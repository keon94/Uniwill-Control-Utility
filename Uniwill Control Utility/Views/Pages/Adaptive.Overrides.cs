using System;
using System.Linq;
using System.Windows;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// Every section's Override switch (<see cref="OverridePart"/>), and what the base runs in its
    /// place: the parent's values where it has any, else the preset's own, or for a device the
    /// preset leaves alone, that device page's. While the game runs, a section without Override
    /// runs what its controls show, if the parent has it on.
    /// </summary>
    public partial class Adaptive
    {
        private OverridePart[] _overrides = Array.Empty<OverridePart>();

        // The shown game's settings, edited in place; Save stores them.
        private AdaptivePreset _game = new();
        private bool _loadingGame;

        private void SetUpOverrides()
        {
            var cpu = new HalfOverridePart(cbxCpuPowerEnabled, on => cpuTuningEditor.Editable = on,
                game => game.CpuTuningEnabled, cpuTuningEditor, BaseTuning);
            var gpu = new HalfOverridePart(cbxGpuTuningEnabled, on => gpuTuningEditor.Editable = on,
                game => game.GpuTuningEnabled, gpuTuningEditor, BaseTuning);
            var frequency = new HalfOverridePart(cbxFrequencyEnabled, frequencyWindow.EnableOrGrey, game => game.FrequencyEnabled,
                new HalfEditor((half, _) => frequencyWindow.Load(half), frequencyWindow.WriteTo), BaseTuning);
            var fanCurve = new HalfOverridePart(cbxEcFanEnabled, fanCurveRow.EnableOrGrey, game => game.EcFanEnabled,
                FanCurveEditor(), BaseTuning);
            var coolingCurve = new HalfOverridePart(cbxWcEnabled, coolingCurveRow.EnableOrGrey, game => game.WcEnabled,
                CoolingCurveEditor(), BaseTuning);
            _halves = new CoolingHalves(cpu, gpu, frequency, fanCurve, coolingCurve);

            _overrides = new OverridePart[]
            {
                cpu, gpu, frequency, fanCurve, coolingCurve,
                new GameOverridePart(cbxAffinityEnabled, corePicker, game => game.AffinityEnabled,
                    game => corePicker.Show(game.AffinityThreads), WriteAffinityTo, BaseDevices),
                new GameOverridePart(cbxWcEnabled, spWcRgb, game => game.WcEnabled, LoadWatercoolerToUI, WriteWatercoolerTo, BaseDevices),
                new GameOverridePart(cbxBs2ProEnabled, spBs2ProControls, game => game.Bs2ProEnabled, LoadBs2ProToUI, WriteBs2ProTo, BaseDevices),
                new GameOverridePart(cbxKbEnabled, keyboardEditor, game => game.KbEnabled,
                    LoadKeyboardToUI, game => game.Keyboard = keyboardEditor.Read(), BaseDevices),
                new GameOverridePart(cbxLbEnabled, lightBarEditor, game => game.LbEnabled,
                    game => lightBarEditor.Load(game.LightBar), game => game.LightBar = lightBarEditor.Read(), BaseDevices),
                new GameOverridePart(cbxOverlayEnabled, spOverlay, game => game.OverlayEnabled,
                    LoadOverlayToUI, game => game.Overlay = ReadOverlay(), BaseDevices),
            };

            // After the switch's own handler, which may refuse and put it back.
            foreach (var toggle in _overrides.Select(part => part.Switch).Distinct())
            {
                toggle.Checked += OverrideSwitched;
                toggle.Unchecked += OverrideSwitched;
            }
        }

        private void OverrideSwitched(object sender, RoutedEventArgs e)
        {
            if (_loadingGame)
                return;

            foreach (OverridePart part in _overrides)
                part.FollowSwitch();
        }

        /// <summary>
        /// The shown game's switches and halves as they run: its own, over its parent's. The other
        /// sections' values are the controls', which show whichever of the two runs.
        /// </summary>
        private AdaptivePreset ShownAsRun()
        {
            var shown = new AdaptivePreset { TuningAir = _halves.Air, TuningWater = _halves.Water };
            WriteSwitchesTo(shown);
            return _parent is { } parent ? shown.Over(parent) : shown;
        }

        private void WriteSwitchesTo(AdaptivePreset game)
        {
            game.CpuTuningEnabled = cbxCpuPowerEnabled.IsChecked == true;
            game.GpuTuningEnabled = cbxGpuTuningEnabled.IsChecked == true;
            game.FrequencyEnabled = cbxFrequencyEnabled.IsChecked == true;
            game.AffinityEnabled = corePicker.IsAvailable && cbxAffinityEnabled.IsChecked == true;
            game.WcEnabled = cbxWcEnabled.IsChecked == true;
            game.EcFanEnabled = sdEcFan.Visibility == Visibility.Visible && cbxEcFanEnabled.IsChecked == true;
            game.Bs2ProEnabled = cbxBs2ProEnabled.IsChecked == true;
            game.KbEnabled = cbxKbEnabled.IsChecked == true;
            game.LbEnabled = sdLightBar.Visibility == Visibility.Visible && cbxLbEnabled.IsChecked == true;
            game.OverlayEnabled = cbxOverlayEnabled.IsChecked == true;
        }

        // The devices a game can take over: on, itself or in its parent, and there to be taken.
        private bool RunsHydro => Settings.Default.EnableHydroUiNavigation && _hydroConnected && ShownAsRun().WcEnabled;

        private bool RunsFlydigi => Settings.Default.EnableFlydigi && ShownAsRun().Bs2ProEnabled;

        private bool RunsFans => sdEcFan.Visibility == Visibility.Visible && ShownAsRun().EcFanEnabled;

        private bool RunsLightBar => Settings.Default.EnableLightBarNavigation
            && sdLightBar.Visibility == Visibility.Visible && ShownAsRun().LbEnabled;

        /// <summary>Sections that are off follow the base; the page reads it again when it opens.</summary>
        private void ShowBaseChange()
        {
            if (!IsLoaded)
                return;

            foreach (OverridePart part in _overrides)
                part.BaseChanged();
        }

        /// <summary>The preset the shown game runs over: its own or its parent's, else the user's.</summary>
        private PresetSelection GameBase =>
            PresetProfiles.Resolve(GamePresetKey ?? Settings.Default.presetProfile) ?? new PresetSelection(PresetCategory.Gaming, null);

        private BaseHalves BaseTuning()
        {
            PresetSelection preset = GameBase;
            AdaptivePreset halves = WithParent(new AdaptivePreset
            {
                CpuTuningEnabled = true,
                GpuTuningEnabled = true,
                FrequencyEnabled = true,
                TuningAir = PresetProfileApplier.AsApplied(preset, CoolingVariant.Air),
                TuningWater = PresetProfileApplier.AsApplied(preset, CoolingVariant.Water),
            });
            return new BaseHalves(halves.TuningAir, halves.TuningWater, preset.Category);
        }

        /// <summary>What the preset runs, under the parent's own sections if there is a parent.</summary>
        private AdaptivePreset WithParent(AdaptivePreset preset) => _parent?.Over(preset) ?? preset;

        /// <summary>The devices as the base leaves them, in the shape of a game's settings.</summary>
        private AdaptivePreset BaseDevices()
        {
            PowerProfile? profile = GameBase.Profile;
            var devices = new AdaptivePreset
            {
                Keyboard = profile?.Keyboard ?? KeyboardLighting.From(DeviceApplier.UserKeyboardSettings),
                LightBar = profile?.LightBar ?? LightingApplier.PageLightBar(),
                Overlay = PageOverlay(),
                AffinityThreads = CpuAffinityUtility.CpuAffinityManager.CurrentMask is { } mask
                    ? Topology.Threads.Where(thread => (mask >> thread & 1) != 0).ToList()
                    : null,
            };

            if (_deviceApplier is { } applier)
            {
                (devices.WcRgbMode, devices.WcRgbColor) = (applier.UserWatercoolerSettings.RgbMode, applier.UserWatercoolerSettings.RgbColor);
                ShowFlydigiPage(applier.UserFlydigiSettings, devices);
            }

            return WithParent(devices);
        }

        /// <summary>The Flydigi page's settings as a game's; a BS1 has its own fan settings, and no RGB.</summary>
        private static void ShowFlydigiPage(Bs2ProSettings page, AdaptivePreset devices)
        {
            (int mode, int gear, ushort rpm, string curve, string points) =
                FlydigiHardwareDetector.ConnectedDeviceType == ConnectedDeviceType.BS1
                && App.GetService<FlydigiCoolerBleService>()?.GetSettings() is { } bs1
                    ? (bs1.FanMode, bs1.ManualGear, bs1.ManualRpm, bs1.SelectedCurveProfile, bs1.CustomCurveJson)
                    : (page.FanMode, page.ManualGear, page.ManualRpm, page.SelectedCurveProfile, page.CustomCurveJson);

            devices.Bs2ProFanMode = mode switch { 1 => FanModeGear, 2 => FanModeCurve, _ => FanModeRpm };
            devices.Bs2ProGear = gear;
            devices.Bs2ProRpm = rpm;
            devices.Bs2ProCurveProfileId = curve;
            devices.Bs2ProCurvePointsJson = points;
            devices.Bs2ProRgbMode = page.RgbMode;
            (devices.Bs2ProRgbR, devices.Bs2ProRgbG, devices.Bs2ProRgbB) = (page.R, page.G, page.B);
            devices.Bs2ProBrightness = page.Brightness;
            devices.Bs2ProRgbSpeed = (byte)GetRgbSpeedIndex(page.RgbSpeed);
        }
    }
}