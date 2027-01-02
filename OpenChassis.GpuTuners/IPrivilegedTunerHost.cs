namespace OpenChassis.GpuTuners
{
    /// <summary>
    /// Applies a tuner's profile with administrator rights and no consent prompt. OpenChassis' engine
    /// service is the host. A tuner asks it first and starts the tool itself only when the
    /// host did not run it.
    /// </summary>
    public interface IPrivilegedTunerHost
    {
        Task<HostedApply> ApplyProfileAsync(string tunerId, string profileId, CancellationToken cancellationToken);
    }

    /// <summary>
    /// What the host did. <see cref="Ran"/> false: nothing started, <see cref="Detail"/> says
    /// why. <see cref="Ran"/> true: <see cref="ExitCode"/> is the tool's, null when it did not
    /// exit in time, and after a failure <see cref="Detail"/> is the tool's own error, if any.
    /// </summary>
    public sealed record HostedApply(bool Ran, int? ExitCode, string Detail);
}
