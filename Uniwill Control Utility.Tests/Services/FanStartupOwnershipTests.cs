using System;
using System.IO;
using System.Linq;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// Who drives the fans. A Default, and a profile that names no fan curve, hand them to
/// the EC firmware, and no writer of the Fan Control page's settings may fight that
/// (field, 2026-11-02: "Office applied" with the fans blasting the page's Full Speed
/// curve). A profile at most names one of the page's curves: a silent copy of the page
/// in the profile once reset it to Balanced on every apply (2026-12-14).
/// </summary>
public sealed class FanStartupOwnershipTests
{
    [Fact]
    public void StartupFanApply_IsGatedOnThePresetNotOwningTheFans()
    {
        string source = ReadAppFile("Views", "Windows", "MainWindow.xaml.cs");

        Assert.Contains(
            "bool fansOwnedByPreset = PresetFans.FirmwareRunsUnder(PresetProfiles.RunningKey);",
            source,
            StringComparison.Ordinal);

        // Both apply paths (smart-fan start and the plain curve write) must sit
        // behind that gate; an ungated else branch is the bug returning.
        Assert.Contains("if (settings.EcSmartFanMode && !fansOwnedByPreset)", source, StringComparison.Ordinal);
        Assert.Contains("else if (!fansOwnedByPreset)", source, StringComparison.Ordinal);

        // The ownership decision leaves a breadcrumb: the field log has to say
        // which writer owned the fans on that boot, or the next report is blind.
        Assert.Contains("[Fan] startup fan owner: ", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PageSavedSettings_DoNotOverrideThePreset_OutsideTheStartupApply()
    {
        // The startup apply is not the only writer of the Fan Control page's saved
        // settings: the Adaptive override lift gives the fans back, and the page's own
        // Load restarts Smart Fan Mode. Both run long after boot and both used to
        // write the page's curve over a stock preset - the EC then ran Full Speed
        // while the UI claimed Office/Gaming/Turbo was driving the fans.
        string applier = ReadAppFile("Services", "DeviceApplier.cs");
        int start = applier.IndexOf("public async Task DisableEcFanOverrideAsync", StringComparison.Ordinal);
        Assert.True(start > 0, "DisableEcFanOverrideAsync not found");
        int end = applier.IndexOf("\n        }", start, StringComparison.Ordinal);
        string liftBody = applier.Substring(start, end - start);

        Assert.Contains("PresetFans.ApplyAsync(PresetProfiles.RunningHalf, _fan)", liftBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyFanPageSettingsAsync", liftBody, StringComparison.Ordinal);

        string page = ReadAppFile("Views", "Pages", "FanControl.xaml.cs");
        Assert.Contains(
            "if (settings.EcSmartFanMode && _fan is not null && !_deviceApplier.IsManualControlLocked && !PresetFans.OnFirmware)",
            page,
            StringComparison.Ordinal);
    }

    [Fact]
    public void EveryPresetApply_SelectsTheHalfsCurves_ThenSettlesTheFansAndTheLights()
    {
        // Defaults included: whatever the preset before it set must not stay. The preset only
        // names a curve of the page, selected first - never a copy it took when it was saved
        // (that copy reset the page to Balanced on every startup, 2026-12-14).
        string source = ReadAppFile("Services", "PresetProfileApplier.cs");
        string body = MethodBody(source, "private static async Task ApplySelectionAsync");

        int select = body.IndexOf("PresetCurves.Select(preset);", StringComparison.Ordinal);
        Assert.True(select > 0, "the half's curves are not selected");
        Assert.True(body.IndexOf("await PresetFans.ApplyAsync(preset)", StringComparison.Ordinal) > select);
        Assert.Contains("ApplyPresetLighting(selection.Profile)", body, StringComparison.Ordinal);
        Assert.Contains("GpuTuner.QueueSystemProfile(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("return;", body, StringComparison.Ordinal);
        Assert.DoesNotContain("HasFanChanges", source, StringComparison.Ordinal);
        Assert.DoesNotContain("FanUnifiedPreset", ReadAppFile("Models", "CustomPreset.cs"), StringComparison.Ordinal);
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
    [Fact]
    public void StartupPresetApplyIsUnconditional()
    {
        // The "Apply on startup" option is gone (2026-11-02): a relaunch must
        // never leave the EC on the previous session's values while the UI says
        // the saved preset is active. No setting may gate the apply again.
        string source = ReadAppFile("Views", "Windows", "MainWindow.xaml.cs");

        int start = source.IndexOf("internal static async Task ApplyOnStart()", StringComparison.Ordinal);
        Assert.True(start > 0, "ApplyOnStart not found");
        int end = source.IndexOf("internal static", start + 40);
        string body = end > 0 ? source.Substring(start, end - start) : source.Substring(start);

        Assert.DoesNotContain("Settings.Default.ApplyOnStart", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Settings.Default.ApplyOnStart", source, StringComparison.Ordinal);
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
