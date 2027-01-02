namespace OpenChassis.Platform
{
    /// <summary>
    /// One laptop model: how to recognise it, and what OpenChassis has to know about it. A vendor project
    /// defines one per model, so supporting another laptop means adding one of these.
    /// </summary>
    public sealed record Chassis
    {
        public required string Name { get; init; }

        public required Func<Machine, bool> Matches { get; init; }

        /// <summary>
        /// Its stock power limits; null when they are not known. A model sold with several CPUs or
        /// GPUs picks by machine.
        /// </summary>
        public Func<Machine, PowerTable?> Power { get; init; } = _ => null;

        /// <summary>Its picture, as a path under the app's Assets/Laptops; null shows none.</summary>
        public string? Picture { get; init; }

        /// <summary>The maker's driver page for a machine; null when there is none.</summary>
        public Func<Machine, string?> DriverPage { get; init; } = _ => null;
    }
}
