using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services.MVolt
{
    /// <summary>
    /// "Control GPU with mVolt+": mVolt+ owns the GPU. A preset applies the mVolt+ profile its
    /// cooling half names, and UCU writes nothing to the GPU itself - no clocks, no curve, no
    /// TGP or Dynamic Boost (every <c>NvTuning</c> writer checks <see cref="IsActive"/>).
    /// The install is looked up once per run.
    /// </summary>
    public static class MVoltGpuControl
    {
        private static readonly Lazy<MVoltInstallation?> Install = new(MVoltLocator.Find);

        public static bool IsInstalled => Install.Value is not null;

        /// <summary>True when mVolt+ owns the GPU: the option is on and mVolt+ is installed.</summary>
        public static bool IsActive => Settings.Default.ControlGpuWithMVolt && IsInstalled;

        /// <summary>Raised after the option is switched, so every page showing GPU controls can follow.</summary>
        public static event EventHandler? Changed;

        /// <summary>Switches the option, saves it, and tells the pages.</summary>
        public static void SetEnabled(bool enabled)
        {
            if (Settings.Default.ControlGpuWithMVolt == enabled)
                return;

            Settings.Default.ControlGpuWithMVolt = enabled;
            Settings.Default.Save();
            DiagnosticLogger.LogInfo($"[mVolt+] GPU control {(enabled ? "handed to mVolt+" : "returned to UCU")}");
            Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>The saved mVolt+ profiles, read from its profile files (no process is started).</summary>
        public static IReadOnlyList<MVoltProfile> Profiles() =>
            Install.Value is { } install
                ? MVoltProfileCatalog.ForAdapter(MVoltProfileCatalog.Load(install.ProfilesDirectory), adapterId: null)
                : Array.Empty<MVoltProfile>();

        /// <summary>
        /// Applies the mVolt+ profile <paramref name="profileId"/> names. Null, or an id mVolt+
        /// no longer has, leaves the GPU clocks as they are and says so in the log.
        /// </summary>
        public static async Task ApplyAsync(string? profileId, string presetName)
        {
            if (Install.Value is not { } install)
                return;

            if (string.IsNullOrEmpty(profileId))
            {
                DiagnosticLogger.LogInfo($"[mVolt+] {presetName} names no mVolt+ profile; GPU clocks left as they are");
                return;
            }

            MVoltProfile? profile = Profiles().FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                DiagnosticLogger.LogWarning($"[mVolt+] {presetName} names mVolt+ profile {profileId}, which mVolt+ no longer has; GPU clocks left as they are");
                return;
            }

            bool applied = await new MVoltClient(install).ApplyProfileAsync(profile).ConfigureAwait(false);
            if (applied)
                DiagnosticLogger.LogInfo($"[mVolt+] {presetName}: applied mVolt+ profile '{profile.Name}'");
        }
    }
}
