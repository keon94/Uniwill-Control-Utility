using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

/// <summary>
/// After an unclean shutdown UCU starts in Office (Default), once per crash: a relaunch
/// in the same boot must keep the preset the owner picked since.
/// </summary>
public sealed class CrashRecoveryTests
{
    [Fact]
    public void ACrashNotYetHandled_Recovers()
    {
        Assert.True(CrashRecovery.ShouldRecover(8148, null));
        Assert.True(CrashRecovery.ShouldRecover(8148, 7001));
    }

    [Fact]
    public void ACleanBootOrAHandledCrash_StartsNormally()
    {
        Assert.False(CrashRecovery.ShouldRecover(null, null));
        Assert.False(CrashRecovery.ShouldRecover(null, 8148));
        Assert.False(CrashRecovery.ShouldRecover(8148, 8148));
    }

    [Fact]
    public void TheSafePresetIsOfficesDefault()
    {
        Assert.Equal("Office", CrashRecovery.SafePresetKey);
    }
}