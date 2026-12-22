using System;
using System.IO;
using UCU.Storage;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// The app's one <see cref="IConfigStore"/>: <c>%APPDATA%\UCU\ucu.db</c>, or the file the
    /// <c>UCU_CONFIG_DB</c> environment variable names (tests and harnesses point it elsewhere,
    /// so they never touch the user's settings). Opened on first use.
    /// </summary>
    internal static class ConfigDatabase
    {
        private static readonly Lazy<IConfigStore> Opened = new(() => new SqliteConfigStore(DatabasePath));

        public static IConfigStore Store => Opened.Value;

        public static string DatabasePath =>
            Environment.GetEnvironmentVariable("UCU_CONFIG_DB") is { Length: > 0 } path
                ? path
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU", "ucu.db");
    }
}
