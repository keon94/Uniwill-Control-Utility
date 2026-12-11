using System;
using System.IO;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

public sealed class DisplayTargetSelectorTests
{
    // The field layout from 2026-12-10: the panel's path comes first, but Screen.AllScreens
    // lists the MSI on DISPLAY6 first. The old index walk paired the panel's target with
    // screen 0 and wrote every "internal panel" refresh rate to the external monitor.
    private static readonly DisplayPath[] FieldPaths =
    [
        new(@"\\.\DISPLAY1", IsInternal: true),   // NE160QDM-NM9, the built-in panel
        new(@"\\.\DISPLAY6", IsInternal: false),  // Optix MAG27CQ, HDMI
        new(@"\\.\DISPLAY2", IsInternal: false),  // U2879G6, DisplayPort
    ];

    private static readonly string[] FieldScreens = [@"\\.\DISPLAY6", @"\\.\DISPLAY1", @"\\.\DISPLAY2"];

    [Fact]
    public void InternalPanel_FollowsThePathsGdiName_NotTheScreenOrder()
    {
        Assert.Equal(@"\\.\DISPLAY1", DisplayTargetSelector.InternalPanel(FieldPaths, FieldScreens));
    }

    [Fact]
    public void InternalPanel_IsNull_WhenNoBuiltInPathIsActive()
    {
        DisplayPath[] externalOnly = [new(@"\\.\DISPLAY6", false), new(@"\\.\DISPLAY2", false)];

        Assert.Null(DisplayTargetSelector.InternalPanel(externalOnly, [@"\\.\DISPLAY6", @"\\.\DISPLAY2"]));
    }

    [Fact]
    public void InternalPanel_IsNull_WhenThePanelsSourceIsNotAnAttachedScreen()
    {
        Assert.Null(DisplayTargetSelector.InternalPanel(FieldPaths, [@"\\.\DISPLAY6", @"\\.\DISPLAY2"]));
    }

    [Fact]
    public void InternalPanel_IgnoresCase()
    {
        Assert.Equal(@"\\.\DISPLAY1", DisplayTargetSelector.InternalPanel(FieldPaths, [@"\\.\display1"]));
    }

    [Theory]
    [InlineData(@"\\.\DISPLAY1", true)]
    [InlineData(@"\\.\DISPLAY6", false)]
    [InlineData(@"\\.\DISPLAY2", false)]
    [InlineData(@"\\.\DISPLAY9", false)]
    [InlineData(null, false)]
    public void IsInternal_ByName(string? deviceName, bool expected)
    {
        Assert.Equal(expected, DisplayTargetSelector.IsInternal(FieldPaths, deviceName));
    }

    [Fact]
    public void LaptopScreen_IsThePanel_WhenAttached()
    {
        Assert.Equal(@"\\.\DISPLAY1", DisplayTargetSelector.LaptopScreen(FieldPaths, FieldScreens, @"\\.\DISPLAY6"));
    }

    [Fact]
    public void LaptopScreen_FallsBackToPrimary_WhenThePanelIsDetached()
    {
        DisplayPath[] externalOnly = [new(@"\\.\DISPLAY6", false)];

        Assert.Equal(@"\\.\DISPLAY6", DisplayTargetSelector.LaptopScreen(externalOnly, [@"\\.\DISPLAY6"], @"\\.\DISPLAY6"));
    }

    [Fact]
    public void DisplayLookups_NoLongerLineUpTargetsAgainstScreensByIndex()
    {
        string display = File.ReadAllText(Path.Combine(RepositoryRoot(), "Uniwill Control Utility", "Scripts", "Misc", "Display.cs"));

        Assert.DoesNotContain("GetAllDevices()", display, StringComparison.Ordinal);
        Assert.DoesNotContain("monitorDevicePath ==", display, StringComparison.Ordinal);
        Assert.Equal(3, CountOf(display, "GetActiveDisplayPaths()"));
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Uniwill Control Utility.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
