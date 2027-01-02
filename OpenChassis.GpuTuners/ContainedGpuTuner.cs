namespace OpenChassis.GpuTuners
{
    /// <summary>A tuner call that threw, for the app's log. The tool is a third party; OpenChassis carried on.</summary>
    public sealed record GpuTunerFault(string Tuner, string Operation, Exception Error);

    /// <summary>
    /// The boundary between OpenChassis and a third-party tuning tool. A tool's files, folders and
    /// process can change under OpenChassis at any time (an update, a crash, a half-written file), so
    /// nothing a tuner throws may reach a page or a preset apply. Every call is caught here
    /// and reads as the harmless answer: not installed, no profiles, or a failed apply, which
    /// the preset already reports. Each fault is raised as <see cref="ExternalGpuTuners.Faulted"/>.
    /// Cancellation is the caller's and passes through.
    /// </summary>
    internal sealed class ContainedGpuTuner : IExternalGpuTuner
    {
        private readonly IExternalGpuTuner _tool;
        private readonly Action<GpuTunerFault> _faulted;

        public ContainedGpuTuner(IExternalGpuTuner tool, Action<GpuTunerFault> faulted)
        {
            _tool = tool;
            _faulted = faulted;
        }

        public string Id => _tool.Id;

        public string DisplayName => _tool.DisplayName;

        public bool IsInstalled => Contain(nameof(IsInstalled), () => _tool.IsInstalled, fallback: false);

        public bool SupportsProfiles => _tool.SupportsProfiles;

        public IReadOnlyList<GpuTunerProfile> Profiles() =>
            Contain(nameof(Profiles), _tool.Profiles, fallback: Array.Empty<GpuTunerProfile>());

        public async Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default)
        {
            try
            {
                return await _tool.ApplyAsync(profileId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _faulted(new GpuTunerFault(DisplayName, nameof(ApplyAsync), ex));
                return new GpuTunerApplyResult(GpuTunerApplyStatus.Failed, $"{DisplayName} failed: {ex.Message}");
            }
        }

        private T Contain<T>(string operation, Func<T> call, T fallback)
        {
            try
            {
                return call();
            }
            catch (Exception ex)
            {
                _faulted(new GpuTunerFault(DisplayName, operation, ex));
                return fallback;
            }
        }
    }
}
