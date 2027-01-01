using Microsoft.Extensions.Hosting;
using Serilog;
using System.Windows.Threading;
using System;
using System.Threading;
using System.Threading.Tasks;
using UCU.Contracts;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Views.Pages;
using UCU.Contracts.Capabilities;
using UCU.Core.Supervision;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The laptop's Performance button switches UCU's presets: each press runs the next one of
    /// <see cref="PresetProfileApplier.GetCycleProfileNames"/>, the same way a click on the Presets
    /// page does, and says so in a toast. Hearing the button is the vendor's part
    /// (<see cref="UCU.Platform.Devices.IDeviceVendor.WatchPerformanceButton"/>).
    /// </summary>
    public sealed class QKeyButtonService : IHostedService, IDisposable
    {
        /// <summary>The startup settings go to the EC first; arming the button next to them would race them.</summary>
        private const int StartupDelayMs = 4000;

        private readonly IEngineCapability _engine;
        private readonly IFanCapability _fan;
        private readonly PresetArbiter _arbiter;
        private readonly CancellationTokenSource _cts = new();
        private IDisposable? _button;
        private volatile bool _handlingPress;
        private bool _disposed;
        private Presets? _presetsPage;

        public QKeyButtonService(IEngineCapability engine, IFanCapability fan, PresetArbiter arbiter)
        {
            _engine = engine;
            _fan = fan;
            _arbiter = arbiter;
        }

        /// <summary>
        /// Registers the Presets page instance so a preset applied through the button
        /// updates the page's own selection state, not just the persisted setting.
        /// </summary>
        public void RegisterPresetsPage(Presets page) => _presetsPage = page;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = Task.Run(() => WatchAsync(_cts.Token), cancellationToken);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _cts.Cancel();
            _button?.Dispose();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _button?.Dispose();
            _cts.Dispose();
        }

        private async Task WatchAsync(CancellationToken ct)
        {
            try
            {
                await Task.Delay(StartupDelayMs, ct);
                if (!ThisLaptop.Supports(LaptopFeatures.PerformanceModes))
                    return; // the button is the vendor's

                if (!await _engine.IsHardwareAvailableAsync(ct))
                {
                    Log.Information("[QKey] no EC driver: the Performance button does nothing here");
                    return;
                }

                // Without manual control the firmware keeps the presses to itself.
                await _fan.UnlockManualModeAsync(ct);
                _button = ThisLaptop.Vendor.WatchPerformanceButton(() => _ = HandlePressAsync());
                if (_button is not null)
                    Log.Information("[QKey] listening to the Performance button");
            }
            catch (OperationCanceledException)
            {
                // UCU closes
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[QKey] cannot listen to the Performance button");
            }
        }

        private async Task HandlePressAsync()
        {
            if (_handlingPress)
            {
                Log.Information("[QKey] Press arrived while a preset apply is still running - ignored");
                return;
            }

            _handlingPress = true;
            try
            {
                if (!Settings.Default.EnableQKeyButtonIntercept)
                    return;

                if (AdaptiveGame.ReplacesPreset)
                {
                    Log.Information("[QKey] Ignoring button press - a game's settings replace the preset");
                    return;
                }

                // Every preset, category by category, wrapping: the press comes from the
                // EC event rather than a firmware latch, so a profile never takes the
                // button dead and can sit in the cycle. The running preset is resolved,
                // so an older build's key still finds its place.
                string[] names = PresetProfileApplier.GetCycleProfileNames();
                string? current = PresetProfiles.Resolve(Settings.Default.presetProfile)?.Key;
                int idx = Array.FindIndex(names, name => string.Equals(name, current, StringComparison.OrdinalIgnoreCase));
                string next = names[(idx + 1) % names.Length];

                string displayName = PresetProfileApplier.DisplayName(next);

                // The press is an intent, not a direct apply: the arbiter serializes it
                // against UI/automation/boot applies, enforces the Adaptive-ownership rule
                // (the local check above stays for the site-specific log), and persists the
                // selection per the policy's persistence rules.
                var pressResult = await _arbiter.RequestAsync(PresetIntentSource.HardwarePhysicalButton, next);
                if (!pressResult.Applied)
                    return;

                // The Presets page keeps its own selected-profile state, and its render
                // tree may only be touched from the render thread: post the re-sync
                // through the page's dispatcher, which runs it there. Calling
                // loadSavedProfile directly faults at the first Style assignment in
                // selectProfile, because this handler runs on the WMI callback thread.
                _presetsPage?.Dispatcher.BeginInvoke(
                    () => _presetsPage?.loadSavedProfile(),
                    DispatcherPriority.Normal);

                ToastNotification.ShowToastNotification(LocalizationService.Format("{0} Applied", displayName), accent: displayName);

                Log.Information("[QKey] Cycled to {Profile} preset", displayName);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[QKey] Failed to apply preset after button press");
            }
            finally
            {
                _handlingPress = false;
            }
        }

    }
}
