using System.Diagnostics;
using Microsoft.Extensions.Logging;
using UCU.Contracts;
using UCU.Hardware.Devices;
using UCU.Hardware.Gpu;

namespace UCU.Engine
{
    /// <summary>
    /// Tells when the laptop's GPU power budget (the driver's F7 value) has settled after a
    /// power-mode change. The EC republishes F7 on its own some time after the mode is written,
    /// and a tuner that sets a power cap across that moment fails and stays locked (mVolt+,
    /// 2026-12-23).
    ///
    /// A mode write, or the firmware's own event for one, starts the clock. F7 is read only
    /// while somebody waits. It has settled when it stood still for <see cref="SteadyFor"/>
    /// since its last change and since the last mode write or event. A mode write whose event
    /// never comes counts as done after <see cref="EventGrace"/>.
    ///
    /// Every mode write, event and F7 change is logged with its time after the mode write:
    /// the limits below are estimates until a few startups have been measured.
    /// </summary>
    public sealed class GpuPowerSettle
    {
        internal static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);
        internal static readonly TimeSpan SteadyFor = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan EventGrace = TimeSpan.FromSeconds(10);
        internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(PowerSettleDto.MaxWaitSeconds);

        private readonly INvApiPowerBudget _budget;
        private readonly ILogger<GpuPowerSettle> _log;
        private readonly Func<TimeSpan> _now;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        private readonly object _lock = new();
        private TimeSpan? _modeWrittenAt;
        private TimeSpan? _eventAt;
        private int _newestWait;

        public GpuPowerSettle(INvApiPowerBudget budget, ILogger<GpuPowerSettle> log)
            : this(budget, log, () => Stopwatch.GetElapsedTime(0), Task.Delay)
        {
        }

        internal GpuPowerSettle(
            INvApiPowerBudget budget,
            ILogger<GpuPowerSettle> log,
            Func<TimeSpan> now,
            Func<TimeSpan, CancellationToken, Task> delay)
        {
            _budget = budget;
            _log = log;
            _now = now;
            _delay = delay;
        }

        /// <summary>The engine is about to write the EC's power mode.</summary>
        public void NoteModeWrite(string what)
        {
            lock (_lock)
                _modeWrittenAt = _now();

            _log.LogInformation("[PowerSettle] {What} written", what);
        }

        /// <summary>The firmware raised an event; only the mode one matters here.</summary>
        public void NoteFirmwareEvent(uint code)
        {
            if (code != AcpiFirmwareEvents.ModeStateWritten)
            {
                _log.LogDebug("[PowerSettle] firmware event {Code}", code);
                return;
            }

            TimeSpan now = _now();
            lock (_lock)
                _eventAt = now;

            _log.LogInformation("[PowerSettle] firmware event {Code} (mode state written){After}", code, AfterModeWrite(now));
        }

        /// <summary>Waits for F7 to settle. A newer call ends this one: only the newest apply matters.</summary>
        public async Task<PowerSettleDto> WaitAsync(CancellationToken cancellationToken)
        {
            int wait = Interlocked.Increment(ref _newestWait);
            TimeSpan started = _now();
            TimeSpan changedAt = started;
            GpuPowerBudgetState? last = null;

            while (true)
            {
                GpuPowerBudgetState read = _budget.Read();
                TimeSpan now = _now();

                if (last is null || read.F7Milliwatts != last.F7Milliwatts)
                {
                    changedAt = now;
                    _log.LogInformation("[PowerSettle] F7 {From} -> {To}{After}",
                        last is null ? "(first read)" : Describe(last), Describe(read), AfterModeWrite(now));
                }

                last = read;

                if (wait != Volatile.Read(ref _newestWait))
                    return NotSettled("a newer apply replaced this one");

                if (read.F7Milliwatts is not null && IsQuiet(changedAt, now))
                {
                    _log.LogInformation("[PowerSettle] settled at {F7} after a {Waited:F1} s wait{After}",
                        Describe(read), (now - started).TotalSeconds, AfterModeWrite(now));
                    return new PowerSettleDto { Settled = true };
                }

                if (now - started >= GiveUpAfter)
                {
                    return NotSettled(read.F7Milliwatts is null
                        ? $"the GPU power budget could not be read ({read.Reason})"
                        : $"the GPU power budget did not settle within {GiveUpAfter.TotalSeconds:F0} s");
                }

                await _delay(ReadEvery, cancellationToken).ConfigureAwait(false);
            }
        }

        private bool IsQuiet(TimeSpan changedAt, TimeSpan now)
        {
            lock (_lock)
            {
                bool modeDone = _modeWrittenAt is not { } written || _eventAt >= written || now - written >= EventGrace;
                return modeDone
                    && now - changedAt >= SteadyFor
                    && !(now - _modeWrittenAt < SteadyFor)
                    && !(now - _eventAt < SteadyFor);
            }
        }

        private PowerSettleDto NotSettled(string reason)
        {
            _log.LogInformation("[PowerSettle] not settled: {Reason}", reason);
            return new PowerSettleDto { Reason = reason };
        }

        private static string Describe(GpuPowerBudgetState state) =>
            state.F7Milliwatts is { } f7 ? $"{f7} mW" : $"unreadable ({state.Reason})";

        private string AfterModeWrite(TimeSpan now)
        {
            lock (_lock)
                return _modeWrittenAt is { } written ? $", {(now - written).TotalSeconds:F3} s after the mode write" : "";
        }
    }
}
