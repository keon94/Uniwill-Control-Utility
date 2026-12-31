using System;
using System.Buffers.Binary;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>One internal drive now.</summary>
    /// <param name="Volumes">Its drive letters, "C: D:"; empty when it has none.</param>
    /// <param name="Health">Null when the drive is not NVMe or does not answer.</param>
    public sealed record DiskReading(string Model, string Volumes, DiskHealth? Health, DiskLoad Load);

    /// <summary>What a drive moved in bytes per second, and the share of the time it was busy.</summary>
    public readonly record struct DiskLoad(double ReadSpeed, double WriteSpeed, double ActivePercent);

    /// <summary>What an NVMe drive says about itself: its SMART / Health Information log.</summary>
    public sealed record DiskHealth
    {
        public const int LogSize = 512;

        public int Temperature { get; init; }

        /// <summary>The drive has raised a critical warning: spare, temperature, reliability or read-only.</summary>
        public bool HasWarning { get; init; }

        /// <summary>The share of its rated endurance the drive has left, by its own estimate.</summary>
        public int RemainingPercent { get; init; }

        public int SparePercent { get; init; }
        public double WrittenTerabytes { get; init; }
        public double PowerOnHours { get; init; }
        public double UnsafeShutdowns { get; init; }
        public double MediaErrors { get; init; }

        public static DiskHealth Parse(ReadOnlySpan<byte> log)
        {
            const double bytesPerDataUnit = 512_000;
            const int kelvinOffset = 273;

            return new DiskHealth
            {
                HasWarning = log[0] != 0,
                Temperature = BinaryPrimitives.ReadUInt16LittleEndian(log[1..]) - kelvinOffset,
                SparePercent = log[3],
                RemainingPercent = Math.Max(0, 100 - log[5]), // the drive counts on past its rated endurance
                WrittenTerabytes = Counter(log, 48) * bytesPerDataUnit / 1e12,
                PowerOnHours = Counter(log, 128),
                UnsafeShutdowns = Counter(log, 144),
                MediaErrors = Counter(log, 160),
            };
        }

        private static double Counter(ReadOnlySpan<byte> log, int offset) =>
            (double)BinaryPrimitives.ReadUInt128LittleEndian(log[offset..]);
    }
}