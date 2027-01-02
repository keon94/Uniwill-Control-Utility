using System;
using System.Collections.Generic;
using System.Linq;

namespace UCU.Core.Supervision
{
    /// <summary>
    /// What a choked CPU is helped with: its two limits, and how much faster than its curve the
    /// CPU fan runs, in points of duty.
    /// </summary>
    public readonly record struct CpuRelief(int SustainedWatts, int TjMaxCelsius, int FanPercent = 0);

    /// <summary>What the CPU does right now. A reading that is not known is 0.</summary>
    public readonly record struct CpuLoadSample(int ClockMhz, int LoadPercent, int TemperatureCelsius, int PowerWatts);

    /// <summary>
    /// When the CPU counts as choked, and how the relief moves. <paramref name="MaxFanPercent"/> is
    /// the room the fan has at the temperature of the sample; <paramref name="FanFirst"/> uses it
    /// before TjMax goes up, instead of after.
    /// </summary>
    public sealed record CpuChokeOptions(
        int ClockMhz, int StepWatts, int StepCelsius, int StepFanPercent, int MaxFanPercent, bool FanFirst,
        TimeSpan StepTime, TimeSpan HoldTime);

    /// <summary>Choked; healthy, but the hold time still runs; or on the way back to normal.</summary>
    public enum CpuChokePhase { Throttling, Stabilizing, CoolingOff }

    /// <summary>
    /// The next move if the phase lasts: to <paramref name="Next"/>, which is the relief of now when
    /// there is no room left, in <paramref name="DueIn"/>. With <paramref name="IsTooHot"/> it waits
    /// until the CPU is cooler than the next TjMax.
    /// </summary>
    public sealed record CpuChokeOutlook(CpuChokePhase Phase, CpuRelief Next, TimeSpan DueIn, bool IsTooHot = false);

    /// <summary>
    /// Lifts a CPU choke. A CPU held above its TjMax, or on too small a power limit, falls to a
    /// fraction of its base clock (0.6 GHz on a 9955HX3D) instead of slowing a little. While the
    /// clock is collapsed at a limit, that limit goes up step by step, no further than its maximum.
    /// Against heat there are two means, TjMax and the CPU fan: the second starts when the first is
    /// used up. Once the clock has held for the hold time, everything goes back down step by step,
    /// the second means first. A step down that brings the collapse back is undone, and the next try
    /// waits twice as long. TjMax does not go below a temperature the CPU still has: that would only
    /// choke it again.
    ///
    /// Being at a limit is normal under load, so it never counts on its own. Nor does one second: the
    /// CPU is choked when it was for more than half of the last step time, so a clock that jumps
    /// around still gets help, and a short dip undoes nothing.
    ///
    /// Pure: the caller samples once a second, and writes what this returns.
    /// </summary>
    public sealed class CpuChokeGuard
    {
        /// <summary>Below this the CPU has next to nothing to do, and a low clock is idling.</summary>
        private const int MinLoadPercent = 10;

        /// <summary>Package power swings around its limit, so this close counts as on it.</summary>
        private const int PowerMarginWatts = 3;

        private static readonly TimeSpan LongestHold = TimeSpan.FromMinutes(10);

        private readonly int _maxWatts;
        private readonly int _maxTjMax;

        private readonly Queue<(DateTime At, bool Choked, int Celsius)> _recent = new(); // the last step time
        private bool _isChoked;
        private (bool TooHot, bool AtPower) _cause; // of the last choked second
        private DateTime _lastChoked;
        private DateTime _lastStep;
        private bool _lastStepWasDown;
        private TimeSpan _hold;

        /// <summary>A maximum at or below its normal limit leaves that limit alone.</summary>
        public CpuChokeGuard(int sustainedWatts, int tjMaxCelsius, int maxSustainedWatts, int maxTjMaxCelsius)
        {
            Normal = Current = new CpuRelief(sustainedWatts, tjMaxCelsius);
            _maxWatts = Math.Max(sustainedWatts, maxSustainedWatts);
            _maxTjMax = Math.Max(tjMaxCelsius, maxTjMaxCelsius);
        }

        /// <summary>The preset's own limits, and the fan on its curve.</summary>
        public CpuRelief Normal { get; }

        /// <summary>What should be in force.</summary>
        public CpuRelief Current { get; private set; }

        public bool IsRaised => Current != Normal;

        /// <summary>What comes next, as of the last sample; null while there is nothing to do.</summary>
        public CpuChokeOutlook? Outlook { get; private set; }

        /// <summary>Whether a clock this low, at this load, can be a choke at all.</summary>
        public static bool IsCollapsed(int clockMhz, int loadPercent, CpuChokeOptions options) =>
            clockMhz > 0 && clockMhz < options.ClockMhz && loadPercent >= MinLoadPercent;

        /// <summary>
        /// Takes one sample and moves <see cref="Current"/> if it is time to. True when it moved.
        /// An unknown reading counts as no choke, so a lost sensor leads back to normal.
        /// </summary>
        public bool Advance(CpuLoadSample sample, CpuChokeOptions options, DateTime now)
        {
            bool moved = MoveIfDue(sample, options, now);
            Outlook = LookAhead(options, now);
            return moved;
        }

        private CpuChokeOutlook? LookAhead(CpuChokeOptions options, DateTime now)
        {
            if (_isChoked)
                return new CpuChokeOutlook(CpuChokePhase.Throttling, StepUp(options), _lastStep + options.StepTime - now);
            if (!IsRaised)
                return null;

            CpuChokePhase phase = IsOnTheWayDown ? CpuChokePhase.CoolingOff : CpuChokePhase.Stabilizing;
            CpuRelief next = StepDown(options);
            bool isTooHot = next == Current;
            return new CpuChokeOutlook(phase, isTooHot ? Current with { TjMaxCelsius = LowerTjMax(options) } : next, NextStepDown(options) - now, isTooHot);
        }

        private bool MoveIfDue(CpuLoadSample sample, CpuChokeOptions options, DateTime now)
        {
            bool collapsed = IsCollapsed(sample.ClockMhz, sample.LoadPercent, options);
            bool tooHot = collapsed && sample.TemperatureCelsius >= Current.TjMaxCelsius;
            bool atPower = collapsed && sample.PowerWatts >= Current.SustainedWatts - PowerMarginWatts;

            bool chokedNow = tooHot || atPower;
            if (chokedNow)
                _cause = (tooHot, atPower);
            bool wasChoked = _isChoked;
            _isChoked = IsTrend(chokedNow, sample.TemperatureCelsius, options.StepTime, now);
            if (_isChoked)
                _lastChoked = now;
            if (chokedNow != _isChoked)
                return false; // one second against the trend
            if (!_isChoked)
                return IsRaised && now >= NextStepDown(options) && MoveTo(StepDown(options), down: true, now);

            bool stepDownFailed = !wasChoked && _lastStepWasDown && now - _lastStep < _hold;
            if (!wasChoked)
                _hold = stepDownFailed ? Shorter(_hold * 2, LongestHold) : options.HoldTime;
            return (stepDownFailed || now - _lastStep >= options.StepTime) && MoveTo(StepUp(options), down: false, now);
        }

        /// <summary>Whether more than half of the last <paramref name="window"/> was choked, at one sample a second.</summary>
        private bool IsTrend(bool chokedNow, int celsius, TimeSpan window, DateTime now)
        {
            _recent.Enqueue((now, chokedNow, celsius));
            while (now - _recent.Peek().At >= window && _recent.Count > 1)
                _recent.Dequeue();
            return _recent.Count(sample => sample.Choked) > window.TotalSeconds / 2;
        }

        private bool IsOnTheWayDown => _lastStepWasDown && _lastChoked <= _lastStep;

        private DateTime NextStepDown(CpuChokeOptions options) => IsOnTheWayDown
            ? _lastStep + options.StepTime
            : (_lastStep > _lastChoked ? _lastStep : _lastChoked) + _hold;

        private CpuRelief StepUp(CpuChokeOptions options)
        {
            CpuRelief next = Current;
            if (_cause.AtPower)
                next = next with { SustainedWatts = Math.Min(next.SustainedWatts + options.StepWatts, _maxWatts) };
            if (!_cause.TooHot)
                return next;

            int tjMax = Math.Min(next.TjMaxCelsius + options.StepCelsius, _maxTjMax);
            int fan = Math.Max(next.FanPercent, Math.Min(next.FanPercent + options.StepFanPercent, options.MaxFanPercent));
            bool useFan = fan > next.FanPercent && (options.FanFirst || tjMax == next.TjMaxCelsius);
            return useFan ? next with { FanPercent = fan } : next with { TjMaxCelsius = tjMax };
        }

        private int LowerTjMax(CpuChokeOptions options) => Math.Max(Current.TjMaxCelsius - options.StepCelsius, Normal.TjMaxCelsius);

        /// <summary>The relief of now while only TjMax is left to lower and the CPU is too hot for it.</summary>
        private CpuRelief StepDown(CpuChokeOptions options)
        {
            CpuRelief next = Current with { SustainedWatts = Math.Max(Current.SustainedWatts - options.StepWatts, Normal.SustainedWatts) };
            bool tjMaxIsRaised = Current.TjMaxCelsius > Normal.TjMaxCelsius;
            if (Current.FanPercent > 0 && !(options.FanFirst && tjMaxIsRaised))
                return next with { FanPercent = options.StepFanPercent > 0 ? Math.Max(Current.FanPercent - options.StepFanPercent, 0) : 0 };

            int tjMax = LowerTjMax(options);
            return _recent.All(sample => sample.Celsius < tjMax) ? next with { TjMaxCelsius = tjMax } : next;
        }

        private bool MoveTo(CpuRelief next, bool down, DateTime now)
        {
            if (next == Current)
                return false;

            (Current, _lastStep, _lastStepWasDown) = (next, now, down);
            return true;
        }

        private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a < b ? a : b;
    }
}
