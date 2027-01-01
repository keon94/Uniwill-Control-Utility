using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services.Hydro;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The laptop's liquid cooler as the app runs it: what the user set, which goes back onto the
    /// cooler when it connects, and Smart Mode. The link and the commands are the vendor's
    /// (<see cref="ILaptopCooler"/>). On a laptop without a cooler nothing ever connects.
    /// </summary>
    public sealed class HydroUIService : IDisposable, Cooling.ILiquidCooler, ILaptopCoolerOwner
    {
        private readonly ConfigDocument _document;
        private readonly ILaptopCooler? _cooler;
        private readonly WaterCoolerSettings _settings;

        public HydroUIService() : this(ConfigDocument.Named("hydro-ui"), ThisLaptop.Vendor.CreateCooler)
        {
        }

        internal HydroUIService(ConfigDocument document, Func<ILaptopCoolerOwner, ILaptopCooler?> createCooler)
        {
            _document = document;
            _settings = LoadSettings();
            _cooler = createCooler(this);
            if (_cooler is null)
                return;

            _cooler.ConnectionChanged += OnConnectionChanged;
            _cooler.FlowChanged += (_, flow) => FlowStatusChanged?.Invoke(this, flow);
            _cooler.FirmwareVersionReceived += (_, version) => FirmwareVersionReceived?.Invoke(this, version);
        }

        public event EventHandler<WatercoolerConnectionState>? ConnectionStateChanged;
        public event EventHandler<bool>? SmartModeStateChanged;
        public event EventHandler<FlowStatus>? FlowStatusChanged;
        public event EventHandler<string>? FirmwareVersionReceived;

        /// <summary>
        /// Raised whenever settings are saved. Used by the HydroUI page to
        /// sync its UI when changes come from external callers (e.g., tray menu).
        /// </summary>
        public event EventHandler? SettingsChanged;

        public bool IsConnected => _cooler?.IsConnected == true;

        /// <summary>What to call the connected cooler (e.g. "XMG Oasis Mk2"); empty without one.</summary>
        public string ConnectedDeviceName => _cooler?.DeviceName ?? string.Empty;

        /// <summary>Firmware version string reported by the device on connect.</summary>
        public string? FirmwareVersion => _cooler?.FirmwareVersion;

        public FlowStatus FlowStatus => _cooler?.Flow ?? FlowStatus.Off;

        /// <summary>True when Standby mode is active (all outputs stopped, still connected).</summary>
        public bool IsStandby { get; private set; }

        /// <summary>For commands, which need a connected cooler.</summary>
        private ILaptopCooler Cooler => _cooler ?? throw new InvalidOperationException("Not connected");

        #region The attached cooler, as presets see it

        string Cooling.ILiquidCooler.Name =>
            string.IsNullOrEmpty(ConnectedDeviceName) ? "LCT liquid cooler" : ConnectedDeviceName;

        bool Cooling.ILiquidCooler.IsAttached => IsConnected;

        public event EventHandler? AttachedChanged;

        #endregion

        #region Settings

        private WaterCoolerSettings LoadSettings()
        {
            WaterCoolerSettings? settings = null;
            try
            {
                if (_document.Read() is { } json)
                    settings = JsonConvert.DeserializeObject<WaterCoolerSettings>(json);
            }
            catch
            {
                // Unreadable settings: start from the defaults
            }

            settings ??= new WaterCoolerSettings();
            settings.EnsureSmartModeCurve();
            return settings;
        }
        public void SaveSettings()
        {
            try
            {
                _document.Write(JsonConvert.SerializeObject(_settings));
                SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                // Non-critical: the settings stay in memory
            }
        }

        public WaterCoolerSettings GetSettings() => _settings;

        public void UpdateRgbMode(RgbState mode)
        {
            _settings.RgbMode = mode.ToString();
            SaveSettings();
        }

        public void UpdateAutoConnect(bool enabled)
        {
            _settings.AutoConnect = enabled;
            SaveSettings();
        }

        #endregion

        #region Connection

        bool ILaptopCoolerOwner.AutoConnect => _settings.AutoConnect;

        string? ILaptopCoolerOwner.LastAddress => _settings.LastDeviceAddress;

        void ILaptopCoolerOwner.Remember(string address)
        {
            _settings.LastDeviceAddress = address;
            SaveSettings();
        }

        /// <summary>
        /// Smart Mode is not started here: after a boot there may be no temperatures yet. It starts
        /// from the Overview once there are, and sets the pump and the fan itself.
        /// </summary>
        async Task ILaptopCoolerOwner.RestoreAsync()
        {
            // The cooler takes commands reliably only a moment after it connected.
            await Task.Delay(500);
            try
            {
                await ApplySettingsAsync(pumpAndFan: !_settings.SmartModeEnabled);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WaterCooler] Restoring the settings failed: {ex.Message}");
            }
        }

        private void OnConnectionChanged(object? sender, bool connected)
        {
            if (!connected)
                IsStandby = false;
            try
            {
                ConnectionStateChanged?.Invoke(this, connected
                    ? WatercoolerConnectionState.Connected
                    : WatercoolerConnectionState.Disconnected);
                AttachedChanged?.Invoke(this, EventArgs.Empty);
            }
            finally
            {
                if (!connected)
                    StopSmartMode();
            }
        }

        public Task<List<WaterCoolerDeviceInfo>> DiscoverDevicesAsync(int timeoutMs) =>
            _cooler?.FindAsync(timeoutMs) ?? Task.FromResult(new List<WaterCoolerDeviceInfo>());

        public Task<bool> ConnectAsync(string deviceAddress) =>
            _cooler?.ConnectAsync(deviceAddress) ?? Task.FromResult(false);

        /// <summary>Connects the last cooler if the user wants that, now or when it shows up.</summary>
        public Task<bool> TryAutoConnectAsync() => _cooler?.ReconnectAsync() ?? Task.FromResult(false);

        /// <summary>
        /// Connects when the Hydro UI feature is switched on in Settings: that asks for the cooler,
        /// so it also connects without auto-connect, and turns that on.
        /// </summary>
        public async Task<bool> TryReconnectOnFeatureEnableAsync()
        {
            if (_cooler is null)
                return false;
            if (IsConnected)
                return true;

            if (!await _cooler.ConnectAnyAsync())
                return false;

            UpdateAutoConnect(true);
            await ((ILaptopCoolerOwner)this).RestoreAsync();
            return true;
        }

        public Task DisconnectAsync() => _cooler?.DisconnectAsync() ?? Task.CompletedTask;

        /// <summary>The user disconnected: nothing connects on its own until they connect again.</summary>
        public void SetUserDisconnected() => _cooler?.StopReconnecting();

        #endregion

        #region Commands

        public Task<bool> WritePumpModeAsync(PumpVoltage voltage) => Cooler.SetPumpAsync(voltage);

        public Task<bool> WriteFanModeAsync(FanSpeed speed) => Cooler.SetFanAsync(speed);

        public Task<bool> WriteRgbModeAsync(RgbState mode, RgbColor color = RgbColor.Red) => Cooler.SetLightAsync(mode, color);

        /// <summary>Runs the full water filling sequence and reports each cycle (1-8) as it starts.</summary>
        public Task RunPrimingCycleAsync(CancellationToken cancellationToken = default, Action<int>? onProgress = null) =>
            Cooler.FillAsync(cancellationToken, onProgress);

        /// <summary>Stops all outputs while staying connected.</summary>
        public async Task EnterStandbyAsync()
        {
            await Cooler.SleepAsync();
            IsStandby = true;
        }

        /// <summary>Puts the saved settings back.</summary>
        public async Task ExitStandbyAsync()
        {
            if (!IsConnected) throw new InvalidOperationException("Not connected");

            IsStandby = false;
            try
            {
                await Task.Delay(200); // the cooler needs a moment to wake up
                await ApplySettingsAsync(pumpAndFan: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WaterCooler] Standby exit error: {ex.Message}");
            }
        }

        private async Task ApplySettingsAsync(bool pumpAndFan)
        {
            if (pumpAndFan)
            {
                if (_settings.GetPumpVoltage() is var pump && pump != PumpVoltage.Off)
                    await WritePumpModeAsync(pump);
                if (_settings.GetFanSpeed() is var fan && fan != FanSpeed.Off)
                    await WriteFanModeAsync(fan);
            }

            await WriteRgbModeAsync(_settings.RgbEnabled ? _settings.GetRgbMode() : RgbState.Off, _settings.GetRgbColor());
        }

        #endregion

        #region Smart Mode: pump and fan follow the temperature
        private Timer? _smartModeTimer;
        private int _smartModeTickRunning; // 1 while a tick is in flight; ticks never overlap
        private readonly HydroTemperatureGate _smartModeGate = new();
        private PumpVoltage _smartModeCurrentPump;
        private FanSpeed _smartModeCurrentFan;
        private double _smartModeFilteredTemp;
        private RgbState _smartModeCurrentRgbMode;
        private RgbColor _smartModeCurrentRgbColor;

        /// <summary>
        /// Starts the Smart Mode control loop: every 2 seconds the temperature is read,
        /// passed through the hysteresis gate and looked up on the Smart Mode curve.
        /// Idempotent — calling while already running is a no-op (navigation re-syncs trigger this).
        /// </summary>
        public void StartSmartMode()
        {
            // Already running — don't restart. The HydroUI page calls this on every
            // navigation (IsVisibleChanged → OnConnectionStateChanged), which would reset
            // the hysteresis gate and the EWMA filter, causing unwanted pump/fan speed changes.
            if (_smartModeTimer != null)
                return;

            StopSmartMode();
            _smartModeGate.Reset();

            // Seed the filter with the current reading so the first tick doesn't treat the
            // initial EWMA state as a temperature change.
            _smartModeFilteredTemp = ReadTemperatureForSource(_settings.SmartModeTempSource) ?? HydroSmartCurve.MinTempC;

            // The device's actual speeds are unknown on start, so write the first target unconditionally.
            _ = Task.Run(async () =>
            {
                try
                {
                    if (IsConnected)
                        await ApplySmartModeAsync(_smartModeFilteredTemp, forceWrite: true);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[WaterCooler] Smart mode initial apply error: {ex.Message}");
                }
            });

            _smartModeTimer = new Timer(async _ =>
            {
                if (Interlocked.Exchange(ref _smartModeTickRunning, 1) == 1)
                    return;
                try
                {
                    await SmartModeTick();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[WaterCooler] Smart mode tick error: {ex.Message}");
                }
                finally
                {
                    Volatile.Write(ref _smartModeTickRunning, 0);
                }
            }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

            Debug.WriteLine("[WaterCooler] Smart Mode started");
            SmartModeStateChanged?.Invoke(this, true);
        }

        /// <summary>
        /// Stops the Smart Mode control loop.
        /// </summary>
        public void StopSmartMode()
        {
            var timer = _smartModeTimer;
            _smartModeTimer = null;
            timer?.Dispose();
            _smartModeCurrentRgbMode = default;
            _smartModeCurrentRgbColor = default;
            Debug.WriteLine("[WaterCooler] Smart Mode stopped");
            SmartModeStateChanged?.Invoke(this, false);
        }

        /// <summary>True when Smart Mode is currently running.</summary>
        public bool IsSmartModeActive => _smartModeTimer != null;

        /// <summary>Current pump voltage being applied by Smart Mode (only meaningful when IsSmartModeActive is true).</summary>
        public PumpVoltage SmartModeCurrentPump => _smartModeCurrentPump;

        /// <summary>
        /// Current fan duty being applied by Smart Mode (only meaningful when IsSmartModeActive is true).
        /// The curve sets any percentage, so this may hold a value between the named presets.
        /// </summary>
        public FanSpeed SmartModeCurrentFan => _smartModeCurrentFan;

        private async Task SmartModeTick()
        {
            if (!IsConnected) return;

            double? reading = ReadTemperatureForSource(_settings.SmartModeTempSource);
            if (!reading.HasValue)
                return; // No temperature available — skip this tick

            // EWMA filter (alpha = 0.5) to smooth transient spikes
            _smartModeFilteredTemp = _smartModeFilteredTemp * 0.5 + reading.Value * 0.5;

            await ApplySmartModeAsync(_smartModeFilteredTemp, forceWrite: false);
        }

        /// <summary>
        /// Runs one filtered temperature through the gate and the curve, then writes whatever changed.
        /// </summary>
        private async Task ApplySmartModeAsync(double filteredTempC, bool forceWrite)
        {
            var settings = _settings;
            double actingOnC = _smartModeGate.Update(
                filteredTempC,
                DateTime.UtcNow,
                hysteresisC: Math.Max(0, settings.SmartModeHysteresis),
                dwell: TimeSpan.FromSeconds(Math.Max(0, settings.SmartModeDwellSeconds)));

            var curve = settings.GetSmartModeCurve();
            var target = HydroSmartCurve.Evaluate(curve, actingOnC);

            bool changed = await WriteSmartModeTargetAsync(target, forceWrite);
            if (changed)
                Debug.WriteLine($"[WaterCooler] Smart mode: {filteredTempC:F1}°C (acting on {actingOnC:F1}°C) → pump {target.Pump}, fan {target.FanPercent}%");

            if (settings.SmartModeTemperatureRgb)
                WriteSmartModeRgb(HydroSmartCurve.RgbFor(curve, target.FanPercent));
        }

        /// <summary>Writes the pump and fan parts of <paramref name="target"/> that differ from what was last sent.</summary>
        private async Task<bool> WriteSmartModeTargetAsync(HydroCoolingTarget target, bool forceWrite)
        {
            bool pumpChanged = forceWrite || target.Pump != _smartModeCurrentPump;
            bool fanChanged = forceWrite || target.Fan != _smartModeCurrentFan;

            if (pumpChanged)
            {
                _smartModeCurrentPump = target.Pump;
                if (target.Pump != PumpVoltage.Off)
                    await Cooler.RampPumpAsync(target.Pump);
                else
                    await WritePumpModeAsync(PumpVoltage.Off);
            }

            if (fanChanged)
            {
                _smartModeCurrentFan = target.Fan;
                await WriteFanModeAsync(target.Fan);
            }

            return pumpChanged || fanChanged;
        }

        private void WriteSmartModeRgb(RgbColor color)
        {
            if (_smartModeCurrentRgbMode == RgbState.Static && _smartModeCurrentRgbColor == color)
                return;

            _smartModeCurrentRgbMode = RgbState.Static;
            _smartModeCurrentRgbColor = color;
            Application.Current.Dispatcher.InvokeAsync(async () => await WriteRgbModeAsync(RgbState.Static, color));
        }

        /// <summary>
        /// Reads the current temperature for the configured temperature source.
        /// Returns CPU, GPU, or max of the two depending on settings.
        /// Returns null if no temperature is available.
        /// </summary>
        private double? ReadTemperatureForSource(string tempSource)
        {
            try
            {
                var provider = new FlydigiTemperatureProvider();
                double? temp = tempSource switch
                {
                    "cpu" => provider.GetCpuTemperature(),
                    "gpu" => provider.GetGpuTemperature(),
                    _ => provider.GetMaxTemperature(), // "max" or unknown
                };
                provider.Dispose();
                return temp;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        public void Dispose()
        {
            StopSmartMode();
            _cooler?.Dispose();
        }

        public enum WatercoolerConnectionState
        {
            Connected,
            Disconnected
        }
    }
}
