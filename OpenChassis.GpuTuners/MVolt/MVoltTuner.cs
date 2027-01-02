namespace OpenChassis.GpuTuners.MVolt
{
    /// <summary>
    /// mVolt+, an NVIDIA tuning tool with a command line. It keeps named profiles per GPU in
    /// JSON files, which are read directly; applying one runs <c>mVolt+ --profile &lt;id&gt;</c>.
    /// The install is looked up on every use, not once per run: an update (scoop moves
    /// <c>current</c> to a new version folder) can move it, profiles included, while OpenChassis runs.
    /// </summary>
    internal sealed class MVoltTuner : IExternalGpuTuner
    {
        internal const string TunerId = "mvolt";

        public string Id => TunerId;

        public string DisplayName => "mVolt+";

        public bool IsInstalled => MVoltLocator.Find() is not null;

        public bool SupportsProfiles => true;

        /// <summary>The profiles of the first GPU that has any (mVolt+ keeps one file per adapter); none when its folder is gone.</summary>
        public IReadOnlyList<GpuTunerProfile> Profiles() => ProfilesOf(MVoltLocator.Find());

        public Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default)
        {
            if (MVoltLocator.Find() is not { } install)
                return Task.FromResult(new GpuTunerApplyResult(GpuTunerApplyStatus.NotInstalled, "mVolt+ was not found"));

            GpuTunerProfile? profile = ProfilesOf(install)
                .FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));

            return profile is null
                ? Task.FromResult(new GpuTunerApplyResult(GpuTunerApplyStatus.UnknownProfile, $"mVolt+ has no profile {profileId}"))
                : new MVoltClient(install, ExternalGpuTuners.Host).ApplyProfileAsync(profile, cancellationToken);
        }

        private static IReadOnlyList<GpuTunerProfile> ProfilesOf(MVoltInstallation? install) =>
            install is null
                ? Array.Empty<GpuTunerProfile>()
                : MVoltProfileCatalog.ForAdapter(MVoltProfileCatalog.Load(install.ProfilesDirectory), adapterId: null);
    }
}
