using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenChassis.Contracts;
using OpenChassis.Hardware.Gpu;

namespace OpenChassis.Engine
{
    /// <summary>
    /// Tells when the laptop's GPU power budget (the driver's F7 value) has settled after a
    /// power-mode change. The EC can republish F7 on its own after the mode is written, and a
    /// tuner whose power cap write meets a moving F7 fails and stays locked (mVolt+, 2026-12-23).
    ///
    /// F7 is read only while somebody waits. It has settled when it stood still for
    /// <see cref="SteadyFor"/> and the last mode write is <see cref="AfterModeWrite"/> old.
    ///
    /// Every mode write and F7 change is logged with its time after the mode write: the limits
    /// below are estimates. At the first measured startup F7 did not move at all.
    /// </summary>
    public sealed class GpuPowerSettle
    {
        internal static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);
        internal static readonly TimeSpan SteadyFor = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan AfterModeWrite = TimeSpan.FromSeconds(10);
        internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(PowerSettleDto.MaxWaitSeconds);

        private readonly INvApiPowerBudget _budget;
        private readonly ILogger<GpuPowerSettle> _log;
        private readonly Func<TimeSpan> _now;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        private readonly object _lock = new();
        private TimeSpan? _modeWrittenAt;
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
                        last is null ? "(first read)" : Describe(last), Describe(read), SinceModeWrite(now));
                }

                last = read;

                if (wait != Volatile.Read(ref _newestWait))
                    return NotSettled("a newer apply replaced this one");

                if (read.F7Milliwatts is not null && IsQuiet(changedAt, now))
                {
                    _log.LogInformation("[PowerSettle] settled at {F7} after a {Waited:F1} s wait{After}",
                        Describe(read), (now - started).TotalSeconds, SinceModeWrite(now));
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
                return now - changedAt >= SteadyFor && !(now - _modeWrittenAt < AfterModeWrite);
        }

        private PowerSettleDto NotSettled(string reason)
        {
            _log.LogInformation("[PowerSettle] not settled: {Reason}", reason);
            return new PowerSettleDto { Reason = reason };
        }

        private static string Describe(GpuPowerBudgetState state) =>
            state.F7Milliwatts is { } f7 ? $"{f7} mW" : $"unreadable ({state.Reason})";

        private string SinceModeWrite(TimeSpan now)
        {
            lock (_lock)
                return _modeWrittenAt is { } written ? $", {(now - written).TotalSeconds:F3} s after the mode write" : "";
        }
    }
}
