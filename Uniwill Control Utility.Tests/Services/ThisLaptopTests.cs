using UCU.Contracts;
using UCU.Platform;
using UCU.Platform.Devices;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Tests.Services;

[Collection("This laptop")]
public sealed class ThisLaptopTests : IDisposable
{
    public void Dispose() => TestLaptop.Use();

    [Fact]
    public void UntilTheEngineReports_EverythingOfAKnownVendorIsSupported()
    {
        ThisLaptop.Learn(new EngineInfoDto { EcAvailable = false }); // the EC did not answer

        Assert.True(ThisLaptop.Supports(LaptopFeatures.All));
    }

    [Fact]
    public void TheControlsFollowTheReport()
    {
        int changes = 0;
        void Count(object? sender, EventArgs e) => changes++;
        ThisLaptop.FeaturesChanged += Count;

        for (int i = 0; i < 2; i++)
            ThisLaptop.Learn(new EngineInfoDto { EcAvailable = true, Features = LaptopFeatures.Battery | LaptopFeatures.FanCurves });
        ThisLaptop.FeaturesChanged -= Count;

        Assert.Equal(1, changes);
        Assert.True(ThisLaptop.Supports(LaptopFeatures.FanCurves));
        Assert.True(ThisLaptop.Supports(LaptopFeatures.Lighting)); // the app's own
        Assert.False(ThisLaptop.Supports(LaptopFeatures.GpuMux));
    }

    [Fact]
    public void ALaptopNoVendorRecognises_IsGeneric()
    {
        ThisLaptop.Identify(new Machine("Some Brand", "Model 16", "Board", "", CpuVendor.Amd, ""));

        Assert.IsType<GenericDeviceVendor>(ThisLaptop.Vendor);
        Assert.Equal("Model 16", ThisLaptop.Chassis.Name);
        Assert.Equal(LaptopFeatures.None, ThisLaptop.Features);
        Assert.Null(ThisLaptop.StockMode(PresetCategory.Turbo, CoolingVariant.Air));
    }

    [Fact]
    public void WithoutStockLimits_ADefaultLeavesThePowerToTheSystem()
    {
        Assert.Contains("--slow-limit=75000", GamingDefault());

        ThisLaptop.Identify(Machine.Unknown);

        Assert.DoesNotContain(GamingDefault(), part => part.Contains("-limit=") || part.Contains("-temp="));

        static List<string> GamingDefault()
        {
            var parts = new List<string>();
            PresetProfileApplier.BuildSkuProfileCommand(PresetCategory.Gaming, parts, Family.ProcessorType.Amd_Apu);
            return parts;
        }
    }

    [Fact]
    public void WithoutStockLimits_AProfileWritesOnlyItsOwn()
    {
        var half = new CustomPreset { CpuPowerEnabled = false, CpuSustained = 120 };
        Assert.Equal(130, PresetProfileApplier.WithStockPower(half, PresetCategory.Turbo, CoolingVariant.Air).CpuSustained);

        ThisLaptop.Identify(Machine.Unknown);

        Assert.Same(half, PresetProfileApplier.WithStockPower(half, PresetCategory.Turbo, CoolingVariant.Air));
    }
}

/// <summary>Its tests change which laptop the whole process runs on, so nothing runs beside them.</summary>
[CollectionDefinition("This laptop", DisableParallelization = true)]
public sealed class ThisLaptopCollection
{
}
