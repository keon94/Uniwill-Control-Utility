using UCU.Platform.Devices;
using UCU.Vendors.Uniwill.Devices.Ite8291;
using UCU.Vendors.Uniwill.Devices.Lct;

namespace UCU.Vendors.Uniwill.Devices
{
    public sealed class UniwillDeviceVendor : UniwillVendor, IDeviceVendor
    {
        public ILaptopLighting? OpenLighting() => Ite8291Lighting.Open();

        public IDisposable? WatchPerformanceButton(Action pressed) => PerformanceButtonWatch.Start(pressed);

        public ILaptopCooler CreateCooler(ILaptopCoolerOwner owner) => new LctCooler(owner);
    }
}
