using System;
using System.IO;
using System.Linq;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// The startup preset restore must not run before the CPU family is known (field,
/// 2026-12-10).
///
/// App startup runs hardware detection and the startup apply as parallel Phase 1
/// tasks. The restore reached the command builder while Family.TYPE was still
/// Unknown, so every launch logged "CPU part skipped: processor family is
/// Unknown": the saved preset's SMU limits, Curve Optimizer and EC CPU limits
/// never went out, only the firmware mode. That included a Default's stock-curve
/// CO reset, which crash recovery relies on. Both now await one shared detection.
/// </summary>
public sealed class StartupPlatformIdentityTests
{
    [Fact]
    public void PlatformIdentity_IsDetectedOnce_AndSharedByEveryCaller()
    {
        string app = ReadAppFile("App.xaml.cs");

        // One run per process: a second caller must await the first run, not start
        // its own (SkuResolver.Initialize marks itself done before it has a result).
        Assert.Contains("LazyThreadSafetyMode.ExecutionAndPublication", app, StringComparison.Ordinal);
        Assert.Contains("internal static Task PlatformIdentityDetected => _platformIdentity.Value;", app, StringComparison.Ordinal);

        // The family comes first: LaptopDetector and SkuResolver read the vendor.
        string detect = MethodBody(app, "private static void DetectPlatformIdentity()");
        int family = detect.IndexOf("Family.setCpuFamily();", StringComparison.Ordinal);
        int laptop = detect.IndexOf("LaptopDetector.Initialize();", StringComparison.Ordinal);
        int sku = detect.IndexOf("SkuResolver.Initialize();", StringComparison.Ordinal);
        Assert.True(family >= 0 && laptop > family && sku > family,
            "DetectPlatformIdentity must set the CPU family before the laptop and SKU lookups.");

        // It must never fault, or the restore awaiting it would be skipped outright.
        Assert.Contains("catch (Exception ex)", detect, StringComparison.Ordinal);

        // That is the only place detection runs: the hardware-detection task awaits
        // the shared run instead of calling setCpuFamily itself.
        Assert.Equal(1, Occurrences(app, "Family.setCpuFamily();"));
        Assert.Contains("await PlatformIdentityDetected;", MethodBody(app, "private static async Task DetectHardwareAsync"), StringComparison.Ordinal);
    }

    [Fact]
    public void StartupRestore_AwaitsThePlatformIdentity_BeforeItBuildsACommand()
    {
        string source = ReadAppFile("Views", "Windows", "MainWindow.xaml.cs");
        string body = MethodBody(source, "private static async Task ApplyOnStartCore()");

        int wait = body.IndexOf("await App.PlatformIdentityDetected;", StringComparison.Ordinal);
        Assert.True(wait >= 0, "ApplyOnStartCore must await App.PlatformIdentityDetected.");

        // Both restore paths (the saved preset and the legacy command string) come after it.
        int bootRestore = body.IndexOf("PresetIntentSource.BootRestore, savedPreset.Key", StringComparison.Ordinal);
        int directApply = body.IndexOf("PresetProfileApplier.ApplyProfileAsync(savedPreset.Key", StringComparison.Ordinal);
        int legacy = body.IndexOf("RyzenAdj_To_UCU.TranslateAsync(", StringComparison.Ordinal);
        Assert.True(bootRestore > wait, "The BootRestore request must come after the identity wait.");
        Assert.True(directApply > wait, "The arbiter-less apply must come after the identity wait.");
        Assert.True(legacy > wait, "The legacy command-string restore must come after the identity wait.");
    }

    [Fact]
    public void StartupApply_StillRunsAlongsideHardwareDetection()
    {
        // The wait is inside the restore, not a serial phase: Phase 1 keeps the
        // startup apply as its own task, so the engine ensure and the EC/keyboard
        // applies still overlap detection.
        string app = ReadAppFile("App.xaml.cs");
        Assert.Contains("await DetectHardwareAsync(monitoring);", app, StringComparison.Ordinal);
        Assert.Contains("await ApplyStartupSettingsAsync();", app, StringComparison.Ordinal);
        Assert.DoesNotContain("await PlatformIdentityDetected;", MethodBody(app, "private static async Task ApplyStartupSettingsAsync()"), StringComparison.Ordinal);
    }

    private static int Occurrences(string source, string value)
    {
        int count = 0;
        for (int at = source.IndexOf(value, StringComparison.Ordinal); at >= 0; at = source.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    // From the signature to the method's closing brace at class-member indentation.
    private static string MethodBody(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start > 0, signature + " not found");
        int end = source.IndexOf("\n        }", start, StringComparison.Ordinal);
        if (end < 0)
            end = source.Length;
        return source.Substring(start, end - start + 1);
    }

    private static string ReadAppFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepositoryRoot(), "Uniwill Control Utility" }.Concat(parts).ToArray()));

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
