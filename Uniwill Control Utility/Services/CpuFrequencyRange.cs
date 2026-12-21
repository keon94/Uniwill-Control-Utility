using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The span the CPU frequency cap can usefully take, read once per run:
    /// <list type="bullet">
    /// <item><see cref="MinMhz"/>, the lowest clock a cap holds: the CPU's CPPC lowest
    /// performance, which Windows logs for each core at boot (Kernel-Processor-Power event 55).
    /// A cap below it runs at it (a 400 MHz cap measured 1,485 MHz on a 9955HX3D whose floor
    /// is 1,475).</item>
    /// <item><see cref="BaseMhz"/>, the base (nominal) clock from the same record. Windows'
    /// Minimum processor state is a share of it, so no floor above it can be held (measured on
    /// a 9955HX3D: 100 % holds 2,500 MHz, its base clock).</item>
    /// <item><see cref="MaxMhz"/>, the boost clock the firmware publishes in its SMBIOS
    /// processor record. AMD's CPPC highest performance is a preferred-core ranking, not a
    /// clock, so it cannot serve here.</item>
    /// </list>
    /// All are readable without elevation.
    /// </summary>
    internal sealed record CpuFrequencyRange(int MinMhz, int BaseMhz, int MaxMhz)
    {
        /// <summary>The Minimum processor state Windows' Balanced plan ships with: no floor of UCU's.</summary>
        public const int NoFloorPercent = 5;

        /// <summary>
        /// The Minimum processor state, in percent of the base clock, that holds the CPU at or
        /// above <paramref name="megahertz"/>; 0 is no floor.
        /// </summary>
        public int MinimumStatePercent(int megahertz) =>
            megahertz <= 0 ? NoFloorPercent : Math.Clamp((int)Math.Ceiling(megahertz * 100.0 / BaseMhz), NoFloorPercent, 100);

        private static readonly Lazy<CpuFrequencyRange?> Machine = new(ReadMachine);

        /// <summary>This machine's range, or null when the firmware publishes no boost clock.</summary>
        public static CpuFrequencyRange? Current => Machine.Value;

        private static CpuFrequencyRange? ReadMachine()
        {
            int max = SmbiosMaxSpeedMhz(ReadSmbios());
            if (max <= 0)
            {
                DiagnosticLogger.LogWarning("[CpuFrequency] SMBIOS publishes no CPU max speed; the frequency cap is not offered");
                return null;
            }

            // Without the boot record, the base clock is a floor every CPU holds.
            (int Lowest, int Nominal)? cppc = CppcClocks();
            int baseMhz = cppc?.Nominal ?? BaseClockMhz();
            int min = cppc?.Lowest ?? baseMhz;
            if (min <= 0 || baseMhz < min || min >= max)
                return null;

            DiagnosticLogger.LogInfo($"[CpuFrequency] range {min}-{max} MHz, base {baseMhz} MHz");
            return new CpuFrequencyRange(min, Math.Min(baseMhz, max), max);
        }

        /// <summary>
        /// The Max Speed of the first processor record (type 4) in a raw SMBIOS table as
        /// <c>GetSystemFirmwareTable('RSMB')</c> returns it, or 0 when there is none.
        /// </summary>
        internal static int SmbiosMaxSpeedMhz(byte[] raw)
        {
            const int Header = 8;        // RawSMBIOSData: 4 version bytes, then the table length
            const int ProcessorType = 4;
            const int MaxSpeedAt = 0x14; // a WORD in MHz, present since SMBIOS 2.0
            const int EndOfTable = 127;

            int at = Header;
            while (at + 4 <= raw.Length)
            {
                int type = raw[at];
                int length = raw[at + 1];
                if (type == EndOfTable || length < 4)
                    return 0;
                if (type == ProcessorType && length > MaxSpeedAt + 1 && at + MaxSpeedAt + 2 <= raw.Length)
                    return BitConverter.ToUInt16(raw, at + MaxSpeedAt);

                // The formatted area is followed by its strings, which end with two zero bytes.
                int next = at + length;
                while (next + 1 < raw.Length && (raw[next] != 0 || raw[next + 1] != 0))
                    next++;
                at = next + 2;
            }

            return 0;
        }

        private static byte[] ReadSmbios()
        {
            const uint Rsmb = 0x52534D42; // 'RSMB'
            try
            {
                uint size = GetSystemFirmwareTable(Rsmb, 0, null, 0);
                if (size == 0)
                    return Array.Empty<byte>();

                var buffer = new byte[size];
                return GetSystemFirmwareTable(Rsmb, 0, buffer, size) == size ? buffer : Array.Empty<byte>();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return Array.Empty<byte>();
            }
        }

        /// <summary>
        /// The highest of the cores' CPPC lowest performance, and their nominal clock, in MHz,
        /// from this boot's record.
        /// </summary>
        private static (int Lowest, int Nominal)? CppcClocks()
        {
            const string Query = "*[System[Provider[@Name='Microsoft-Windows-Kernel-Processor-Power'] and EventID=55]]";
            try
            {
                using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, Query) { ReverseDirection = true });
                int lowest = 0, nominalMhz = 0;
                for (int i = 0; i < Environment.ProcessorCount; i++)
                {
                    using EventRecord? record = reader.ReadEvent();
                    if (record is null)
                        break;

                    var data = XElement.Parse(record.ToXml()).Descendants()
                        .Where(e => e.Name.LocalName == "Data")
                        .ToDictionary(e => (string?)e.Attribute("Name") ?? string.Empty, e => e.Value);
                    if (int.TryParse(data.GetValueOrDefault("NominalFrequency"), out int nominal) &&
                        int.TryParse(data.GetValueOrDefault("MinimumPerformancePercent"), out int percent))
                    {
                        lowest = Math.Max(lowest, nominal * percent / 100);
                        nominalMhz = Math.Max(nominalMhz, nominal);
                    }
                }

                return lowest > 0 ? (lowest, nominalMhz) : null;
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                DiagnosticLogger.LogWarning($"[CpuFrequency] the CPPC boot record could not be read: {ex.Message}");
                return null;
            }
        }

        private static int BaseClockMhz() =>
            Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null) is int mhz ? mhz : 0;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetSystemFirmwareTable(uint provider, uint tableId, byte[]? buffer, uint size);
    }
}
