using System;

namespace Uniwill_Control_Utility.Services.Hydro
{
    /// <summary>
    /// Decides which temperature Smart Mode reacts to.
    /// <list type="bullet">
    /// <item>A rise is followed at once, so cooling never lags a load.</item>
    /// <item>A fall is accepted only after the reading has stayed at least the hysteresis
    /// below the current value for the whole dwell time; any reading back inside the band
    /// restarts the wait. Each accepted fall drops to the reading at that moment, so after
    /// a load the cooler steps down one dwell period at a time instead of chasing every dip
    /// or never leaving boost.</item>
    /// </list>
    /// </summary>
    public sealed class HydroTemperatureGate
    {
        private DateTime? _fallStartedAt;

        /// <summary>The temperature Smart Mode currently acts on; null before the first reading.</summary>
        public double? Current { get; private set; }

        public double Update(double readingC, DateTime now, double hysteresisC, TimeSpan dwell)
        {
            if (Current is not double current || readingC >= current)
                return Follow(readingC);

            if (current - readingC < hysteresisC)
            {
                _fallStartedAt = null;
                return current;
            }

            _fallStartedAt ??= now;
            return now - _fallStartedAt.Value >= dwell ? Follow(readingC) : current;
        }

        public void Reset()
        {
            Current = null;
            _fallStartedAt = null;
        }

        private double Follow(double readingC)
        {
            Current = readingC;
            _fallStartedAt = null;
            return readingC;
        }
    }
}
