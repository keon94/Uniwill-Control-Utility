using System;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Starts UCU conservatively after Windows went down uncleanly (a bugcheck, a hang
    /// reset or a power cut): the startup restore applies Office (Default) instead of the
    /// saved preset, and Adaptive Mode tunes for no game until the user picks another preset.
    /// A tuned preset (a Curve Optimizer undervolt, raised limits) is the likeliest cause of a crash, and
    /// re-applying it at every boot turns one crash into a boot loop (2026-12-10).
    ///
    /// The signal is Windows' own: Kernel-Power event 41, which this boot logs when the
    /// previous one did not shut down cleanly. Each such event is handled once, so a
    /// relaunch later in the same boot keeps whatever preset the owner picked since.
    /// </summary>
    internal static class CrashRecovery
    {
        /// <summary>The preset the startup restore falls back to.</summary>
        public static readonly string SafePresetKey = PowerProfileKey.ForDefault(PresetCategory.Office);

        // Kernel-Power 41 logged since this boot started (with a minute's slack for the
        // event's own timestamp); the boot time comes from the tick count.
        private const string UncleanBootQuery =
            "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= {0}]]]";

        private static string HandledFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU", "crash_recovery_handled.txt");

        private static bool _recovering;

        /// <summary>True once <see cref="Begin"/> found a crash to recover from, until another preset is picked.</summary>
        public static bool Active => _recovering && Settings.Default.presetProfile == SafePresetKey;

        /// <summary>
        /// Decides, once per app start, whether this start recovers from a crash; marks the
        /// crash handled when it does.
        /// </summary>
        public static bool Begin()
        {
            long? crash = UncleanBootRecordId();
            if (!ShouldRecover(crash, HandledRecordId()))
                return false;

            MarkHandled(crash!.Value);
            _recovering = true;
            return true;
        }

        /// <summary>Recover when this boot logged an unclean shutdown that no earlier start handled.</summary>
        internal static bool ShouldRecover(long? uncleanBootRecordId, long? handledRecordId) =>
            uncleanBootRecordId is long id && id != handledRecordId;

        private static long? UncleanBootRecordId()
        {
            try
            {
                long sinceBootMs = Environment.TickCount64 + (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
                var query = new EventLogQuery("System", PathType.LogName, string.Format(UncleanBootQuery, sinceBootMs))
                {
                    ReverseDirection = true,
                };
                using var reader = new EventLogReader(query);
                using EventRecord? latest = reader.ReadEvent();
                return latest?.RecordId;
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
            {
                DiagnosticLogger.LogWarning($"[CrashRecovery] the System log could not be read: {ex.Message}");
                return null;
            }
        }

        private static long? HandledRecordId()
        {
            try
            {
                return File.Exists(HandledFile) && long.TryParse(File.ReadAllText(HandledFile).Trim(), out long id) ? id : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static void MarkHandled(long recordId)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HandledFile)!);
                File.WriteAllText(HandledFile, recordId.ToString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Recovering again on the next start is the safe side of this failure.
                DiagnosticLogger.LogWarning($"[CrashRecovery] could not record the handled crash: {ex.Message}");
            }
        }
    }
}
