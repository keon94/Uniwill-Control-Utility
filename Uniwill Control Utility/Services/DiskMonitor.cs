using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32.SafeHandles;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Reads the internal drives through Windows' own storage queries. Those take a handle without
    /// any access rights, so this needs neither administrator rights nor a sensor driver, and it
    /// stays clear of LibreHardwareMonitor's SMART pass, which can park for 21 s.
    /// Read it from one background thread at a time: a storage filter can still hold a query up.
    /// </summary>
    public sealed class DiskMonitor
    {
        private const int MaxDrives = 16;

        /// <summary>Health moves slowly, and asking for it reaches the drive; the load counters are Windows' own.</summary>
        private static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(10);

        /// <summary>Counters older than this belong to an earlier visit of the page, not to the load now.</summary>
        private static readonly TimeSpan LoadWindow = TimeSpan.FromSeconds(5);

        private readonly Dictionary<int, DiskCounters> _lastCounters = new();
        private IReadOnlyList<Drive> _drives = Array.Empty<Drive>();
        private DateTime _drivesReadAt;

        private sealed record Drive(int Number, string Model, string Volumes, DiskHealth? Health);

        public IReadOnlyList<DiskReading> Read()
        {
            if (DateTime.UtcNow - _drivesReadAt >= HealthInterval)
            {
                _drives = ReadDrives();
                _drivesReadAt = DateTime.UtcNow;
            }
            return _drives.Select(d => new DiskReading(d.Model, d.Volumes, d.Health, ReadLoad(d.Number))).ToArray();
        }

        private static List<Drive> ReadDrives()
        {
            ILookup<int, string> volumes = ReadVolumes();
            var drives = new List<Drive>();
            for (int number = 0; number < MaxDrives; number++)
            {
                using SafeFileHandle handle = StorageQuery.OpenDrive(number);
                if (!handle.IsInvalid && StorageQuery.ReadInternalModel(handle) is { } model)
                    drives.Add(new Drive(number, model, string.Join(" ", volumes[number]), StorageQuery.ReadHealth(handle)));
            }
            return drives;
        }

        /// <summary>The drive letters by the number of the drive they are on.</summary>
        private static ILookup<int, string> ReadVolumes() =>
            DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed)
                .Select(d => d.Name.TrimEnd('\\'))
                .ToLookup(letter =>
                {
                    using SafeFileHandle handle = StorageQuery.OpenVolume(letter);
                    return StorageQuery.ReadDriveNumber(handle);
                });

        private DiskLoad ReadLoad(int number)
        {
            using SafeFileHandle handle = StorageQuery.OpenDrive(number);
            if (StorageQuery.ReadCounters(handle) is not { } now)
                return default;

            bool known = _lastCounters.TryGetValue(number, out DiskCounters last);
            _lastCounters[number] = now;
            return known ? LoadBetween(last, now) : default;
        }

        internal static DiskLoad LoadBetween(DiskCounters last, DiskCounters now)
        {
            long ticks = now.QueryTime - last.QueryTime;
            if (ticks <= 0 || ticks > LoadWindow.Ticks || now.BytesRead < last.BytesRead || now.BytesWritten < last.BytesWritten)
                return default;

            double seconds = (double)ticks / TimeSpan.TicksPerSecond;
            return new DiskLoad(
                (now.BytesRead - last.BytesRead) / seconds,
                (now.BytesWritten - last.BytesWritten) / seconds,
                Math.Clamp(100 - 100d * (now.IdleTime - last.IdleTime) / ticks, 0, 100));
        }
    }
}