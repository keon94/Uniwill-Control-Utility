using System.Runtime.CompilerServices;

namespace OpenChassis.Tests;

/// <summary>Points the app's config store at a throwaway file, so no test reads or writes the user's settings.</summary>
internal static class TestConfigDatabase
{
    [ModuleInitializer]
    internal static void Isolate() =>
        Environment.SetEnvironmentVariable("OPENCHASSIS_CONFIG_DB",
            Path.Combine(Path.GetTempPath(), "openchassis-tests", $"{Environment.ProcessId}.db"));
}
