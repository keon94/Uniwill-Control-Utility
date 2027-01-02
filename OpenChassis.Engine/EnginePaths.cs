namespace OpenChassis.Engine
{
    /// <summary>Where the engine writes its log.</summary>
    public static class EnginePaths
    {
        /// <summary>
        /// Service logs go to ProgramData: the service runs as LocalSystem, and a log
        /// under the user's profile is unreadable for support of a machine where the
        /// user never started the app.
        /// </summary>
        public static string ServiceLogDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenChassis", "engine");

        /// <summary>--console logs go to the user's local app data, so a dev run needs no elevation.</summary>
        public static string ConsoleLogDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenChassis", "engine");

        public static string ResolveLogDirectory(EngineRuntimeOptions options, bool isService) =>
            options.LogDirectory
                ?? (isService ? ServiceLogDirectory : ConsoleLogDirectory);
    }
}
