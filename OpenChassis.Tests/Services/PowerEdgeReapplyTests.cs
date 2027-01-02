using System;
using System.IO;
using System.Linq;

namespace OpenChassis.Tests.Services;

/// <summary>
/// The power-edge re-apply (which makes the battery envelope clamp take effect
/// when the charger is unplugged) must yield only to an automation that will
/// actually apply something on THAT edge.
///
/// The first version yielded to the automation master switch
/// (EnableAutoNavigation) alone. With the automation enabled but the edge's
/// preset set to "None" - the common case - nothing applied, and the saved
/// Custom preset kept its AC power numbers after unplugging: the gap the hook
/// exists to close.
/// </summary>
public sealed class PowerEdgeReapplyTests
{
    [Fact]
    public void ReapplyYieldsToTheEdgesOwnAutomation_NotTheMasterSwitch()
    {
        string source = ReadAppFile("Services", "WatcherHubService.cs");

        int start = source.IndexOf("private static async Task ReapplyPresetForPowerEdgeAsync", StringComparison.Ordinal);
        Assert.True(start > 0, "ReapplyPresetForPowerEdgeAsync not found");
        int end = source.IndexOf("private void OnSessionSwitch", start, StringComparison.Ordinal);
        string body = source.Substring(start, end - start);

        // The gate reads the edge's own preset; HasPreset treats "None" as "no automation"
        // (PowerStateSettingsTests).
        Assert.Contains("PowerStateSettings.For(change.Source).HasPreset", body, StringComparison.Ordinal);

        // And it must not be a bare master-switch early return.
        Assert.DoesNotContain(
            "if (Properties.Settings.Default.EnableAutoNavigation)\n                    return;",
            body.Replace("\r\n", "\n"),
            StringComparison.Ordinal);
    }

    private static string ReadAppFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepositoryRoot(), "OpenChassis" }.Concat(parts).ToArray()));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "OpenChassis")) &&
                File.Exists(Path.Combine(directory.FullName, "OpenChassis.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
