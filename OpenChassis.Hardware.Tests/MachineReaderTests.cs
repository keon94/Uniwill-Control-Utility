using OpenChassis.Platform;

namespace OpenChassis.Hardware.Tests;

public sealed class MachineReaderTests
{
    [Fact]
    public void AMachine_ReportsItsMakerAndItsAcpiDevices()
    {
        Machine machine = MachineReader.Read();

        Assert.NotEqual("", machine.Manufacturer);
        Assert.NotEmpty(machine.AcpiDevices);
        Assert.DoesNotContain(machine.AcpiDevices, id => id.Contains('\\'));
    }

    [Fact]
    public void SeveralVendorsThatClaimAMachine_GiveTheGenericOne()
    {
        var generic = new GenericVendor();
        IVendor[] vendors = { new GenericVendor(), new GenericVendor() };

        Assert.Same(generic, vendors.For<IVendor>(Machine.Unknown, generic));
        Assert.Same(vendors[0], vendors[..1].For<IVendor>(Machine.Unknown, generic));
    }
}
