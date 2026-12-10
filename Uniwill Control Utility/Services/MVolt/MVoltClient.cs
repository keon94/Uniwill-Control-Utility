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
    /// profile does: mVolt+ is started "as administrator" and awaited. UCU normally runs
    /// elevated, so that starts it directly; an unelevated UCU gets Windows' own
    /// consent prompt, and a declined prompt is a failed apply.
    /// </summary>
    public sealed class MVoltClient
    {
        private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(60);
        private const int ConsentDeclined = 1223; // ERROR_CANCELLED from the UAC prompt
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
        /// Applies <paramref name="profile"/> by running <c>mVolt+ --profile &lt;id&gt;</c> as
        /// administrator and waiting for it to exit. Returns whether it exited successfully.
        /// Applies are serialized, so two presets never race on the GPU.
        /// </summary>
        public async Task<bool> ApplyProfileAsync(MVoltProfile profile, CancellationToken ct = default)
        {
            await ApplyGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using Process? process = StartElevated($"--profile {profile.Id}", profile.Name);
                if (process == null)
                    return false;

                int? exitCode = await WaitForExitAsync(process, ct).ConfigureAwait(false);
                if (exitCode == 0)
                    return true;

                Log.Warning("[mVolt+] applying profile {Profile} failed ({Outcome})", profile.Name,
                    exitCode is { } code ? $"exit code {code}" : $"no exit within {ApplyTimeout.TotalSeconds:F0} s");
                return false;
            }
            finally
            {
                ApplyGate.Release();
            }
        }

        /// <summary>Starts mVolt+ "as administrator" with no window; null when it could not start or the prompt was declined.</summary>
        private Process? StartElevated(string arguments, string profileName)
        {
            var start = new ProcessStartInfo(Installation.ExePath, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            try
            {
                return Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ConsentDeclined)
            {
                Log.Warning("[mVolt+] applying profile {Profile} was declined at the administrator prompt", profileName);
                return null;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warning("[mVolt+] could not start {Exe}: {Message}", Installation.ExePath, ex.Message);
                return null;
            }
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
            catch (OperationCanceledException)
            {
                return null;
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
