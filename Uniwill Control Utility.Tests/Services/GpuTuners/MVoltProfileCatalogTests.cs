using UCU.GpuTuners;
using UCU.GpuTuners.MVolt;

namespace Uniwill_Control_Utility.Tests.Services.GpuTuners;

public sealed class MVoltProfileCatalogTests
{
    private const string AdapterFile = """
        {
          "schema": 3,
          "adapter_id": "pci-2c1810de-60521d05",
          "gpu_name": "NVIDIA GeForce RTX 5090 Laptop GPU",
          "last_applied_profile_id": "c3a34ce4",
          "profiles": [
            { "id": "C866CBB5", "name": "Stock", "controls": {} },
            { "id": "C3A34CE4", "name": "Locked OC", "controls": {} },
            { "id": "", "name": "no id" }
          ]
        }
        """;

    [Fact]
    public void TryParse_ReadsTheAdapterAndItsNamedProfiles()
    {
        var adapter = MVoltProfileCatalog.TryParse(AdapterFile)!;

        Assert.Equal("pci-2c1810de-60521d05", adapter.AdapterId);
        Assert.Equal(new[] { "Stock", "Locked OC" }, adapter.Profiles.Select(p => p.Name));
        Assert.Equal("c3a34ce4", adapter.LastAppliedProfileId);
    }

    [Fact]
    public void AdapterFor_FallsBackToTheFirstAdapterWithProfiles()
    {
        var adapters = new[]
        {
            new MVoltAdapterProfiles("pci-old", "GPU", Array.Empty<GpuTunerProfile>()),
            MVoltProfileCatalog.TryParse(AdapterFile)!,
        };

        Assert.Equal(2, MVoltProfileCatalog.AdapterFor(adapters, "pci-unknown")!.Profiles.Count);
        Assert.Empty(MVoltProfileCatalog.AdapterFor(adapters, "PCI-OLD")!.Profiles);
    }

    [Fact]
    public async Task Apply_LeavesMVoltAlone_ForTheProfileItLastApplied()
    {
        string dir = Directory.CreateTempSubdirectory("mvolt-profiles").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "gpu.json"), AdapterFile);
            // The exe does not exist: an apply that tried to start mVolt+ would fail.
            var tuner = new MVoltTuner(() => new MVoltInstallation(Path.Combine(dir, "missing.exe"), dir));

            var again = await tuner.ApplyAsync("C3A34CE4");

            Assert.Equal(GpuTunerApplyStatus.AlreadyApplied, again.Status);
            Assert.Equal("Locked OC", again.Detail);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_SkipsMVoltBackups()
    {
        string dir = Directory.CreateTempSubdirectory("mvolt-profiles").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "gpu.json"), AdapterFile);
            File.WriteAllText(Path.Combine(dir, "gpu.json.bak"), AdapterFile);
            File.WriteAllText(Path.Combine(dir, "gpu.json.before-power-cap.json"), AdapterFile);

            Assert.Single(MVoltProfileCatalog.Load(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
