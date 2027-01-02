namespace OpenChassis.GpuTuners.MVolt
{
    /// <summary>
    /// Where mVolt+ is installed and where it keeps its saved profiles; null when no profile
    /// folder exists (a fresh install, or an update that left the old one behind).
    /// </summary>
    internal sealed record MVoltInstallation(string ExePath, string? ProfilesDirectory);

    /// <summary>
    /// Finds an mVolt+ install: on PATH (directly or through a scoop shim) or in scoop's
    /// default location. Profiles live in <c>Data\profiles</c> beside a portable install,
    /// otherwise in the user's application data. An install with profiles is preferred.
    /// </summary>
    internal static class MVoltLocator
    {
        public const string ExeName = "mVolt+.exe";

        public static MVoltInstallation? Find()
        {
            List<MVoltInstallation> installs = ExeCandidates()
                .Where(File.Exists)
                .Select(exe => new MVoltInstallation(exe, ProfilesDirectoryFor(exe)))
                .ToList();
            return installs.FirstOrDefault(install => install.ProfilesDirectory is not null) ?? installs.FirstOrDefault();
        }

        private static IEnumerable<string> ExeCandidates()
        {
            foreach (string dir in PathDirectories())
            {
                yield return Path.Combine(dir, ExeName);
                if (ShimTarget(Path.Combine(dir, "mvolt.shim")) is { } target)
                    yield return target;
            }

            string scoopRoot = Environment.GetEnvironmentVariable("SCOOP")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop");
            yield return Path.Combine(scoopRoot, "apps", "mvolt", "current", ExeName);
        }

        private static IEnumerable<string> PathDirectories() =>
            (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>The target of a scoop shim file (<c>path = "…\mVolt+.exe"</c>), or null.</summary>
        internal static string? ShimTarget(string shimFile)
        {
            if (!File.Exists(shimFile))
                return null;

            string? line = File.ReadLines(shimFile).FirstOrDefault(l => l.TrimStart().StartsWith("path", StringComparison.OrdinalIgnoreCase));
            int equals = line?.IndexOf('=') ?? -1;
            return equals < 0 ? null : line![(equals + 1)..].Trim().Trim('"');
        }

        private static string? ProfilesDirectoryFor(string exePath)
        {
            string installDir = Path.GetDirectoryName(exePath)!;
            var candidates = new[]
            {
                Path.Combine(installDir, "Data", "profiles"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "mVolt+", "profiles"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mVolt+", "profiles"),
            };
            return candidates.FirstOrDefault(Directory.Exists);
        }
    }
}
