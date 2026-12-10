using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Serilog;

namespace Uniwill_Control_Utility.Services.MVolt
{
    /// <summary>What <c>mVolt+ --status</c> reports about the GPU UCU cares about.</summary>
    public sealed record MVoltStatus(string AdapterId, string? ActiveProfileName);

    /// <summary>
    /// Talks to the mVolt+ command line. Reading status needs no elevation. Applying a
    /// profile does, and goes through <see cref="ScheduledTaskService.RunOneShotHighestPrivileges"/>:
    /// a one-shot task the Task Scheduler runs with the user's full token, so no UAC prompt
    /// appears (the same route UCU uses for the touchpad's admin flow). For a user who is an
    /// administrator this crosses no boundary that user-level code couldn't cross already.
    /// </summary>
    public sealed class MVoltClient
    {
        private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(15);
        private static readonly SemaphoreSlim ApplyGate = new(1, 1);

        public MVoltClient(MVoltInstallation installation) => Installation = installation;

        public MVoltInstallation Installation { get; }

        /// <summary>The installed profiles for the GPU mVolt+ is currently driving.</summary>
        public async Task<IReadOnlyList<MVoltProfile>> ReadProfilesAsync(CancellationToken ct = default)
        {
            var status = await ReadStatusAsync(ct).ConfigureAwait(false);
            var adapters = MVoltProfileCatalog.Load(Installation.ProfilesDirectory);
            return MVoltProfileCatalog.ForAdapter(adapters, status?.AdapterId);
        }

        public async Task<MVoltStatus?> ReadStatusAsync(CancellationToken ct = default)
        {
            string? output = await RunAsync("--status", ct).ConfigureAwait(false);
            return output == null ? null : ParseStatus(output);
        }

        /// <summary>
        /// Applies <paramref name="profile"/> through mVolt+ (<c>--profile &lt;id&gt;</c>).
        /// Returns whether mVolt+ exited successfully. Applies are serialized: they share
        /// one task name.
        /// </summary>
        public async Task<bool> ApplyProfileAsync(MVoltProfile profile, CancellationToken ct = default)
        {
            await ApplyGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                int? exitCode = await Task.Run(() => ScheduledTaskService.RunOneShotHighestPrivileges(
                    "UCU mVolt+ apply",
                    "Applies an mVolt+ GPU profile for Uniwill Control Utility",
                    Installation.ExePath,
                    $"--profile {profile.Id}"), ct).ConfigureAwait(false);

                if (exitCode == 0)
                    return true;

                Log.Warning("[mVolt+] applying profile {Profile} failed (exit code {ExitCode})", profile.Name, exitCode);
                return false;
            }
            finally
            {
                ApplyGate.Release();
            }
        }

        internal static MVoltStatus? ParseStatus(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                return new MVoltStatus((string?)root["adapter_id"] ?? "", (string?)root["active_profile"]);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }

        private async Task<string?> RunAsync(string arguments, CancellationToken ct)
        {
            var start = new ProcessStartInfo(Installation.ExePath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            Process? process;
            try
            {
                process = Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warning("[mVolt+] could not start {Exe}: {Message}", Installation.ExePath, ex.Message);
                return null;
            }

            using (process)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                if (process == null)
                    return null;

                timeout.CancelAfter(StatusTimeout);
                try
                {
                    string output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    return process.ExitCode == 0 ? output : null;
                }
                catch (OperationCanceledException)
                {
                    try { process.Kill(); } catch (InvalidOperationException) { /* already exited */ }
                    Log.Warning("[mVolt+] {Arguments} did not finish within {Timeout}", arguments, StatusTimeout);
                    return null;
                }
            }
        }
    }
}
