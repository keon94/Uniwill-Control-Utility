using System.ComponentModel;
using System.Diagnostics;

namespace UCU.GpuTuners.MVolt
{
    /// <summary>
    /// Runs the mVolt+ command line. Applying a profile needs administrator rights:
    /// - First the privileged host (UCU's engine) runs mVolt+'s protected copy with the user's
    ///   full token, so there is no prompt.
    /// - When the host is missing or did not run it, mVolt+ is started "as administrator" here:
    ///   an elevated caller starts it directly, an unelevated one gets Windows' consent prompt,
    ///   and a declined prompt is a failed apply.
    /// </summary>
    internal sealed class MVoltClient
    {
        private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(60);
        private const int ConsentDeclined = 1223; // ERROR_CANCELLED from the UAC prompt

        /// <summary>
        /// mVolt+ gives up on a write when the GPU's firmware power request (its "F7" client)
        /// moves while it prepares one. That happens for a moment after a preset switches the
        /// EC's power mode (field 2026-12-14: "F7 power request: F7 changed while preparing the
        /// write.", 3 s after the EC switch). It is a race, not a verdict, so the apply is tried
        /// once more after this delay. Only the engine route returns mVolt+'s reason.
        /// </summary>
        private static readonly TimeSpan RaceRetryDelay = TimeSpan.FromSeconds(2);

        internal static bool IsRace(string detail) =>
            detail.Contains("changed while preparing the write", StringComparison.OrdinalIgnoreCase);

        /// <summary>Serializes applies, so two presets never race on the GPU.</summary>
        private static readonly SemaphoreSlim ApplyGate = new(1, 1);

        private readonly MVoltInstallation _installation;
        private readonly IPrivilegedTunerHost? _host;

        public MVoltClient(MVoltInstallation installation, IPrivilegedTunerHost? host)
        {
            _installation = installation;
            _host = host;
        }

        /// <summary>Runs <c>mVolt+ --profile &lt;id&gt;</c> and waits for it to exit successfully.</summary>
        public async Task<GpuTunerApplyResult> ApplyProfileAsync(GpuTunerProfile profile, CancellationToken ct)
        {
            await ApplyGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (await TryHostAsync(profile, ct).ConfigureAwait(false) is { } hosted)
                {
                    if (hosted.Status != GpuTunerApplyStatus.Failed || !IsRace(hosted.Detail))
                        return hosted;

                    await Task.Delay(RaceRetryDelay, ct).ConfigureAwait(false);
                    return await TryHostAsync(profile, ct).ConfigureAwait(false) ?? hosted;
                }

                using Process? process = StartElevated($"--profile {profile.Id}", out string notStarted);
                if (process == null)
                    return Failed(notStarted);

                int? exitCode = await WaitForExitAsync(process, ct).ConfigureAwait(false);
                return exitCode switch
                {
                    0 => new GpuTunerApplyResult(GpuTunerApplyStatus.Applied, profile.Name),
                    { } code => Failed($"exit code {code}"),
                    null => Failed($"no exit within {ApplyTimeout.TotalSeconds:F0} s"),
                };
            }
            finally
            {
                ApplyGate.Release();
            }
        }

        /// <summary>The host's answer, or null when it did not run mVolt+ (no host, or it could not).</summary>
        private async Task<GpuTunerApplyResult?> TryHostAsync(GpuTunerProfile profile, CancellationToken ct)
        {
            if (_host is null)
                return null;

            HostedApply run;
            try
            {
                run = await _host.ApplyProfileAsync(MVoltTuner.TunerId, profile.Id, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return null; // the engine is unreachable: start mVolt+ here instead
            }

            return !run.Ran ? null : run.ExitCode switch
            {
                0 => new GpuTunerApplyResult(GpuTunerApplyStatus.Applied, profile.Name),
                { } code => Failed(string.IsNullOrEmpty(run.Detail) ? $"exit code {code}" : run.Detail),
                null => Failed("mVolt+ did not exit in time"),
            };
        }

        private static GpuTunerApplyResult Failed(string why) => new(GpuTunerApplyStatus.Failed, why);

        /// <summary>Starts mVolt+ "as administrator" with no window; null, and why, when it did not start.</summary>
        private Process? StartElevated(string arguments, out string notStarted)
        {
            var start = new ProcessStartInfo(_installation.ExePath, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            notStarted = "";
            try
            {
                return Process.Start(start) ?? throw new Win32Exception("no process was started");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ConsentDeclined)
            {
                notStarted = "declined at the administrator prompt";
            }
            catch (Win32Exception ex)
            {
                notStarted = $"could not start {_installation.ExePath}: {ex.Message}";
            }

            return null;
        }

        private static async Task<int?> WaitForExitAsync(Process process, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ApplyTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                return process.ExitCode;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return null;
            }
        }
    }
}
