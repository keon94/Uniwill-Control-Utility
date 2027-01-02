using OpenChassis.Hardware.Gpu;

namespace OpenChassis.Engine.Tests;

/// <summary>A power budget the test moves by hand; null is unreadable.</summary>
public sealed class FakePowerBudget : INvApiPowerBudget
{
    public int? F7 { get; set; } = 150_000;

    public GpuPowerBudgetState Read() =>
        F7 is { } f7 ? new(f7, 425_000, null) : new(null, null, "NvAPI_Initialize failed");

    public GpuPowerBudgetState Set(GpuPowerBudget target) => throw new NotSupportedException();

    public GpuPowerBudgetState Restore(GpuPowerBudget baseline, GpuPowerBudget applied) => throw new NotSupportedException();
}
