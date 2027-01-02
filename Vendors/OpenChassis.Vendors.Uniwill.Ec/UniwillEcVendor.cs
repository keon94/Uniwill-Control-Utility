using OpenChassis.Hardware.Ec;
using OpenChassis.Platform;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    public sealed class UniwillEcVendor : UniwillVendor, IEcVendor
    {
        public ILaptopEc CreateEc(Machine machine) => new UniwillEc(new EcDriverTransport(), machine.EcPlatform());
    }
}
