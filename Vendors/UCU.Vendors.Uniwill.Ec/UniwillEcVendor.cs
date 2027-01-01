using UCU.Hardware.Ec;
using UCU.Platform;

namespace UCU.Vendors.Uniwill.Ec
{
    public sealed class UniwillEcVendor : UniwillVendor, IEcVendor
    {
        public ILaptopEc CreateEc(Machine machine) => new UniwillEc(new EcDriverTransport(), machine.EcPlatform());
    }
}
