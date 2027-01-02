using System;
using System.Runtime.InteropServices;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The CPU's clock and load from Windows' own performance counters, averaged over all cores
    /// since the reading before. Unlike the sensor driver's clock this one is right while the CPU
    /// is throttled, and it costs no call to the engine. Not thread-safe: one owner reads it.
    /// </summary>
    internal sealed class CpuLoadCounter : IDisposable
    {
        private const uint DoubleUncapped = 0x00000200 | 0x00008000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100

        private IntPtr _query;
        private readonly IntPtr _performance;
        private readonly IntPtr _time;

        public CpuLoadCounter()
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
                return;

            if (PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out _performance) != 0 ||
                PdhAddEnglishCounter(_query, @"\Processor Information(_Total)\% Processor Time", IntPtr.Zero, out _time) != 0)
            {
                Dispose();
                return;
            }

            _ = PdhCollectQueryData(_query); // what the first reading compares with
        }

        /// <summary>Clock in MHz and load in percent; zeros when Windows gives no answer.</summary>
        public (int ClockMhz, int LoadPercent) Read()
        {
            if (_query == IntPtr.Zero || CpuFrequencyRange.Current is not { } range || PdhCollectQueryData(_query) != 0)
                return default;

            return Value(_performance) is { } performance && Value(_time) is { } time
                ? ((int)(performance / 100 * range.BaseMhz), (int)Math.Round(time))
                : default;
        }

        public void Dispose()
        {
            if (_query != IntPtr.Zero)
                _ = PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }

        private static double? Value(IntPtr counter) =>
            PdhGetFormattedCounterValue(counter, DoubleUncapped, out _, out CounterValue value) == 0 && value.Status <= 1 ? value.Value : null;

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct CounterValue
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
        private static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out CounterValue value);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
