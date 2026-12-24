using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Uniwill_Control_Utility.Services.Performance
{
    /// <summary>The readings UCU, which does not run as administrator, only gets from HWiNFO64. 0 = it does not have that one here.</summary>
    internal sealed record HwInfoMetrics
    {
        public double CpuVrmTemperature { get; init; }
        public double CpuVoltage { get; init; }
        public double CpuCurrent { get; init; }
        public double CpuPeakCurrent { get; init; }
        public double GpuHotSpotTemperature { get; init; }
        public double GpuInputCurrent { get; init; }
    }

    /// <summary>
    /// Reads HWiNFO64's shared memory, which exists while it runs with Shared Memory Support on
    /// (the free version switches that off after 12 hours).
    /// </summary>
    internal static class HwInfoReader
    {
        private const string SharedMemoryName = @"Global\HWiNFO_SENS_SM2";
        private const uint ValidSignature = 0x53695748; // 'HWiS'; 'DEAD' once the support is off

        private const uint TemperatureType = 1;
        private const uint VoltageType = 2;
        private const uint CurrentType = 4;
        private const int LabelLength = 128;
        private const int ReadingBytes = 292; // through the value, all this reader needs
        private const int MaxReadings = 8192;

        // HWiNFO64 itself polls every 2 s by default.
        private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(30);

        private static readonly object _lock = new();
        private static HwInfoMetrics? _latest;
        private static DateTime _readUtc;

        /// <summary>The current readings, null while HWiNFO64 does not share any.</summary>
        public static HwInfoMetrics? Latest
        {
            get
            {
                lock (_lock)
                {
                    DateTime now = DateTime.UtcNow;
                    if (now - _readUtc >= ReadInterval)
                    {
                        _latest = Read(now);
                        _readUtc = now;
                    }
                    return _latest;
                }
            }
        }

        // Opened for each read: a mapping kept open would outlive HWiNFO64, with its last values.
        private static HwInfoMetrics? Read(DateTime nowUtc)
        {
            try
            {
                using MemoryMappedFile file = MemoryMappedFile.OpenExisting(SharedMemoryName, MemoryMappedFileRights.Read);
                using MemoryMappedViewAccessor view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                return Parse(view, nowUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        /// <summary>The accessor checks every offset against the view, so a torn header throws instead of faulting.</summary>
        internal static HwInfoMetrics? Parse(UnmanagedMemoryAccessor view, DateTime nowUtc)
        {
            if (view.ReadUInt32(0) != ValidSignature ||
                nowUtc - DateTimeOffset.FromUnixTimeSeconds(view.ReadInt64(12)).UtcDateTime > StaleAfter)
                return null;

            uint offset = view.ReadUInt32(32), size = view.ReadUInt32(36), count = view.ReadUInt32(40);
            if (size < ReadingBytes || count > MaxReadings)
                return null;

            double vrm = 0, voltage = 0, current = 0, peak = 0, hotSpot = 0, gpuWatts = 0, gpuVolts = 0;
            for (uint i = 0; i < count; i++)
            {
                long at = offset + (long)i * size;
                uint type = view.ReadUInt32(at);
                if (type == 0)
                    continue;

                string label = ReadLabel(view, at + 12);
                double value = view.ReadDouble(at + 284);
                if (!double.IsFinite(value))
                    continue;

                if (type == TemperatureType && label.Contains("VRM") && !label.StartsWith("GPU"))
                    vrm = Math.Max(vrm, value);
                else if (type == VoltageType && (label.StartsWith("CPU VDDCR_VDD Voltage") || label.StartsWith("CPU Core Voltage")))
                    voltage = value;
                else if (type == CurrentType && label.StartsWith("CPU Core Current"))
                    current = value;
                else if (type == CurrentType && label == "CPU EDC")
                    peak = value;
                else if (label == "GPU Hot Spot Temperature")
                    hotSpot = value;
                else if (label == "GPU 12VHPWR Power")
                    gpuWatts = value;
                else if (label == "GPU 12VHPWR Voltage")
                    gpuVolts = value;
            }

            return new HwInfoMetrics
            {
                CpuVrmTemperature = vrm,
                CpuVoltage = voltage,
                CpuCurrent = current,
                CpuPeakCurrent = peak,
                GpuHotSpotTemperature = hotSpot,
                GpuInputCurrent = gpuVolts > 1 ? gpuWatts / gpuVolts : 0,
            };
        }

        /// <summary>HWiNFO64's own label, which stays English and ignores renames.</summary>
        private static string ReadLabel(UnmanagedMemoryAccessor view, long at)
        {
            var bytes = new byte[LabelLength];
            view.ReadArray(at, bytes, 0, bytes.Length);
            int end = Array.IndexOf(bytes, (byte)0);
            return Encoding.Latin1.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
    }
}
