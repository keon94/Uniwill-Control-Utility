using OpenChassis.Core.Supervision;

namespace OpenChassis.Core.Tests.Supervision;

/// <summary>
/// The autostart reconcile rule. The two failure directions are both field-shaped: an
/// installed user whose task is missing (uninstall removed it, the settings file survived)
/// gets no logon entry while the Settings row reads ON, and a toggle switched off must not
/// leave a task pointing at an exe that may no longer exist.
/// </summary>
public sealed class AutostartPolicyTests
{
    private const string CurrentExe = @"C:\Program Files\OpenChassis\current\OpenChassis.exe";

    [Fact]
    public void EnabledButTheTaskIsGone_Registers()
    {
        // The reinstall case: uninstall deleted "OpenChassis Autostart", StartOnBoot is still true.
        Assert.Equal(
            AutostartReconcileAction.Register,
            AutostartPolicy.Decide(enabled: true, registeredActionPath: null, expectedActionPath: CurrentExe));
    }

    [Fact]
    public void EnabledAndTheTaskPointsHere_LeavesItAlone()
    {
        Assert.Equal(
            AutostartReconcileAction.None,
            AutostartPolicy.Decide(enabled: true, registeredActionPath: CurrentExe, expectedActionPath: CurrentExe));
    }

    [Theory]
    [InlineData(@"C:\Program Files\OpenChassis\current\OPENCHASSIS.EXE", AutostartReconcileAction.None)]  // case only
    [InlineData(@"D:\Other\OpenChassis.exe", AutostartReconcileAction.Register)]                                        // moved install
    [InlineData("", AutostartReconcileAction.Register)]                                                                             // empty action
    public void Enabled_ComparesTheActionPathCaseInsensitively(string registered, AutostartReconcileAction expected)
    {
        Assert.Equal(
            expected,
            AutostartPolicy.Decide(enabled: true, registeredActionPath: registered, expectedActionPath: CurrentExe));
    }

    [Fact]
    public void DisabledWithoutATask_DoesNothing()
    {
        Assert.Equal(
            AutostartReconcileAction.None,
            AutostartPolicy.Decide(enabled: false, registeredActionPath: null, expectedActionPath: CurrentExe));
    }

    [Theory]
    [InlineData(CurrentExe)]
    [InlineData(@"D:\Other\OpenChassis.exe")] // the name is ours, whatever it points at
    public void DisabledWithATask_RemovesIt(string registered)
    {
        Assert.Equal(
            AutostartReconcileAction.Unregister,
            AutostartPolicy.Decide(enabled: false, registeredActionPath: registered, expectedActionPath: CurrentExe));
    }
}
