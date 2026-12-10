using Uniwill_Control_Utility.Services.MVolt;

namespace Uniwill_Control_Utility.Tests.Services.MVolt;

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
            new MVoltAdapterProfiles("pci-old", "GPU", Array.Empty<MVoltProfile>()),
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
    public void ParseStatus_ReadsTheActiveProfileAndAdapter()
    {
        var status = MVoltClient.ParseStatus("""{"adapter_id":"pci-2c1810de","active_profile":"Locked OC","core_offset_mhz":400}""");

        Assert.Equal(new MVoltStatus("pci-2c1810de", "Locked OC"), status);
    }
}
