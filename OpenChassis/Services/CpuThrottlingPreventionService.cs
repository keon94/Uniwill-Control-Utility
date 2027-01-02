using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Serilog;
using OpenChassis.Contracts.Capabilities;
using OpenChassis.Contracts;
using OpenChassis.Core.Supervision;
using OpenChassis.Properties;

namespace OpenChassis.Services
{
    /// <summary>The CPU limits a preset or a game put in force, and how far each may be raised for a while.</summary>
    internal sealed record CpuLimitsInForce(int SustainedWatts, int BoostWatts, int TjMaxCelsius, int MaxSustainedWatts, int MaxTjMaxCelsius);

    /// <summary>
    /// What runs in place of the preset's own limits, and what comes next. <paramref name="NextFanDuty"/>
    /// is the CPU fan's speed after that move, in percent; null when not known.
    /// </summary>
    public sealed record CpuRaisedStatus(CpuRelief Normal, CpuRelief Now, CpuChokeOutlook? Outlook = null, int? NextFanDuty = null);

    /// <summary>
    /// CPU Throttling Prevention: while the CPU is choked at a limit, raises that limit step by step,
    /// and against heat runs the CPU fan faster too, and takes it all back once the clock holds.
    /// <see cref="CpuChokeGuard"/> decides; this samples and writes. Off by default, AMD only.
    ///
    /// It samples each second, but only while it can act: switched on (for battery too, if on it), and
    /// with a preset's own limits in force. The first look is a Windows counter. Temperature and power
    /// are read only while the clock is low or something is raised.
    ///
    /// Whoever writes CPU limits owns them: the preset pipeline takes them back first
    /// (<see cref="ReleaseAsync"/>) and hands over the new ones (<see cref="Watch"/>). The
    /// thermal failsafe pauses it. Plugging in or out puts them back too: on battery the power
    /// limit is never raised.
    /// </summary>
    public sealed class CpuThrottlingPreventionService : BackgroundService
    {
        private static readonly TimeSpan SampleTime = TimeSpan.FromSeconds(1);

        private readonly IAmdSmuCapability _smu;
        private readonly IPowerCapability _power;
        private readonly RaisedFanCapability _fan;
        private readonly IEcCpuTemperatureSource _temperature;
        private readonly IEcEngineMetricsSource _metrics;
        private readonly PowerSourceMonitor _powerSource;

        private readonly SemaphoreSlim _gate = new(1, 1); // one writer of limits at a time
        private readonly SemaphoreSlim _wake = new(0);

        private CpuLimitsInForce? _limits;
        private CpuChokeGuard? _guard;
        private bool _guardIsForBattery;
        private volatile bool _paused;

        public CpuThrottlingPreventionService(
            IAmdSmuCapability smu,
            IPowerCapability power,
            RaisedFanCapability fan,
            IEcCpuTemperatureSource temperature,
            IEcEngineMetricsSource metrics,
            PowerSourceMonitor powerSource)
        {
            (_smu, _power, _fan, _temperature, _metrics, _powerSource) = (smu, power, fan, temperature, metrics, powerSource);
        }

        /// <summary>A test's way to unplug the laptop.</summary>
        internal Func<bool> IsOnBattery { get; set; } = PowerSource.IsOnBattery;

        /// <summary>Null while the preset's own limits run.</summary>
        public CpuRaisedStatus? Raised { get; private set; }

        /// <summary>Raised on a pool thread when <see cref="Raised"/> changes: each second while it is not null.</summary>
        public event EventHandler? RaisedChanged;

        /// <summary>Puts the preset's own limits back and stops watching them, before others are written.</summary>
        public async Task ReleaseAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await GoBackToNormalAsync("new limits are coming").ConfigureAwait(false);
                _limits = null;
                _guard = null;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>These limits were just written and are in force.</summary>
        internal void Watch(CpuLimitsInForce limits)
        {
            _gate.Wait();
            try
            {
                _limits = limits;
                _guard = GuardFor(limits);
            }
            finally
            {
                _gate.Release();
            }

            Wake();
        }

        /// <summary>The thermal failsafe takes over: back to normal, and hands off until <see cref="Resume"/>.</summary>
        public async Task PauseAsync()
        {
            _paused = true;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await GoBackToNormalAsync("the thermal failsafe takes over").ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Resume()
        {
            _paused = false;
            Wake();
        }

        private bool CanAct => Settings.Default.CpuThrottlingPrevention && !_paused && _guard is not null
            && (Settings.Default.CpuThrottlingOnBattery || !IsOnBattery());

        private static CpuChokeOptions Options
        {
            get
            {
                Settings s = Settings.Default;
                return new CpuChokeOptions(
                    s.CpuThrottlingClockMhz, s.CpuThrottlingStepWatts, s.CpuThrottlingStepCelsius,
                    s.CpuThrottlingStepFanPercent, MaxFanPercent: 0, s.CpuThrottlingFanFirst,
                    TimeSpan.FromSeconds(s.CpuThrottlingStepSeconds), TimeSpan.FromSeconds(s.CpuThrottlingHoldSeconds), s.CpuThrottlingLongestHoldFactor);
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Settings.Default.PropertyChanged += OnSettingChanged;
            _powerSource.Changed += OnPowerSourceChanged;
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    if (CanAct)
                    {
                        await SampleWhileItCanActAsync(stoppingToken).ConfigureAwait(false);
                        continue;
                    }

                    await GoBackToNormalGatedAsync().ConfigureAwait(false);
                    await _wake.WaitAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // The app closes; App.OnExit puts the limits back.
            }
            finally
            {
                Settings.Default.PropertyChanged -= OnSettingChanged;
                _powerSource.Changed -= OnPowerSourceChanged;
            }
        }

        private async Task SampleWhileItCanActAsync(CancellationToken stoppingToken)
        {
            using var counter = new CpuLoadCounter();
            while (CanAct)
            {
                await Task.Delay(SampleTime, stoppingToken).ConfigureAwait(false);
                try
                {
                    await TakeSampleAsync(counter).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Warning(ex, "[CpuChoke] sample failed");
                }
            }
        }

        private async Task TakeSampleAsync(CpuLoadCounter counter)
        {
            CpuChokeOptions options = Options;
            (int clock, int load) = counter.Read();
            var sample = new CpuLoadSample(clock, load, 0, 0);
            if (Raised is not null || CpuChokeGuard.IsCollapsed(clock, load, options))
            {
                sample = sample with { TemperatureCelsius = _temperature.ReadCpuTemperature(), PowerWatts = _metrics.ReadEngineMetrics().CpuPowerWatts };
                options = options with { MaxFanPercent = _fan.CpuHeadroomAt(sample.TemperatureCelsius) };
            }

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await FollowPowerSourceAsync().ConfigureAwait(false);
                if (!CanAct || _guard is not { } guard)
                    return;

                CpuRelief before = guard.Current;
                if (guard.Advance(sample, options, DateTime.UtcNow))
                {
                    string why = CpuChokeGuard.IsCollapsed(clock, load, options)
                        ? $"{clock} MHz at {load} % load, {sample.TemperatureCelsius} °C, {sample.PowerWatts} W"
                        : $"{clock} MHz, the clock holds";
                    await WriteAsync(before, guard, why).ConfigureAwait(false);
                }

                Report(guard, sample.TemperatureCelsius);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Starts over from the preset's own limits when the charger came or went.</summary>
        private async Task FollowPowerSourceAsync()
        {
            if (_limits is not { } limits || _guardIsForBattery == IsOnBattery())
                return;

            await GoBackToNormalAsync("the power source changed").ConfigureAwait(false);
            _guard = GuardFor(limits);
        }

        private async Task GoBackToNormalGatedAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await GoBackToNormalAsync("switched off or on battery").ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task GoBackToNormalAsync(string why)
        {
            if (_guard is not { IsRaised: true } raised || _limits is not { } limits)
                return;

            _guard = GuardFor(limits);
            await WriteAsync(raised.Current, _guard, why).ConfigureAwait(false);
            Report(_guard, celsius: 0);
        }

        private CpuChokeGuard GuardFor(CpuLimitsInForce limits)
        {
            _guardIsForBattery = IsOnBattery();
            int maxWatts = _guardIsForBattery ? limits.SustainedWatts : limits.MaxSustainedWatts;
            return new CpuChokeGuard(limits.SustainedWatts, limits.TjMaxCelsius, maxWatts, limits.MaxTjMaxCelsius);
        }

        /// <summary>Writes what differs. One part that fails does not keep the others from being written.</summary>
        private async Task WriteAsync(CpuRelief before, CpuChokeGuard guard, string why)
        {
            CpuRelief now = guard.Current;
            Log.Information("[CpuChoke] {Why}: sustained {Watts} W, TjMax {TjMax} °C, CPU fan +{Fan} %",
                why, now.SustainedWatts, now.TjMaxCelsius, now.FanPercent);

            if (now.TjMaxCelsius != before.TjMaxCelsius)
                await TryAsync("TjMax", () => WriteTjMaxAsync(now.TjMaxCelsius)).ConfigureAwait(false);
            if (now.SustainedWatts != before.SustainedWatts)
                await TryAsync("power limits", () => WritePowerAsync(now.SustainedWatts)).ConfigureAwait(false);
            if (now.FanPercent != before.FanPercent)
                await TryAsync("CPU fan", () => _fan.SetCpuIncreaseAsync(now.FanPercent)).ConfigureAwait(false);
        }

        private void Report(CpuChokeGuard guard, int celsius)
        {
            if (!guard.IsRaised && Raised is null)
                return;

            int? nextFanDuty = guard.Outlook is { } outlook && celsius > 0 ? _fan.CpuDutyAt(celsius, outlook.Next.FanPercent) : null;
            Raised = guard.IsRaised ? new CpuRaisedStatus(guard.Normal, guard.Current, guard.Outlook, nextFanDuty) : null;
            RaisedChanged?.Invoke(this, EventArgs.Empty);
        }

        private async Task WriteTjMaxAsync(int celsius)
        {
            await SmuAsync("tctl-temp", celsius).ConfigureAwait(false);
            await SmuAsync("cHTC-temp", celsius).ConfigureAwait(false);
        }

        private async Task WritePowerAsync(int sustainedWatts)
        {
            int boostWatts = Math.Max(_limits!.BoostWatts, sustainedWatts);
            await SmuAsync("slow-limit", sustainedWatts * 1000).ConfigureAwait(false);
            await SmuAsync("fast-limit", boostWatts * 1000).ConfigureAwait(false);

            if (!ThisLaptop.Supports(LaptopFeatures.CpuPower))
                return;

            // Noted first, so the power guardian never sees the new pair as someone else's.
            PowerContractStore.NoteCpuApplied(sustainedWatts, boostWatts);
            await _power.ApplyCpuPowerLimitsAsync(sustainedWatts, boostWatts).ConfigureAwait(false);
        }

        private async Task SmuAsync(string command, int value)
        {
            const int Ok = 0x01;
            int status = await _smu.ExecuteCommandAsync(command, (uint)value).ConfigureAwait(false);
            if (status != Ok)
                Log.Warning("[CpuChoke] the CPU refused {Command} {Value}: 0x{Status:X}", command, value, status);
        }

        private static async Task TryAsync(string what, Func<Task> write)
        {
            try
            {
                await write().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning("[CpuChoke] {What} not written: {Message}", what, ex.Message);
            }
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Settings.CpuThrottlingPrevention) or nameof(Settings.CpuThrottlingOnBattery))
                Wake();
        }

        private void OnPowerSourceChanged(object? sender, PowerSourceChange e)
        {
            if (e.IsLineEdge)
                Wake();
        }

        private void Wake()
        {
            if (_wake.CurrentCount == 0)
                _wake.Release();
        }
    }
}
