using System.Threading;
using System.Threading.Tasks;
using OpenChassis.Contracts;
using OpenChassis.Contracts.Capabilities;
using OpenChassis.GpuTuners;

namespace OpenChassis.Services
{
    /// <summary>
    /// The engine as the external GPU tuners' privileged host: it starts the tuner with the
    /// user's administrator rights, so a preset apply raises no consent prompt.
    /// </summary>
    internal sealed class EngineTunerHost : IPrivilegedTunerHost
    {
        private readonly IGpuTuningCapability _gpu;

        public EngineTunerHost(IGpuTuningCapability gpu) => _gpu = gpu;

        public async Task<HostedApply> ApplyProfileAsync(string tunerId, string profileId, CancellationToken cancellationToken)
        {
            TunerProfileResultDto result = await _gpu.ApplyTunerProfileAsync(tunerId, profileId, cancellationToken).ConfigureAwait(false);
            if (!result.Ran)
                Scripts.Misc.DiagnosticLogger.LogInfo($"[GpuTuner] the engine did not run {tunerId}: {result.Reason}; starting it here");

            return new HostedApply(result.Ran, result.ExitCode, result.Reason);
        }
    }
}
