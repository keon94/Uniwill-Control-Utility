using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Scripts
{
    internal static class WindowsProcessorPower
    {
        /// <summary>The plan's Maximum processor frequency in <see cref="Services.SystemSettings"/>: "AC,battery", in MHz, 0 for none.</summary>
        public const string MaxFrequencySetting = "cpu-max-frequency";

        /// <summary>The plan's Minimum processor state in <see cref="Services.SystemSettings"/>: "AC,battery", in percent.</summary>
        public const string MinStateSetting = "cpu-min-state";

        private static readonly object Sync = new();

        // AMD Power Slider subgroup and setting GUIDs (AMD laptops only).
        // Values: 0=Battery saver, 1=Better battery, 2=Better performance, 3=Best performance
        private const string AmdPowerSliderSubgroup = "c763b4ec-0e50-4b6b-9bed-2b92a6ee884e";
        private const string AmdPowerSliderSetting = "7ec1751b-60ed-4588-afb5-9819d3d77d90";

        public static void Apply(string value)
        {
            var values = value.Split(',');
            if ((values.Length < 4 || values.Length > 8) ||
                !int.TryParse(values[0], out var boostMode) ||
                !int.TryParse(values[1], out var maximumState) ||
                !int.TryParse(values[2], out var maximumFrequency) ||
                !int.TryParse(values[3], out var energyPreference))
            {
                return;
            }

            var minimumState = values.Length >= 5 && int.TryParse(values[4], out var parsedMinimumState)
                ? parsedMinimumState
                : -1;
            var minimumUnparkedCores = values.Length >= 6 && int.TryParse(values[5], out var parsedMinimumUnparkedCores)
                ? parsedMinimumUnparkedCores
                : -1;
            var maximumUnparkedCores = values.Length >= 7 && int.TryParse(values[6], out var parsedMaximumUnparkedCores)
                ? parsedMaximumUnparkedCores
                : -1;
            var amdPowerSlider = values.Length >= 8 && int.TryParse(values[7], out var parsedAmdPowerSlider)
                ? parsedAmdPowerSlider
                : -1;

            if (minimumState >= 0 && maximumState >= 0)
            {
                minimumState = Math.Min(minimumState, maximumState);
            }
            if (minimumUnparkedCores >= 0 && maximumUnparkedCores >= 0)
            {
                minimumUnparkedCores = Math.Min(minimumUnparkedCores, maximumUnparkedCores);
            }

            lock (Sync)
            {
                ApplySetting("PERFBOOSTMODE", boostMode, 0, 6);
                ApplySetting("PROCTHROTTLEMIN", minimumState, 0, 100);
                ApplySetting("PROCTHROTTLEMAX", maximumState, 1, 100);
                ApplySetting("PROCFREQMAX", maximumFrequency, 100, 64000);
                ApplySetting("PERFEPP", energyPreference, 0, 100);
                ApplySetting("CPMINCORES", minimumUnparkedCores, 0, 100);
                ApplySetting("CPMAXCORES", maximumUnparkedCores, 0, 100);

                // AMD Power Slider — critical on AMD mobile platforms.
                // Balanced plan defaults to 0x02 (Better performance) which enforces
                // a conservative ~55W power ceiling. Setting to 0x03 (Best performance)
                // allows the full CPU power envelope (100W+).
                if (amdPowerSlider >= 0)
                {
                    ApplyAmdPowerSlider(amdPowerSlider);
                }

                RunPowerCfg("/setactive", "SCHEME_CURRENT");
            }
        }

        /// <summary>
        /// Caps the CPU clock through the active plan's Maximum processor frequency, on AC and
        /// battery alike; 0 puts back the system's own. Windows holds the CPU at or under it (measured to
        /// within 15 MHz on a 9955HX3D), down to the CPU's lowest CPPC performance.
        /// </summary>
        public static void ApplyMaxFrequency(int megahertz)
        {
            if (megahertz < 0)
                return;

            (int ac, int battery) = megahertz == 0 ? SystemsOwn(MaxFrequencySetting, 0) : (megahertz, megahertz);
            lock (Sync)
            {
                WriteOwned(MaxFrequencySetting, "PROCFREQMAX", ac, battery);
                RunPowerCfg("/setactive", "SCHEME_CURRENT");
            }

            DiagnosticLogger.LogInfo(megahertz == 0
                ? $"[WinPower] CPU frequency cap: the system's own ({ac} MHz, on battery {battery}; 0 is none)"
                : $"[WinPower] CPU frequency capped at {megahertz} MHz");
        }

        /// <summary>
        /// Holds the CPU at or above <paramref name="megahertz"/> through the active plan's Minimum
        /// processor state, on AC and battery alike; 0 puts back the system's own. The
        /// state is a share of the base clock, so a floor stops there: 100 % holds the base clock
        /// while idle states and boost still run. Idle states stay on: turning them off (Processor
        /// idle disable) let a floor pass the base clock, but cost a 9955HX3D a fifth of its
        /// single-thread score (sleeping cores give the busy one its boost, and an idle SMT sibling
        /// that spins takes half its core). Windows also rewrites each core's own CPPC minimum
        /// every few milliseconds, so no per-core floor holds either.
        /// </summary>
        public static void ApplyMinFrequency(int megahertz)
        {
            if (megahertz < 0)
                return;
            if (Services.CpuFrequencyRange.Current is not { } range)
            {
                DiagnosticLogger.LogWarning("[WinPower] CPU frequency floor skipped: the CPU's clocks are unknown");
                return;
            }

            int percent = range.MinimumStatePercent(megahertz);
            (int ac, int battery) = megahertz == 0 ? SystemsOwn(MinStateSetting, percent) : (percent, percent);
            lock (Sync)
            {
                WriteOwned(MinStateSetting, "PROCTHROTTLEMIN", ac, battery);
                ApplySetting("IDLEDISABLE", 0, 0, 1); // builds before could leave them off
                PlanPreference.Restore();
                RunPowerCfg("/setactive", "SCHEME_CURRENT");
            }

            DiagnosticLogger.LogInfo(megahertz == 0
                ? $"[WinPower] CPU frequency floor: the system's own (minimum state {ac} %, on battery {battery} %)"
                : $"[WinPower] CPU frequency floor {Math.Min(megahertz, range.BaseMhz)} MHz (minimum state {percent} % of {range.BaseMhz} MHz)");
        }

        public static string? ReadMaxFrequency() => ReadPlan(new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100"));

        public static string? ReadMinState() => ReadPlan(new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c"));

        /// <summary>The active plan's value of a processor setting as "AC,battery"; null when Windows won't say.</summary>
        private static string? ReadPlan(Guid setting)
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr active) != 0)
                return null;

            try
            {
                Guid scheme = Marshal.PtrToStructure<Guid>(active);
                Guid processor = new("54533251-82be-4824-96c1-47b60b740d00");
                return PowerReadACValueIndex(IntPtr.Zero, in scheme, in processor, in setting, out uint ac) == 0
                    && PowerReadDCValueIndex(IntPtr.Zero, in scheme, in processor, in setting, out uint battery) == 0
                        ? $"{ac},{battery}"
                        : null;
            }
            finally
            {
                LocalFree(active);
            }
        }

        /// <summary>The system's own value of a setting on AC and on battery, or <paramref name="fallback"/> while it isn't known.</summary>
        private static (int Ac, int Battery) SystemsOwn(string setting, int fallback) =>
            Services.SystemSettings.Current[setting]?.Split(',') is { Length: 2 } value
            && int.TryParse(value[0], out int onAc) && int.TryParse(value[1], out int onBattery)
                ? (onAc, onBattery)
                : (fallback, fallback);

        /// <summary>Writes a setting whose system value UCU keeps, noting the write first.</summary>
        private static void WriteOwned(string setting, string alias, int ac, int battery)
        {
            Services.SystemSettings.Current.NoteWrite(setting, $"{ac},{battery}");
            RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", alias, ac.ToString());
            RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", alias, battery.ToString());
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr rootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>
        /// The plan's Energy performance preference, which builds with idle states off set to 0
        /// while their floor held, keeping the plan's own values in a file: they go back here.
        /// </summary>
        private static class PlanPreference
        {
            private static string SavedFile => System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU", "plan_preference.txt");

            public static void Restore()
            {
                try
                {
                    if (!System.IO.File.Exists(SavedFile))
                        return;

                    string[] own = System.IO.File.ReadAllText(SavedFile).Split(',');
                    if (own.Length == 2 && int.TryParse(own[0], out int ac) && int.TryParse(own[1], out int dc))
                    {
                        RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PERFEPP", ac.ToString());
                        RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PERFEPP", dc.ToString());
                    }

                    System.IO.File.Delete(SavedFile);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    DiagnosticLogger.LogWarning($"[WinPower] the plan's performance preference could not be put back: {ex.Message}");
                }
            }
        }

        private static void ApplyAmdPowerSlider(int value)
        {
            value = Math.Clamp(value, 0, 3);
            DiagnosticLogger.LogDebug($"[WinPower] Setting AMD Power Slider to {value} (0=Battery saver, 3=Best performance)");
            RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", AmdPowerSliderSubgroup, AmdPowerSliderSetting, value.ToString());
            RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", AmdPowerSliderSubgroup, AmdPowerSliderSetting, value.ToString());
        }

        private static void ApplySetting(string alias, int value, int minimum, int maximum)
        {
            if (value < 0)
            {
                return;
            }

            value = Math.Clamp(value, minimum, maximum);
            RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", alias, value.ToString());
            RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", alias, value.ToString());
        }

        private static void RunPowerCfg(params string[] arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo("powercfg.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };

                foreach (var argument in arguments)
                {
                    startInfo.ArgumentList.Add(argument);
                }

                using var process = Process.Start(startInfo);
                if (process == null)
                {
                    return;
                }

                process.WaitForExit(5000);
                var err = process.HasExited ? process.StandardError.ReadToEnd() : string.Empty;
                if (process.HasExited && process.ExitCode != 0)
                    Services.PresetApplyReport.Fail(Services.PresetPart.Cpu, $"powercfg {string.Join(" ", arguments)}: {(err.Trim() is { Length: > 0 } why ? why : $"exit code {process.ExitCode}")}");
                DiagnosticLogger.LogDebug($"[WinPower] powercfg {string.Join(" ", arguments)} → exitCode={process.ExitCode}{(!string.IsNullOrEmpty(err) ? $" err={err.Trim()}" : "")}");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to apply Windows processor power settings");
                Services.PresetApplyReport.Fail(Services.PresetPart.Cpu, $"powercfg: {ex.Message}");
            }
        }
    }
}
