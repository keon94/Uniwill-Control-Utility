using System;
using System.Diagnostics;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Scripts
{
    internal static class WindowsProcessorPower
    {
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
        /// battery alike; 0 lifts the cap. Windows holds the CPU at or under it (measured to
        /// within 15 MHz on a 9955HX3D), down to the CPU's lowest CPPC performance.
        /// </summary>
        public static void ApplyMaxFrequency(int megahertz)
        {
            if (megahertz < 0)
                return;

            string value = megahertz.ToString(System.Globalization.CultureInfo.InvariantCulture);
            lock (Sync)
            {
                RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PROCFREQMAX", value);
                RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PROCFREQMAX", value);
                RunPowerCfg("/setactive", "SCHEME_CURRENT");
            }

            DiagnosticLogger.LogInfo(megahertz == 0
                ? "[WinPower] CPU frequency cap lifted"
                : $"[WinPower] CPU frequency capped at {megahertz} MHz");
        }

        /// <summary>
        /// Holds the CPU at or above <paramref name="megahertz"/> through the active plan's Minimum
        /// processor state, on AC and battery alike; 0 puts back Windows' Balanced default. The
        /// state is a share of the base clock, so with idle states on a floor stops there.
        /// <paramref name="keepAwake"/> turns the plan's idle states off (Processor idle disable).
        /// A floor above the base clock then holds: every core stays awake at the highest request
        /// (Minimum state 100 %, Energy performance preference 0), measured on a 9955HX3D at
        /// 4.9-5.4 GHz idle. The plan's own preference comes back with the next floor at or under
        /// the base clock (<see cref="PlanPreference"/>).
        /// </summary>
        public static void ApplyMinFrequency(int megahertz, bool keepAwake)
        {
            if (megahertz < 0)
                return;
            if (Services.CpuFrequencyRange.Current is not { } range)
            {
                DiagnosticLogger.LogWarning("[WinPower] CPU frequency floor skipped: the CPU's clocks are unknown");
                return;
            }

            int percent = range.MinimumStatePercent(megahertz);
            bool highest = keepAwake && megahertz > range.BaseMhz;
            lock (Sync)
            {
                ApplySetting("PROCTHROTTLEMIN", percent, 0, 100);
                ApplySetting("IDLEDISABLE", keepAwake ? 1 : 0, 0, 1);
                if (highest)
                    PlanPreference.Raise();
                else
                    PlanPreference.Restore();
                RunPowerCfg("/setactive", "SCHEME_CURRENT");
            }

            DiagnosticLogger.LogInfo(megahertz == 0
                ? $"[WinPower] CPU frequency floor lifted (minimum state {percent} %{(keepAwake ? ", cores kept awake" : "")})"
                : $"[WinPower] CPU frequency floor {megahertz} MHz (minimum state {percent} % of {range.BaseMhz} MHz{(keepAwake ? ", cores kept awake" : "")}{(highest ? ", highest request" : "")})");
        }

        /// <summary>
        /// The plan's Energy performance preference, which UCU sets to 0 only while a floor above the
        /// base clock holds. The plan's own values wait in a file until then, so they come back
        /// after a restart too.
        /// </summary>
        private static class PlanPreference
        {
            private static string SavedFile => System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UCU", "plan_preference.txt");

            public static void Raise()
            {
                if (!System.IO.File.Exists(SavedFile) && ReadAcDc("PERFEPP") is { } own)
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SavedFile)!);
                    System.IO.File.WriteAllText(SavedFile, $"{own.Ac},{own.Dc}");
                }

                RunPowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PERFEPP", "0");
                RunPowerCfg("/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PERFEPP", "0");
            }

            public static void Restore()
            {
                try
                {
                    if (!System.IO.File.Exists(SavedFile))
                        return;

                    string[] own = System.IO.File.ReadAllText(SavedFile).Split( );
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

        /// <summary>A setting's AC and DC values in the active plan, or null when powercfg does not answer.</summary>
        private static (int Ac, int Dc)? ReadAcDc(string alias)
        {
            try
            {
                var startInfo = new ProcessStartInfo("powercfg.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                foreach (string argument in new[] { "/qh", "SCHEME_CURRENT", "SUB_PROCESSOR", alias })
                    startInfo.ArgumentList.Add(argument);

                using var process = Process.Start(startInfo);
                if (process is null)
                    return null;

                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(5000);
                return CurrentAcDc(output);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                DiagnosticLogger.LogWarning($"[WinPower] powercfg /qh {alias} failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// The current AC and DC values from <c>powercfg /qh</c> output: its last two hex numbers.
        /// The labels around them are in the system's language, so they are not read.
        /// </summary>
        internal static (int Ac, int Dc)? CurrentAcDc(string output)
        {
            var values = System.Text.RegularExpressions.Regex.Matches(output, @"0x([0-9a-fA-F]+)");
            if (values.Count < 2)
                return null;

            return (Convert.ToInt32(values[^2].Groups[1].Value, 16), Convert.ToInt32(values[^1].Groups[1].Value, 16));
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
                DiagnosticLogger.LogDebug($"[WinPower] powercfg {string.Join(" ", arguments)} → exitCode={process.ExitCode}{(!string.IsNullOrEmpty(err) ? $" err={err.Trim()}" : "")}");
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError(ex, "Failed to apply Windows processor power settings");
            }
        }
    }
}
