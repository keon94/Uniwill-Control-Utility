using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using System.Windows.Media;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.Misc;
using UCU.Contracts.Capabilities;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Centralized service for applying device settings to Flydigi cooler, LCT watercooler,
    /// and Uniwill EC fan curves. This is the single point of truth for what gets sent
    /// to the hardware. Both the device pages and Adaptive Mode route through this service.
    /// </summary>
    public class DeviceApplier
    {
        private readonly FlydigiCoolerHidService _flydigiService;
        private readonly FlydigiCoolerBleService? _bs1Service;
        private readonly HydroUIService _hydroUIService;
        private readonly IFanCapability? _fan;
        private readonly IPowerCapability? _power;

        /// <summary>Whether Adaptive Mode is currently overriding Flydigi device control.</summary>
        public bool IsFlydigiOverridden { get; private set; }

        /// <summary>Whether Adaptive Mode is currently overriding HydroUI device control.</summary>
        public bool IsWatercoolerOverridden { get; private set; }

        /// <summary>Whether Adaptive Mode is currently overriding EC Fan Control.</summary>
        public bool IsEcFanOverridden { get; private set; }

        /// <summary>
        /// Whether EC manual control is unavailable: the firmware's 0x0741 bit0 is clear,
        /// so a stock preset (Office/Gaming/Turbo) is active and the OEM Performance-button
        /// engine is armed. Manual control and the button engine are mutually exclusive.
        /// </summary>
        public bool IsManualControlLocked { get; private set; }

        /// <summary>Whether Adaptive Mode is currently overriding Keyboard RGB.</summary>
        public bool IsKeyboardOverridden { get; private set; }

        /// <summary>Whether Adaptive Mode is currently overriding Light Bar.</summary>
        public bool IsLightBarOverridden { get; private set; }

        /// <summary>The last Flydigi preset applied from Adaptive Mode (null when nothing has been applied yet).</summary>
        public FlydigiPresetAppliedEventArgs? LastAppliedFlydigiPreset { get; private set; }

        /// <summary>The last HydroUI preset applied from Adaptive Mode (null when nothing has been applied yet).</summary>
        public WatercoolerPresetAppliedEventArgs? LastAppliedWatercoolerPreset { get; private set; }

        /// <summary>The last EC Fan curve applied from Adaptive Mode (null when nothing has been applied yet).</summary>
        public EcFanPresetAppliedEventArgs? LastAppliedEcFanPreset { get; private set; }

        /// <summary>
        /// Raised when the Flydigi override state changes.
        /// Args: (isOverridden)
        /// </summary>
        public event EventHandler<bool>? FlydigiOverrideChanged;

        /// <summary>
        /// Raised when the HydroUI override state changes.
        /// Args: (isOverridden)
        /// </summary>
        public event EventHandler<bool>? WatercoolerOverrideChanged;

        /// <summary>
        /// Raised when profile-specific Flydigi settings have been applied and the page
        /// should update its UI controls to reflect the profile's values.
        /// </summary>
        public event EventHandler<FlydigiPresetAppliedEventArgs>? FlydigiPresetApplied;

        /// <summary>
        /// Raised when profile-specific HydroUI settings have been applied and the page
        /// should update its UI controls to reflect the profile's values.
        /// </summary>
        public event EventHandler<WatercoolerPresetAppliedEventArgs>? WatercoolerPresetApplied;

        /// <summary>
        /// Raised when the EC Fan override state changes.
        /// Args: (isOverridden)
        /// </summary>
        public event EventHandler<bool>? EcFanOverrideChanged;

        /// <summary>
        /// Raised when the EC manual-control lock state changes.
        /// Args: (isLocked)
        /// </summary>
        public event EventHandler<bool>? ManualControlLockChanged;

        /// <summary>
        /// Raised when profile-specific EC Fan settings have been applied and the Fan Control
        /// page should update its UI controls to reflect the profile's values.
        /// </summary>
        public event EventHandler<EcFanPresetAppliedEventArgs>? EcFanPresetApplied;

        /// <summary>
        /// Raised when the Keyboard RGB override state changes.
        /// Args: (isOverridden)
        /// </summary>
        public event EventHandler<bool>? KeyboardOverrideChanged;

        /// <summary>
        /// Raised when the Light Bar override state changes.
        /// Args: (isOverridden)
        /// </summary>
        public event EventHandler<bool>? LightBarOverrideChanged;

        /// <summary>
        /// Saved user Flydigi settings, captured when override is enabled.
        /// Restored when override is lifted.
        /// </summary>
        private Bs2ProSettings? _savedFlydigiSettings;

        /// <summary>
        /// Saved user HydroUI settings, captured when override is enabled.
        /// Restored when override is lifted.
        /// </summary>
        private WaterCoolerSettings? _savedWatercoolerSettings;

       /// <summary>
        /// Saved user EC Fan settings, captured when override is enabled.
        /// Restored when override is lifted.
        /// </summary>
        private FanControlSettings? _savedEcFanSettings;

        /// <summary>
        /// Saved user Keyboard settings, captured when override is enabled.
        /// Restored when override is lifted.
        /// </summary>
        private KeyboardSettings? _savedKeyboardSettings;

        /// <summary>The user's own Flydigi settings, also while a game overrides them.</summary>
        public Bs2ProSettings UserFlydigiSettings => _savedFlydigiSettings ?? _flydigiService.GetSettings();

        /// <summary>The user's own Hydro UI settings, also while a game overrides them.</summary>
        public WaterCoolerSettings UserWatercoolerSettings => _savedWatercoolerSettings ?? _hydroUIService.GetSettings();

        public DeviceApplier(FlydigiCoolerHidService flydigiService, FlydigiCoolerBleService? bs1Service, HydroUIService hydroUIService, IFanCapability? fanCapability = null, IPowerCapability? powerCapability = null)
        {
            _flydigiService = flydigiService;
            _bs1Service = bs1Service;
            _hydroUIService = hydroUIService;
            _fan = fanCapability;
            _power = powerCapability;
        }

        /* ------------------------------------------------------------------ */
        /*  Override State Management                                          */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Enables Adaptive Mode override for the Flydigi device.
        /// Captures the current user settings so they can be restored later.
        /// </summary>
        public void EnableFlydigiOverride()
        {
            if (IsFlydigiOverridden)
                return;

            // Capture current user settings before overriding
            _savedFlydigiSettings = CaptureFlydigiSettings();
            IsFlydigiOverridden = true;
            FlydigiOverrideChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Disables Adaptive Mode override for the Flydigi device.
        /// Restores the previously saved user settings to the service's settings object
        /// and re-applies them to the device immediately (regardless of page visibility).
        /// </summary>
        public async Task DisableFlydigiOverrideAsync()
        {
            if (!IsFlydigiOverridden)
                return;

            IsFlydigiOverridden = false;

            // Restore saved user settings to the service's settings object.
            Bs2ProSettings? saved = _savedFlydigiSettings;
            if (saved != null)
            {
                var currentSettings = _flydigiService.GetSettings();
                CopyFlydigiSettings(saved, currentSettings);
                _flydigiService.PersistSettings();
                _savedFlydigiSettings = null;

                // Re-apply restored settings to the device immediately so the user doesn't
                // have to navigate to the Flydigi page for changes to take effect.
                if (_flydigiService.IsConnected)
                {
                    try
                    {
                        // Map FanMode int to string for ApplyFlydigiFanAsync
                        string fanMode = saved.FanMode switch
                        {
                            0 => "Rpm",   // Manual RPM
                            1 => "Gear",  // Gear Presets
                            2 => "Curve", // Auto Curve (no-op in applier)
                            _ => "Rpm"
                        };
                        await ApplyFlydigiFanAsync(fanMode, saved.ManualGear > 0 ? (byte)saved.ManualGear : null, saved.ManualRpm > 0 ? (ushort?)saved.ManualRpm : null);
                        await ApplyFlydigiRgbAsync(saved.RgbMode, saved.R, saved.G, saved.B, saved.Brightness);
                    }
                    catch (Exception ex)
                    {
                        DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to re-apply user Flydigi settings on override-lift");
                    }
                }
            }

            FlydigiOverrideChanged?.Invoke(this, false);
        }

        /// <summary>
        /// Enables Adaptive Mode override for the HydroUI device.
        /// Captures the current user settings so they can be restored later.
        /// </summary>
        public void EnableWatercoolerOverride()
        {
            if (IsWatercoolerOverridden)
                return;

            // Capture current user settings before overriding
            _savedWatercoolerSettings = CaptureWatercoolerSettings();
            IsWatercoolerOverridden = true;
            WatercoolerOverrideChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Disables Adaptive Mode override for the HydroUI device.
        /// Restores the previously saved user settings to the service's settings object
        /// and re-applies them to the device immediately (regardless of page visibility).
        /// </summary>
        public async Task DisableWatercoolerOverrideAsync()
        {
            if (!IsWatercoolerOverridden)
                return;

            IsWatercoolerOverridden = false;

            // Restore saved user settings to the service's settings object.
            WaterCoolerSettings? saved = _savedWatercoolerSettings;
            if (saved != null)
            {
                var currentSettings = _hydroUIService.GetSettings();
                CopyWatercoolerSettings(saved, currentSettings);
                RestoreSmartMode(saved, currentSettings);
                _hydroUIService.SaveSettings();
                _savedWatercoolerSettings = null;

                // Re-apply restored settings to the device immediately.
                // When Smart Mode is configured, skip pump and fan writes — Smart Mode
                // controls them and would fight with a one-shot restore.
                if (_hydroUIService.IsConnected)
                {
                    try
                    {
                        bool smartModeConfigured = currentSettings.SmartModeEnabled;
                        PumpVoltage? pump = smartModeConfigured ? (PumpVoltage?)null : saved.GetPumpVoltage();
                        FanSpeed? fan = smartModeConfigured ? (FanSpeed?)null : saved.GetFanSpeed();
                        await ApplyWatercoolerAsync(pump, fan, saved.GetRgbMode(), saved.GetRgbColor());
                    }
                    catch (Exception ex)
                    {
                        DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to re-apply user HydroUI settings on override-lift");
                    }
                }

                PresetCurves.Select(PresetProfiles.RunningKey);
            }

            WatercoolerOverrideChanged?.Invoke(this, false);
        }

        /// <summary>
        /// Enables Adaptive Mode override for EC Fan Control.
        /// Captures the current user settings so they can be restored later.
        /// </summary>
        public void EnableEcFanOverride()
        {
            if (IsEcFanOverridden)
                return;

            // Capture current user Fan Control settings before overriding
            _savedEcFanSettings = FanControlSettingsService.Load();
            IsEcFanOverridden = true;
            EcFanOverrideChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Disables Adaptive Mode override for EC Fan Control.
        /// Restores the previously saved user settings and re-applies them to the EC.
        /// </summary>
        public async Task DisableEcFanOverrideAsync()
        {
            if (!IsEcFanOverridden)
                return;

            IsEcFanOverridden = false;

            FanControlSettings? saved = _savedEcFanSettings;
            if (saved != null)
            {
                FanControlSettingsService.Save(saved);
                _savedEcFanSettings = null;

                // The running preset's fans, not simply the page's: the firmware's where it names no
                // curve (field, 2026-11-10: the page's Full Speed ran while the UI named the preset).
                // For the cooling attached now, which may have changed meanwhile.
                if (_fan is not null)
                {
                    PresetCurves.Select(PresetProfiles.RunningKey);
                    await PresetFans.ApplyAsync(PresetProfiles.RunningHalf, _fan).ConfigureAwait(false);
                }
            }

            EcFanOverrideChanged?.Invoke(this, false);
        }

        /// <summary>
        /// Marks EC manual control as unavailable — a stock preset is active and the OEM
        /// Performance-button engine is armed instead.
        /// </summary>
        public void EnableManualControlLock()
        {
            if (IsManualControlLocked)
                return;

            IsManualControlLocked = true;
            DiagnosticLogger.LogInfo(
                $"[Fan] manual control lock engaged (preset '{PresetProfiles.RunningKey}')");
            ManualControlLockChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Marks EC manual control as available — a custom preset has unlocked 0x0741 bit0,
        /// which disarms the OEM Performance-button engine.
        /// </summary>
        public void DisableManualControlLock()
        {
            if (!IsManualControlLocked)
                return;

            IsManualControlLocked = false;
            DiagnosticLogger.LogInfo(
                $"[Fan] manual control lock released (preset '{PresetProfiles.RunningKey}')");
            ManualControlLockChanged?.Invoke(this, false);
        }

        /// <summary>
        /// Re-reads the EC manual-mode gate and raises ManualControlLockChanged when the
        /// firmware disagrees with our cached view. Called from the preset-apply flow
        /// (page navigation) rather than on a timer — only a preset apply or the OEM
        /// button ever flips the gate.
        ///
        /// The truth is the app's own ownership decision, not the EC's
        /// custom-profile bit (0x0727 bit6). That bit is a GPU-power-control
        /// prerequisite: a custom fan table applies with it clear (measured
        /// 2026-11-02 on the dev box - 0x0727 = 0x00, Full Speed tables ->
        /// duty 200/200). Reading it as "a stock preset is active" locked the
        /// fan page under a Custom preset that simply never activated GPU
        /// power control (on battery, or a preset without GPU changes), and
        /// the overlay then contradicted itself: "Custom preset applied - fan
        /// control customization is only possible with a Custom preset."
        /// </summary>
        public void SyncManualControlLock()
        {
            if (PresetProfileApplier.IsBuiltInProfile(PresetProfiles.RunningKey))
                EnableManualControlLock();
            else
                DisableManualControlLock();
        }

        /// <summary>
        /// Applies an EC Fan curve from Adaptive Mode.
        /// Fires EcFanPresetApplied so the Fan Control page can sync its UI.
        /// </summary>
        public async Task ApplyEcFanFromPresetAsync(
            bool unifiedMode,
            string presetName,
            int[]? customDuties,
            int[]? cpuPresetDuties,
            int[]? gpuPresetDuties,
            int[]? cpuTemps = null,
            int[]? gpuTemps = null,
            int[]? customMaxDuties = null)
        {
            if (_fan is null)
                return;

            try
            {
                EcFanCurve cpuCurve;
                EcFanCurve gpuCurve;
                int[] finalCpuTemps = cpuTemps ?? EcFanCurve.CpuTemperatures;
                int[] finalGpuTemps = gpuTemps ?? EcFanCurve.GpuTemperatures;

                if (unifiedMode)
                {
                    cpuCurve = customDuties?.Length == 11
                        ? EcFanCurve.FromDuties(presetName, customDuties, customMaxDuties)
                        : EcFanCurve.CreateDefault(presetName);
                    gpuCurve = cpuCurve;
                    finalGpuTemps = cpuTemps ?? finalGpuTemps;
                }
                else
                {
                    // For split mode we need separate preset names — but the profile
                    // only stores a single preset name. We use the same preset for both
                    // unless custom duties are provided per-source.
                    cpuCurve = cpuPresetDuties?.Length == 11
                        ? EcFanCurve.FromDuties(presetName, cpuPresetDuties)
                        : EcFanCurve.CreateDefault(presetName);
                    gpuCurve = gpuPresetDuties?.Length == 11
                        ? EcFanCurve.FromDuties(presetName, gpuPresetDuties)
                        : EcFanCurve.CreateDefault(presetName);
                }

                await _fan.ApplyCurveAsync(cpuCurve.ToCurveDto(), gpuCurve.ToCurveDto(), finalCpuTemps, finalGpuTemps).ConfigureAwait(false);
                PresetFans.NoteCurveRuns();

                var args = new EcFanPresetAppliedEventArgs(
                    unifiedMode, presetName, customDuties, cpuPresetDuties, gpuPresetDuties, cpuTemps, gpuTemps);
                LastAppliedEcFanPreset = args;
                EcFanPresetApplied?.Invoke(this, args);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to apply EC Fan curve from preset");
            }
        }

        /* ------------------------------------------------------------------ */
        /*  Keyboard Override Management                                       */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Enables Adaptive Mode override for Keyboard RGB.
        /// Captures the current user settings so they can be restored later.
        /// Persists the saved settings to a separate file so they survive app restarts.
        /// </summary>
        public void EnableKeyboardOverride()
        {
            if (IsKeyboardOverridden)
                return;

            // If a saved override file exists from a previous session (e.g., the user
            // restarted the app while override was active), use it as the saved settings.
            // Otherwise, capture the current settings from the main settings file.
            var existingSaved = KeyboardSettingsService.LoadForOverride();
            if (existingSaved != null)
            {
                _savedKeyboardSettings = existingSaved;
            }
            else
            {
                _savedKeyboardSettings = KeyboardSettingsService.Load();
                // Persist the captured settings so they survive a restart.
                KeyboardSettingsService.SaveForOverride(_savedKeyboardSettings);
            }

            IsKeyboardOverridden = true;

            // Pause the streamer while Adaptive Mode owns the keyboard; the preset
            // apply below either re-params it (BetterRGB) or uses a temporary handle.
            App.GetService<BetterRgbStreamService>()?.SuspendForOverride();

            KeyboardOverrideChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Disables Adaptive Mode override for Keyboard RGB.
        /// Restores the previously saved user settings, persists them to disk,
        /// and applies them to the HID device immediately.
        /// </summary>
        public void DisableKeyboardOverride()
        {
            if (!IsKeyboardOverridden)
                return;

            IsKeyboardOverridden = false;

            KeyboardSettings? saved = _savedKeyboardSettings;
            if (saved != null)
            {
                KeyboardSettingsService.Save(saved);
                _savedKeyboardSettings = null;
            }

            // Delete the override backup file so it doesn't persist after override is lifted.
            KeyboardSettingsService.DeleteSavedSettings();

            KeyboardOverrideChanged?.Invoke(this, false);

            // At once: the user may still be on the Adaptive page.
            _ = Task.Run(() =>
            {
                App.GetService<BetterRgbStreamService>()?.ResumeFromOverride();
                LightingApplier.RunKeyboard();
            });
        }

        /* ------------------------------------------------------------------ */
        /*  Light Bar Override                                                 */
        /* ------------------------------------------------------------------ */

        /// <summary>Lets a game's card hold the light bar. Its profile only runs: the page keeps the user's.</summary>
        public void EnableLightBarOverride()
        {
            if (IsLightBarOverridden)
                return;

            IsLightBarOverridden = true;
            LightBarOverrideChanged?.Invoke(this, true);
        }

        /// <summary>Gives the light bar back: the page's settings run again.</summary>
        public void DisableLightBarOverride()
        {
            if (!IsLightBarOverridden)
                return;

            IsLightBarOverridden = false;
            _ = Task.Run(() => LightingApplier.RunLightBar());
            LightBarOverrideChanged?.Invoke(this, false);
        }

        /* ------------------------------------------------------------------ */
        /*  CPU / GPU Override                                                 */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Runs a preset for a game in place of the user's own; null gives the user's back,
        /// with the curves the Fan Control and Hydro UI pages had. The user's saved choice is
        /// never overwritten.
        /// </summary>
        public Task SetGamePresetAsync(string? key)
        {
            if (key == AdaptiveGame.Preset)
                return Task.CompletedTask;

            if (key is null)
                PresetCurves.RestorePages();
            else
                PresetCurves.RememberPages();

            AdaptiveGame.SetPreset(key);
            DiagnosticLogger.LogInfo($"[Adaptive] running preset: {PresetProfiles.RunningKey}{(key is null ? "" : " (the game's base preset)")}");
            SyncManualControlLock();
            return DisableCpuGpuOverrideAsync();
        }

        /// <summary>
        /// Disables Adaptive Mode override for CPU/GPU power settings: the running preset is
        /// applied again, whole. Its firmware mode drops the game's EC limits and the power
        /// contract they noted, and its own values follow (a Default's stock CPU curve, a
        /// profile's limits, curve and GPU clocks).
        /// </summary>
        public async Task DisableCpuGpuOverrideAsync()
        {
            string? profile = PresetProfiles.RunningKey;
            if (string.IsNullOrEmpty(profile) || profile.Equals("None", StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                // Through the arbiter's gate: a game switch can ask for this and for the
                // game's preset at once.
                if (App.GetService<PresetArbiter>() is { } arbiter)
                    await arbiter.RequestAsync(PresetIntentSource.AdaptiveMode, profile).ConfigureAwait(false);
                else
                    await PresetProfileApplier.ApplyProfileAsync(profile, null).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to re-apply CPU/GPU preset on override-lift");
            }
        }

        /// <summary>
        /// Selects the keyboard and light bar profiles of a preset (null for a Default), on each
        /// apply, so one picked on their pages runs until the next. A game's card holding a device
        /// keeps it.
        /// </summary>
        public void ApplyPresetLighting(PowerProfile? preset)
        {
            if (!IsKeyboardOverridden)
                LightingProfiles.Keyboard.SelectForPreset(preset?.KeyboardProfile);

            if (!IsLightBarOverridden && Properties.Settings.Default.EnableLightBarNavigation)
                LightingProfiles.LightBar.SelectForPreset(preset?.LightBarProfile);
        }

        /* ------------------------------------------------------------------ */
        /*  Flydigi Device Commands                                            */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Applies fan mode + RPM/gear to the Flydigi device (BS2+ or BS1).
        /// "Curve" mode is handled by FlydigiSmartControl — this method is a no-op for Curve.
        /// </summary>
        public async Task ApplyFlydigiFanAsync(string fanMode, byte? gear = null, ushort? rpm = null)
        {
            // Try BS2+ first, then BS1
            if (_flydigiService.IsConnected)
            {
                try
                {
                    switch (fanMode)
                    {
                        case "Off":
                            await _flydigiService.WriteRealtimeRpmAsync(0);
                            break;
                        case "Gear":
                            if (gear.HasValue && gear.Value > 0)
                                await _flydigiService.WriteGearAsync(gear.Value);
                            break;
                        case "Rpm":
                            if (rpm.HasValue && rpm.Value > 0)
                                await _flydigiService.WriteRealtimeRpmAsync(rpm.Value);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to apply Flydigi fan settings (BS2+)");
                }
            }

            // Also apply to BS1 if connected
            if (_bs1Service?.IsConnected == true)
            {
                try
                {
                    ushort? clampedRpm = rpm.HasValue ? (ushort?)Math.Clamp(rpm.Value, Bs1DefaultGearRpm.MinRpm, Bs1DefaultGearRpm.MaxRpm) : null;

                    switch (fanMode)
                    {
                        case "Off":
                            await _bs1Service.WriteFanOffAsync();
                            break;
                        case "Gear":
                            if (gear.HasValue && gear.Value > 0)
                                await _bs1Service.WriteGearAsync(gear.Value);
                            break;
                        case "Rpm":
                            if (clampedRpm.HasValue && clampedRpm.Value > 0)
                                await _bs1Service.WriteRpmAsync(clampedRpm.Value);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to apply Flydigi fan settings (BS1)");
                }
            }

        }

        /// <summary>
        /// Applies RGB settings to the Flydigi device.
        /// </summary>
        public async Task ApplyFlydigiRgbAsync(string rgbMode, byte r, byte g, byte b, byte brightness)
        {
            if (!_flydigiService.IsConnected)
                return;

            try
            {
                switch (rgbMode)
                {
                    case "Off":
                        await _flydigiService.WriteRgbOffAsync();
                        break;

                    case "Static":
                        await _flydigiService.WriteRgbStaticAsync(r, g, b, brightness);
                        break;

                    case "Breathing":
                        await _flydigiService.WriteRgbBreathingAsync(r, g, b, brightness);
                        break;

                    case "SmartTemp":
                        await _flydigiService.WriteRgbSmartTempAsync();
                        break;

                    case "Flowing":
                        await _flydigiService.WriteRgbFlowingAsync("Medium", brightness);
                        break;

                    case "Rotation":
                        await _flydigiService.WriteRgbRotationAsync(r, g, b, "Medium", brightness);
                        break;
                }
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to apply Flydigi RGB settings");
            }
        }

        /// <summary>
        /// Applies a complete Flydigi preset (fan + RGB) from Adaptive Mode.
        /// Fires <see cref="FlydigiPresetApplied"/> so the Flydigi page can sync its UI.
        /// </summary>
        public async Task ApplyFlydigiFromPresetAsync(
            string fanMode,
            byte? gear,
            ushort? rpm,
            string rgbMode,
            byte r,
            byte g,
            byte b,
            byte brightness)
        {
            await ApplyFlydigiFanAsync(fanMode, gear, rpm);
            await ApplyFlydigiRgbAsync(rgbMode, r, g, b, brightness);

            // Notify subscribers so the Flydigi page can update its UI controls
            FlydigiPresetApplied?.Invoke(this, new FlydigiPresetAppliedEventArgs(
                fanMode, gear, rpm, rgbMode, r, g, b, brightness));
        }

        /// <summary>
        /// Fires <see cref="FlydigiPresetApplied"/> so the Flydigi page can sync its UI.
        /// Used by Adaptive Mode after selectively applying only the changed portion (fan or RGB).
        /// </summary>
        public void RaiseFlydigiPresetApplied(
            string fanMode,
            byte? gear,
            ushort? rpm,
            string rgbMode,
            byte r,
            byte g,
            byte b,
            byte brightness)
        {
            var args = new FlydigiPresetAppliedEventArgs(fanMode, gear, rpm, rgbMode, r, g, b, brightness);
            LastAppliedFlydigiPreset = args;
            FlydigiPresetApplied?.Invoke(this, args);
        }

        /* ------------------------------------------------------------------ */
        /*  HydroUI Device Commands                                        */
        /* ------------------------------------------------------------------ */

        /// <summary>
        /// Applies pump, fan, and RGB settings to the Watercooler device.
        /// </summary>
        public async Task ApplyWatercoolerAsync(
            PumpVoltage? pumpVoltage = null,
            FanSpeed? fanSpeed = null,
            RgbState? rgbMode = null,
            RgbColor? rgbColor = null)
        {
            if (!_hydroUIService.IsConnected)
                return;

            try
            {
                if (pumpVoltage.HasValue)
                    await _hydroUIService.WritePumpModeAsync(pumpVoltage.Value);

                if (fanSpeed.HasValue)
                    await _hydroUIService.WriteFanModeAsync(fanSpeed.Value);

                if (rgbMode.HasValue && rgbColor.HasValue)
                    await _hydroUIService.WriteRgbModeAsync(rgbMode.Value, rgbColor.Value);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "DeviceApplier: Failed to apply HydroUI settings");
            }
        }

        /// <summary>
        /// Applies a complete HydroUI preset from Adaptive Mode.
        /// Fires <see cref="WatercoolerPresetApplied"/> so the HydroUI page can sync its UI.
        /// </summary>
        public async Task ApplyWatercoolerFromPresetAsync(
            PumpVoltage pumpVoltage,
            FanSpeed fanSpeed,
            RgbState rgbMode,
            RgbColor rgbColor)
        {
            await ApplyWatercoolerAsync(pumpVoltage, fanSpeed, rgbMode, rgbColor);

            // Notify subscribers so the HydroUI page can update its UI controls
            var args = new WatercoolerPresetAppliedEventArgs(pumpVoltage, fanSpeed, rgbMode, rgbColor);
            LastAppliedWatercoolerPreset = args;
            WatercoolerPresetApplied?.Invoke(this, args);
        }

        /* ------------------------------------------------------------------ */
        /*  Settings Capture & Restore Helpers                                 */
        /* ------------------------------------------------------------------ */

        private Bs2ProSettings CaptureFlydigiSettings()
        {
            var source = _flydigiService.GetSettings();
            var copy = new Bs2ProSettings
            {
                FanMode = source.FanMode,
                ManualGear = source.ManualGear,
                ManualGearSubLevel = source.ManualGearSubLevel,
                ManualRpm = source.ManualRpm,
                SelectedCurveProfile = source.SelectedCurveProfile,
                RgbMode = source.RgbMode,
                R = source.R,
                G = source.G,
                B = source.B,
                Brightness = source.Brightness,
                RgbSpeed = source.RgbSpeed,
                RotationSpeed = source.RotationSpeed,
                RotationBrightness = source.RotationBrightness,
                RotationColors = source.RotationColors,
                TempSource = source.TempSource,
                AvoidanceEnabled = source.AvoidanceEnabled,
                AvoidanceStartRpm = source.AvoidanceStartRpm,
                AvoidanceEndRpm = source.AvoidanceEndRpm,
            };
            // Copy custom curve JSON if present
            if (!string.IsNullOrEmpty(source.CustomCurveJson))
                copy.CustomCurveJson = source.CustomCurveJson;

            return copy;
        }

        private static void CopyFlydigiSettings(Bs2ProSettings from, Bs2ProSettings to)
        {
            to.FanMode = from.FanMode;
            to.ManualGear = from.ManualGear;
            to.ManualGearSubLevel = from.ManualGearSubLevel;
            to.ManualRpm = from.ManualRpm;
            to.SelectedCurveProfile = from.SelectedCurveProfile;
            to.RgbMode = from.RgbMode;
            to.R = from.R;
            to.G = from.G;
            to.B = from.B;
            to.Brightness = from.Brightness;
            to.RgbSpeed = from.RgbSpeed;
            to.RotationSpeed = from.RotationSpeed;
            to.RotationBrightness = from.RotationBrightness;
            to.RotationColors = from.RotationColors;
            to.TempSource = from.TempSource;
            to.AvoidanceEnabled = from.AvoidanceEnabled;
            to.AvoidanceStartRpm = from.AvoidanceStartRpm;
            to.AvoidanceEndRpm = from.AvoidanceEndRpm;
            if (!string.IsNullOrEmpty(from.CustomCurveJson))
                to.CustomCurveJson = from.CustomCurveJson;
        }

        private WaterCoolerSettings CaptureWatercoolerSettings()
        {
            var source = _hydroUIService.GetSettings();
            return new WaterCoolerSettings
            {
                PumpVoltage = source.PumpVoltage,
                FanSpeed = source.FanSpeed,
                RgbMode = source.RgbMode,
                RgbColor = source.RgbColor,
                PumpEnabled = source.PumpEnabled,
                FanEnabled = source.FanEnabled,
                RgbEnabled = source.RgbEnabled,
                SmartModeEnabled = source.SmartModeEnabled,
                SmartModeCurveProfile = source.SmartModeCurveProfile,
            };
        }

        /// <summary>
        /// Puts the user's Smart Mode back while a game keeps its Hydro UI card on: its game
        /// switched from a cooling curve to fixed speeds.
        /// </summary>
        public void RestoreWatercoolerSmartMode()
        {
            if (!IsWatercoolerOverridden || _savedWatercoolerSettings is not { } saved)
                return;

            RestoreSmartMode(saved, _hydroUIService.GetSettings());
            _hydroUIService.SaveSettings();
        }

        /// <summary>
        /// Smart Mode and its curve as the user had them before a game's curve ran, and the loop
        /// started or stopped to match.
        /// </summary>
        private void RestoreSmartMode(WaterCoolerSettings saved, WaterCoolerSettings current)
        {
            if (current.HasSmartModeCurve(saved.SmartModeCurveProfile))
                current.SelectSmartModeCurve(saved.SmartModeCurveProfile);
            current.SmartModeEnabled = saved.SmartModeEnabled;

            if (!_hydroUIService.IsConnected)
                return;
            if (current.SmartModeEnabled)
                _hydroUIService.StartSmartMode();
            else if (_hydroUIService.IsSmartModeActive)
                _hydroUIService.StopSmartMode();
        }

        private static void CopyWatercoolerSettings(WaterCoolerSettings from, WaterCoolerSettings to)
        {
            to.PumpVoltage = from.PumpVoltage;
            to.FanSpeed = from.FanSpeed;
            to.RgbMode = from.RgbMode;
            to.RgbColor = from.RgbColor;
            to.PumpEnabled = from.PumpEnabled;
            to.FanEnabled = from.FanEnabled;
            to.RgbEnabled = from.RgbEnabled;
        }
    }

    /* ------------------------------------------------------------------ */
    /*  Event Args                                                           */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Raised when profile-specific Flydigi settings have been applied to the device.
    /// The Flydigi page should sync its UI controls to reflect these values.
    /// </summary>
    public class FlydigiPresetAppliedEventArgs : EventArgs
    {
        public string FanMode { get; }
        public byte? Gear { get; }
        public ushort? Rpm { get; }
        public string RgbMode { get; }
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }
        public byte Brightness { get; }

        public FlydigiPresetAppliedEventArgs(
            string fanMode, byte? gear, ushort? rpm,
            string rgbMode, byte r, byte g, byte b, byte brightness)
        {
            FanMode = fanMode;
            Gear = gear;
            Rpm = rpm;
            RgbMode = rgbMode;
            R = r;
            G = g;
            B = b;
            Brightness = brightness;
        }
    }

    /// <summary>
    /// Raised when profile-specific HydroUI settings have been applied to the device.
    /// The HydroUI page should sync its UI controls to reflect these values.
    /// </summary>
    public class WatercoolerPresetAppliedEventArgs : EventArgs
    {
        public PumpVoltage PumpVoltage { get; }
        public FanSpeed FanSpeed { get; }
        public RgbState RgbMode { get; }
        public RgbColor RgbColor { get; }

        public WatercoolerPresetAppliedEventArgs(
            PumpVoltage pumpVoltage, FanSpeed fanSpeed, RgbState rgbMode, RgbColor rgbColor)
        {
            PumpVoltage = pumpVoltage;
            FanSpeed = fanSpeed;
            RgbMode = rgbMode;
            RgbColor = rgbColor;
        }
    }

    /// <summary>
    /// Raised when profile-specific EC Fan settings have been applied to the device.
    /// The Fan Control page should sync its UI controls to reflect these values.
    /// </summary>
    public class EcFanPresetAppliedEventArgs : EventArgs
    {
        public bool UnifiedMode { get; }
        public string PresetName { get; }
        public int[]? CustomDuties { get; }
        public int[]? CpuPresetDuties { get; }
        public int[]? GpuPresetDuties { get; }
        public int[]? CpuTemps { get; }
        public int[]? GpuTemps { get; }

        public EcFanPresetAppliedEventArgs(
            bool unifiedMode, string presetName,
            int[]? customDuties, int[]? cpuPresetDuties, int[]? gpuPresetDuties,
            int[]? cpuTemps, int[]? gpuTemps)
        {
            UnifiedMode = unifiedMode;
            PresetName = presetName;
            CustomDuties = customDuties;
            CpuPresetDuties = cpuPresetDuties;
            GpuPresetDuties = gpuPresetDuties;
            CpuTemps = cpuTemps;
            GpuTemps = gpuTemps;
        }
    }
}
