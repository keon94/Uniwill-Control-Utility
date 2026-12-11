using System;
using System.IO;
using System.Linq;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// Startup applies the Automations page's per-power-state choices (GPU power saving, the
/// internal panel's refresh rate) on every path. The saved-preset restore used to return
/// before them, and a saved preset always exists (crash recovery sets Office), so after
/// every launch the panel kept what Windows restored. On 2026-12-10 that was 60 Hz on AC
/// with "plugged in" set to 240 Hz, until the next charger change. The startup routine is
/// WPF- and hardware-bound, so these tests pin its shape.
/// </summary>
public sealed class StartupPowerStateTests
{
    [Fact]
    public void PresetRestorePath_AppliesThePowerStateSettings_BeforeItReturns()
    {
        string core = StartupCore();
        int restore = core.IndexOf("PresetIntentSource.BootRestore, savedPreset.Key", StringComparison.Ordinal);
        Assert.True(restore >= 0, "the saved-preset restore");

        int firstReturn = core.IndexOf("return;", restore, StringComparison.Ordinal);
        int apply = core.IndexOf("await ApplyPowerStateSettingsOnStartAsync();", restore, StringComparison.Ordinal);

        Assert.True(apply >= 0 && apply < firstReturn,
            "The preset path must apply the per-state GPU power saving and refresh rate before it returns.");
    }

    [Fact]
    public void LegacyPath_StillAppliesThem()
    {
        string core = StartupCore();
        int legacy = core.IndexOf("// Legacy path", StringComparison.Ordinal);

        Assert.True(legacy >= 0);
        Assert.Contains("await ApplyPowerStateSettingsOnStartAsync();", core.Substring(legacy), StringComparison.Ordinal);
    }

    [Fact]
    public void Helper_ReadsTheLineOnce_ForBothSettings()
    {
        string source = ReadMainWindow();
        int start = source.IndexOf("private static async Task ApplyPowerStateSettingsOnStartAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string helper = source.Substring(start, source.IndexOf("\n        }", start, StringComparison.Ordinal) - start);

        Assert.Equal(1, Count(helper, "SystemInformation.PowerStatus"));
        Assert.Contains("Settings.Default.GpuPowerSavingBattery", helper, StringComparison.Ordinal);
        Assert.Contains("Settings.Default.GpuPowerSavingPluggedIn", helper, StringComparison.Ordinal);
        Assert.Contains("Settings.Default.RefreshRateBattery", helper, StringComparison.Ordinal);
        Assert.Contains("Settings.Default.RefreshRatePluggedIn", helper, StringComparison.Ordinal);
    }

    private static string StartupCore()
    {
        string source = ReadMainWindow();
        int start = source.IndexOf("private static async Task ApplyOnStartCore()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        return source.Substring(start, source.IndexOf("\n        }", start, StringComparison.Ordinal) - start);
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string ReadMainWindow() =>
        File.ReadAllText(Path.Combine(RepositoryRoot(), "Uniwill Control Utility", "Views", "Windows", "MainWindow.xaml.cs"));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility")) &&
                File.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
