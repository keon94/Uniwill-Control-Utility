using OpenChassis.Platform.Devices;
using OpenChassis.Vendors.Uniwill.Devices.Ite8291;
using OpenChassis.Vendors.Uniwill.Devices.Lct;

namespace OpenChassis.Vendors.Uniwill.Devices
{
    public sealed class UniwillDeviceVendor : UniwillVendor, IDeviceVendor
    {
        public ILaptopLighting? OpenLighting() => Ite8291Lighting.Open();

        public IDisposable? WatchPerformanceButton(Action pressed) => PerformanceButtonWatch.Start(pressed);

        public ILaptopCooler CreateCooler(ILaptopCoolerOwner owner) => new LctCooler(owner);
    }
}
