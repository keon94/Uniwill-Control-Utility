namespace UCU.GpuTuners.MVolt
{
    /// <summary>
    /// mVolt+, an NVIDIA tuning tool with a command line. It keeps named profiles per GPU in
    /// JSON files, which are read directly; applying one runs <c>mVolt+ --profile &lt;id&gt;</c>.
    /// The install is looked up once per run.
    ///
    /// mVolt+ is started only to change the profile: the one mVolt+ itself records as its last
    /// apply is left alone. Starting it needs administrator rights, so an unelevated UCU would
    /// otherwise raise a consent prompt on every preset apply, even one that changed only the CPU.
    /// </summary>
    internal sealed class MVoltTuner : IExternalGpuTuner
    {
        private readonly Lazy<MVoltInstallation?> _install;

        public MVoltTuner() : this(MVoltLocator.Find) { }

        internal MVoltTuner(Func<MVoltInstallation?> find) => _install = new(find);

        public string Id => "mvolt";

        public string DisplayName => "mVolt+";

        public bool IsInstalled => _install.Value is not null;

        public bool SupportsProfiles => true;

        /// <summary>The profiles of the first GPU that has any (mVolt+ keeps one file per adapter).</summary>
        public IReadOnlyList<GpuTunerProfile> Profiles() => Adapter()?.Profiles ?? Array.Empty<GpuTunerProfile>();

        public Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default)
        {
            if (_install.Value is not { } install)
                return Done(GpuTunerApplyStatus.NotInstalled, "mVolt+ was not found");

            MVoltAdapterProfiles? adapter = Adapter();
            GpuTunerProfile? profile = adapter?.Profiles
                .FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));

            if (adapter is null || profile is null)
                return Done(GpuTunerApplyStatus.UnknownProfile, $"mVolt+ has no profile {profileId}");

            if (string.Equals(adapter.LastAppliedProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
                return Done(GpuTunerApplyStatus.AlreadyApplied, profile.Name);

            return new MVoltClient(install).ApplyProfileAsync(profile, cancellationToken);
        }

        private MVoltAdapterProfiles? Adapter() =>
            _install.Value is { } install
                ? MVoltProfileCatalog.AdapterFor(MVoltProfileCatalog.Load(install.ProfilesDirectory), adapterId: null)
                : null;

        private static Task<GpuTunerApplyResult> Done(GpuTunerApplyStatus status, string detail) =>
            Task.FromResult(new GpuTunerApplyResult(status, detail));
    }
}
