using System.ComponentModel;
using System.Diagnostics;

namespace UCU.GpuTuners.MVolt
{
    /// <summary>
    /// Runs the mVolt+ command line. Applying a profile needs elevation: mVolt+ is started
    /// "as administrator" and awaited. An elevated caller starts it directly; an unelevated
    /// one gets Windows' own consent prompt, and a declined prompt is a failed apply.
    /// </summary>
    internal sealed class MVoltClient
    {
        private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(60);
        private const int ConsentDeclined = 1223; // ERROR_CANCELLED from the UAC prompt

        /// <summary>Serializes applies, so two presets never race on the GPU.</summary>
        private static readonly SemaphoreSlim ApplyGate = new(1, 1);

        private readonly MVoltInstallation _installation;

        public MVoltClient(MVoltInstallation installation) => _installation = installation;

        /// <summary>Runs <c>mVolt+ --profile &lt;id&gt;</c> and waits for it to exit successfully.</summary>
        public async Task<GpuTunerApplyResult> ApplyProfileAsync(GpuTunerProfile profile, CancellationToken ct)
        {
            await ApplyGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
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
