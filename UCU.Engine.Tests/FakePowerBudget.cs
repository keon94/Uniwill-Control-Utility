using UCU.Hardware.Devices;
using UCU.Hardware.Gpu;

namespace UCU.Engine.Tests;

/// <summary>A power budget the test moves by hand; null is unreadable.</summary>
public sealed class FakePowerBudget : INvApiPowerBudget
{
    public int? F7 { get; set; } = 150_000;

    public GpuPowerBudgetState Read() =>
        F7 is { } f7 ? new(f7, 425_000, null) : new(null, null, "NvAPI_Initialize failed");

    public GpuPowerBudgetState Set(GpuPowerBudget target) => throw new NotSupportedException();

    public GpuPowerBudgetState Restore(GpuPowerBudget baseline, GpuPowerBudget applied) => throw new NotSupportedException();
}

/// <summary>Firmware events the test raises by hand.</summary>
public sealed class FakeFirmwareEvents : IFirmwareEvents, IDisposable
{
    private Action<uint>? _raised;

    public bool Listening => _raised is not null;

    public IDisposable Listen(Action<uint> raised)
    {
        _raised = raised;
        return this;
    }

    public void Raise(uint code) => _raised?.Invoke(code);

    public void Dispose() => _raised = null;
}
