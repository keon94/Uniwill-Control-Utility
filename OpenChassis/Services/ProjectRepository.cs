namespace OpenChassis.Services
{
    /// <summary>
    /// The app's GitHub repository. Every in-app link and the update check point here, and
    /// <c>build\msi-edit\MsiEdit.cs</c> writes the same address into Add/Remove Programs.
    /// </summary>
    public static class ProjectRepository
    {
        public const string Slug = "keon94/OpenChassisW";

        public const string Url = "https://github.com/" + Slug;

        public const string LatestReleaseUrl = Url + "/releases/latest";

        /// <summary>The project documentation, kept in the repository's wiki folder.</summary>
        public const string WikiUrl = Url + "/tree/master/wiki";

        /// <summary>The project this app began as a fork of.</summary>
        public const string OriginalUrl = "https://github.com/Uniwill-Control-Utility/Uniwill-Control-Utility";

        internal const string LatestReleaseApiUrl = "https://api.github.com/repos/" + Slug + "/releases/latest";
    }
}
