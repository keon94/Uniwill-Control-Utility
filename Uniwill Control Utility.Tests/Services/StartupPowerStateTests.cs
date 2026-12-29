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
        int restore = core.IndexOf("PresetIntentSource.BootRestore, startupPreset.Key", StringComparison.Ordinal);
        Assert.True(restore >= 0, "the preset restore");

        int firstReturn = core.IndexOf("return;", restore, StringComparison.Ordinal);
        int apply = core.IndexOf("ApplyPowerStateSettingsOnStartAsync();", restore, StringComparison.Ordinal);

        Assert.True(apply >= 0 && apply < firstReturn,
            "The preset path must apply the per-state GPU power saving and refresh rate before it returns.");
    }

    /// <summary>
    /// The charger can move while UCU is closed: on 2026-12-29 it started on battery with the
    /// plugged-in preset. After a crash the safe preset must win.
    /// </summary>
    [Fact]
    public void Restore_PrefersThePresetOfThePowerSource_ExceptAfterACrash()
    {
        Assert.Contains("ChooseStartupPreset(afterCrash: interruptedPreset is not null)", StartupCore(), StringComparison.Ordinal);

        string choice = Method("private static PresetSelection? ChooseStartupPreset(bool afterCrash)");
        Assert.Contains("Settings.Default.EnableAutoNavigation && !afterCrash", choice, StringComparison.Ordinal);
        Assert.Contains("PowerStateSettings.For(PowerSource.Read()).Preset", choice, StringComparison.Ordinal);

        // A BootRestore saves nothing itself, and the saved key names the running preset.
        Assert.Contains("Settings.Default.presetProfile = automated.Key;", choice, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyPath_StillAppliesThem()
    {
        string core = StartupCore();
        int legacy = core.IndexOf("// Legacy path", StringComparison.Ordinal);

        Assert.True(legacy >= 0);
        Assert.Contains("ApplyPowerStateSettingsOnStartAsync();", core.Substring(legacy), StringComparison.Ordinal);
    }

    /// <summary>
    /// Explorer hung at logon on 5 of 13 boots (2026-12-12), about 2 s after the startup GPU
    /// power-saving apply ran in the middle of its start. The helper waits for the shell
    /// before it reads the source, and startup does not wait for the helper.
    /// </summary>
    [Fact]
    public void Helper_WaitsForTheShell_BeforeItReadsTheSource()
    {
        string helper = Helper();
        int wait = helper.IndexOf("ShellReady.WaitAsync(", StringComparison.Ordinal);

        Assert.True(wait >= 0 && wait < helper.IndexOf("PowerSource.Read()", StringComparison.Ordinal));
        Assert.DoesNotContain("await ApplyPowerStateSettingsOnStartAsync();", StartupCore(), StringComparison.Ordinal);
    }

    [Fact]
    public void Helper_ReadsTheSourceOnce_ForBothSettings()
    {
        string helper = Helper();

        Assert.Equal(1, Count(helper, "PowerSource.Read()"));
        Assert.Contains("PowerStateSettings.For(PowerSource.Read())", helper, StringComparison.Ordinal);
        Assert.Contains("choices.GpuPowerSaving", helper, StringComparison.Ordinal);
        Assert.Contains("choices.RefreshRateHz", helper, StringComparison.Ordinal);
    }

    private static string StartupCore() => Method("private static async Task ApplyOnStartCore()");

    private static string Helper() => Method("private static async Task ApplyPowerStateSettingsOnStartAsync()");

    private static string Method(string signature)
    {
        string source = ReadMainWindow();
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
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
