namespace OpenChassis.GpuTuners
{
    /// <summary>
    /// A GPU tuning tool outside OpenChassis. When it is the chosen GPU tuner, it owns the GPU's
    /// clocks and power: OpenChassis writes nothing to the GPU, and a preset asks the tuner to apply
    /// the profile its cooling half names.
    ///
    /// Profiles are optional: a tuner without them has one setup, which it applies when
    /// asked with no profile id.
    /// </summary>
    public interface IExternalGpuTuner
    {
        /// <summary>Stable key saved in OpenChassis' settings to remember the choice. Never changes once shipped.</summary>
        string Id { get; }

        /// <summary>The tool's name as its users know it.</summary>
        string DisplayName { get; }

        bool IsInstalled { get; }

        /// <summary>Whether the tool keeps named profiles to choose from.</summary>
        bool SupportsProfiles { get; }

        /// <summary>The tool's saved profiles; empty when it has none. Reads only: starts nothing.</summary>
        IReadOnlyList<GpuTunerProfile> Profiles();

        /// <summary>
        /// Applies <paramref name="profileId"/> (null for a tool without profiles) and waits
        /// for the tool to finish.
        /// </summary>
        Task<GpuTunerApplyResult> ApplyAsync(string? profileId, CancellationToken cancellationToken = default);
    }

    /// <summary>A profile a tuner keeps: applied by id, shown by name.</summary>
    public sealed record GpuTunerProfile(string Id, string Name);

    public enum GpuTunerApplyStatus
    {
        Applied,
        NotInstalled,
        /// <summary>The id names no profile the tool still has.</summary>
        UnknownProfile,
        Failed,
    }

    /// <summary>
    /// What an apply did. <see cref="Detail"/> is the applied profile's name, or why it did not
    /// apply, in words fit for a log line.
    /// </summary>
    public sealed record GpuTunerApplyResult(GpuTunerApplyStatus Status, string Detail)
    {
        public bool Succeeded => Status == GpuTunerApplyStatus.Applied;
    }
}
