using OpenChassis.GpuTuners;
using OpenChassis.GpuTuners.MVolt;

namespace OpenChassis.Tests.Services.GpuTuners;

public sealed class MVoltProfileCatalogTests
{
    private const string AdapterFile = """
        {
          "schema": 3,
          "adapter_id": "pci-2c1810de-60521d05",
          "gpu_name": "NVIDIA GeForce RTX 5090 Laptop GPU",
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
    }

    [Fact]
    public void ForAdapter_FallsBackToTheFirstAdapterWithProfiles()
    {
        var adapters = new[]
        {
            new MVoltAdapterProfiles("pci-old", "GPU", Array.Empty<GpuTunerProfile>()),
            MVoltProfileCatalog.TryParse(AdapterFile)!,
        };

        Assert.Equal(2, MVoltProfileCatalog.ForAdapter(adapters, "pci-unknown").Count);
        Assert.Empty(MVoltProfileCatalog.ForAdapter(adapters, "PCI-OLD"));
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

    [Fact]
    public void Load_AGoneFolderReadsAsNoProfiles()
    {
        // Field, 2026-12-19: a scoop update moved mVolt+ to a version folder without
        // Data\profiles while OpenChassis ran, and the Presets page crashed on the missing folder.
        string gone = Path.Combine(Path.GetTempPath(), "mvolt-profiles-" + Guid.NewGuid().ToString("N"));

        Assert.Empty(MVoltProfileCatalog.Load(gone));
        Assert.Empty(MVoltProfileCatalog.Load(null));
    }
}
