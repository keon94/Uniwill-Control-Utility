using System.Collections;
using System.Linq;
using System.Resources;
using UCU.Platform;
using UCU.Vendors.Uniwill;

namespace Uniwill_Control_Utility.Tests.Services;

public class UniwillLaptopsTests
{
    [Theory]
    [InlineData("Eluktronics Inc.", "HYDROC-16 G2", "HYDROC-16", "Eluktronics HYDROC-16 G2")]
    [InlineData("SchenkerTechnologiesGmbH", "XMG NEO 16", "X6FR558Y", "XMG NEO 16 (A25)")]
    [InlineData("SchenkerTechnologiesGmbH", "XMG NEO 16", "XxAF5xxx (NB02)", "XMG NEO 16 (M26)")]
    [InlineData("MECHREVO", "", "YAOSHI Series-X6AR55xY", "Mechrevo Aurora 16 Ultra")]
    [InlineData("Some Brand", "Model 16", "X6FR558Y", "Model 16")]
    [InlineData("", "", "", "Unknown laptop")]
    public void AMachine_IsIdentified_ByItsMakerAndBoard(string maker, string model, string board, string name)
    {
        Assert.Equal(name, UniwillLaptops.Identify(new Machine(maker, model, board, "", CpuVendor.Amd, "")).Name);
    }

    [Theory]
    [InlineData(CpuVendor.Amd)]
    [InlineData(CpuVendor.Intel)]
    public void EveryPowerMode_StaysWithinTheChassis(CpuVendor cpu)
    {
        foreach (Chassis chassis in UniwillLaptops.All)
        {
            PowerTable power = chassis.Power(Machine.Unknown with { Cpu = cpu });

            // Turbo once carried no CPU limits at all, and was written as 0 W.
            foreach (PowerMode mode in new[] { power.Office, power.Gaming, power.TurboOnAir, power.TurboOnWater })
            {
                PowerCeiling ceiling = mode == power.TurboOnWater ? power.Water : power.Air;
                Assert.InRange(mode.CpuSustained, 1, ceiling.CpuSustained);
                Assert.InRange(mode.CpuBoost, mode.CpuSustained, ceiling.CpuBoost);
                Assert.InRange(mode.GpuTgp, 1, ceiling.GpuTgp);
            }
        }
    }

    [Fact]
    public void EveryPicture_ShipsWithTheApp()
    {
        var app = typeof(App).Assembly;
        using var resources = new ResourceReader(app.GetManifestResourceStream($"{app.GetName().Name}.g.resources")!);
        var shipped = resources.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).ToHashSet();

        foreach (Chassis chassis in UniwillLaptops.All)
            Assert.Contains($"assets/laptops/{chassis.Picture}".ToLowerInvariant(), shipped);
    }
}
