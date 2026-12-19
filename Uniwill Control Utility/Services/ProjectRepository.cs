namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The GitHub repository this build comes from: keon94's fork, which ships its own builds.
    /// Every in-app link and the update check point here, so a fork build never offers the
    /// upstream installer, which would replace it. <c>build\msi-edit\MsiEdit.cs</c> writes the
    /// same address into Add/Remove Programs.
    /// </summary>
    public static class ProjectRepository
    {
        public const string Slug = "keon94/Uniwill-Control-Utility";

        public const string Url = "https://github.com/" + Slug;

        public const string LatestReleaseUrl = Url + "/releases/latest";

        /// <summary>The project documentation, kept in the repository's wiki folder.</summary>
        public const string WikiUrl = Url + "/tree/master/wiki";

        internal const string LatestReleaseApiUrl = "https://api.github.com/repos/" + Slug + "/releases/latest";
    }
}
