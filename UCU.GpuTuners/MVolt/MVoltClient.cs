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

        /// <summary>
        /// Runs <c>mVolt+ --profile &lt;id&gt;</c>, then <c>--boost-lock off</c>, each waited for.
        /// A profile can carry boost lock, which holds the GPU at its top clock even when idle;
        /// a preset sets clocks and power, never that lock. mVolt+ takes the two as separate
        /// calls: a profile cannot be combined with direct controls.
        /// </summary>
        public async Task<GpuTunerApplyResult> ApplyProfileAsync(GpuTunerProfile profile, CancellationToken ct)
        {
            await ApplyGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                string? failure = await RunElevatedAsync($"--profile {profile.Id}", ct).ConfigureAwait(false)
                    ?? await RunElevatedAsync("--boost-lock off", ct).ConfigureAwait(false);

                return failure is null
                    ? new GpuTunerApplyResult(GpuTunerApplyStatus.Applied, profile.Name)
                    : new GpuTunerApplyResult(GpuTunerApplyStatus.Failed, failure);
            }
            finally
            {
                ApplyGate.Release();
            }
        }

        /// <summary>Runs one mVolt+ command elevated; null when it exited with 0, else why not.</summary>
        private async Task<string?> RunElevatedAsync(string arguments, CancellationToken ct)
        {
            using Process? process = StartElevated(arguments, out string notStarted);
            if (process == null)
                return $"{arguments}: {notStarted}";

            int? exitCode = await WaitForExitAsync(process, ct).ConfigureAwait(false);
            return exitCode switch
            {
                0 => null,
                { } code => $"{arguments}: exit code {code}",
                null => $"{arguments}: no exit within {ApplyTimeout.TotalSeconds:F0} s",
            };
        }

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
