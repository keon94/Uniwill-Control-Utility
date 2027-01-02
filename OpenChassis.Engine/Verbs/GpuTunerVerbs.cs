using System.Security.Principal;
using Serilog;
using OpenChassis.Contracts;

namespace OpenChassis.Engine
{
    /// <summary>
    /// Applies an external GPU tuner's profile for the unelevated app. Applying needs an
    /// administrator token, which the app could only get through a consent prompt on every
    /// preset apply; the engine starts the tool with the console user's linked (full) token
    /// instead, the same route as <see cref="RtssVerbs"/>.
    ///
    /// The caller sends a tuner id and a profile id, never a path or arguments:
    /// - The image is the tool's own copy under Program Files, which only administrators can
    ///   write. mVolt+ keeps one per user and GPU for its elevated startup task. A
    ///   user-writable copy (scoop, PATH) is never run: that would let any unelevated
    ///   process elevate itself through the engine.
    /// - The profile id must parse as a GUID and is passed in its canonical form, so it can
    ///   carry nothing else onto the command line.
    /// Anything outside that is "not run", which the app treats as its cue to start the tool
    /// itself.
    /// </summary>
    internal static class GpuTunerVerbs
    {
        internal const string MVoltId = "mvolt";
        private const string MVoltExe = "mVolt+.exe";

        /// <summary>Inside the client's 30 s call budget, so a slow apply answers rather than times out.</summary>
        private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(25);

        /// <param name="runOverride">Test seam: replaces locating and running mVolt+ (gets the canonical profile id).</param>
        public static void Register(
            Action<string, VerbHandler> add,
            Func<string, (bool Started, int? ExitCode, string Output)>? runOverride,
            GpuPowerSettle settle)
        {
            add(EngineVerbs.Gpu.WaitPowerSettled, async (p, ct) => await settle.WaitAsync(ct).ConfigureAwait(false));

            add(EngineVerbs.Gpu.ApplyTunerProfile, (p, ct) =>
            {
                TunerProfileRequestDto request = EngineSerializer.BindParams<TunerProfileRequestDto>(p);
                return Task.FromResult<object?>(Apply(request, runOverride ?? RunMVolt));
            });
        }

        internal static TunerProfileResultDto Apply(TunerProfileRequestDto request, Func<string, (bool Started, int? ExitCode, string Output)> run)
        {
            if (!string.Equals(request.Tuner, MVoltId, StringComparison.OrdinalIgnoreCase))
                return NotRun($"no engine route for tuner '{request.Tuner}'");

            if (!Guid.TryParse(request.ProfileId, out Guid profile))
                return NotRun("the profile id is not a GUID");

            string id = profile.ToString("D").ToUpperInvariant();
            (bool started, int? exitCode, string output) = run(id);
            if (!started)
                return NotRun("no protected mVolt+ copy for the console user, or no console session");

            string? error = exitCode == 0 ? null : MVoltError(output);
            Log.Information("[GpuTuner] mVolt+ --profile {Profile}: {Result}{Error}", id,
                exitCode is { } code ? $"exit {code}" : $"no exit within {ApplyTimeout.TotalSeconds:F0} s",
                error is null ? "" : $" ({error})");

            return new TunerProfileResultDto { Ran = true, ExitCode = exitCode, Reason = error ?? "" };
        }

        /// <summary>
        /// mVolt+'s reason for a failed apply. It prints <c>{"success":false,"stage":…,"error":…}</c>;
        /// the error text when that parses, else the output as written, else null.
        /// </summary>
        internal static string? MVoltError(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return null;

            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(output);
                if (json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && json.RootElement.TryGetProperty("error", out var error)
                    && error.GetString() is { Length: > 0 } text)
                {
                    return text;
                }
            }
            catch (System.Text.Json.JsonException)
            {
            }

            return output;
        }

        private static (bool Started, int? ExitCode, string Output) RunMVolt(string profileId) =>
            ProtectedMVolt() is { } exe
                ? AppSessionLauncher.RunElevated(exe, $"--profile {profileId}", ApplyTimeout, logger: null)
                : (false, null, "");

        /// <summary>
        /// mVolt+'s protected copy for the interactive user:
        /// <c>Program Files\mVolt+\&lt;user SID&gt;\&lt;GPU&gt;\mVolt+.exe</c>. The newest when there
        /// are several GPUs' copies (they are the same program); null when there is none.
        /// </summary>
        private static string? ProtectedMVolt()
        {
            if (InteractiveUser.AccountName() is not { } account)
                return null;

            string sid;
            try
            {
                sid = new NTAccount(account).Translate(typeof(SecurityIdentifier)).Value;
            }
            catch (SystemException ex) // IdentityNotMappedException among them
            {
                Log.Warning(ex, "[GpuTuner] could not resolve the SID of {Account}", account);
                return null;
            }

            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "mVolt+", sid);
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root, MVoltExe, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault()
                : null;
        }

        private static TunerProfileResultDto NotRun(string reason)
        {
            Log.Information("[GpuTuner] not run: {Reason}", reason);
            return new TunerProfileResultDto { Ran = false, Reason = reason };
        }
    }
}
