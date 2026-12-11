namespace UCU.GpuTuners.MVolt
{
    /// <summary>
    /// mVolt+, an NVIDIA tuning tool with a command line. It keeps named profiles per GPU in
    /// JSON files, which are read directly; applying one runs <c>mVolt+ --profile &lt;id&gt;</c>
    /// and then releases boost lock (see <see cref="MVoltClient.ApplyProfileAsync"/>).
    /// The install is looked up once per run.
    /// </summary>
    internal sealed class MVoltTuner : IExternalGpuTuner
    {
        private readonly Lazy<MVoltInstallation?> _install = new(MVoltLocator.Find);

        public string Id => "mvolt";

        public string DisplayName => "mVolt+";

        public bool IsInstalled => _install.Value is not null;

        public bool SupportsProfiles => true;

        /// <summary>The profiles of the first GPU that has any (mVolt+ keeps one file per adapter).</summary>
        public IReadOnlyList<GpuTunerProfile> Profiles() =>
            _install.Value is { } install
                ? MVoltProfileCatalog.ForAdapter(MVoltProfileCatalog.Load(install.ProfilesDirectory), adapterId: null)
                : Array.Empty<GpuTunerProfile>();

        public Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default)
        {
            if (_install.Value is not { } install)
                return Task.FromResult(new GpuTunerApplyResult(GpuTunerApplyStatus.NotInstalled, "mVolt+ was not found"));

            GpuTunerProfile? profile = Profiles()
                .FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));

            return profile is null
                ? Task.FromResult(new GpuTunerApplyResult(GpuTunerApplyStatus.UnknownProfile, $"mVolt+ has no profile {profileId}"))
                : new MVoltClient(install).ApplyProfileAsync(profile, cancellationToken);
        }
    }
}
