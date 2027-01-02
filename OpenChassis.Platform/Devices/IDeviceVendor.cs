namespace OpenChassis.Platform.Devices
{
    /// <summary>
    /// A vendor as the app needs it: with the code for the devices in its laptops that need no
    /// privilege. What a vendor does not implement, its laptops do not have.
    /// </summary>
    public interface IDeviceVendor : IVendor
    {
        /// <summary>Opens the lighting controller; null when it is not there or does not answer. Dispose it after use.</summary>
        ILaptopLighting? OpenLighting() => null;

        /// <summary>
        /// Calls <paramref name="pressed"/>, on any thread, for each press of the button that
        /// switches the performance mode, until disposed. Null when there is none to listen to.
        /// </summary>
        IDisposable? WatchPerformanceButton(Action pressed) => null;

        /// <summary>The driver of the external liquid cooler made for its laptops; null when there is none. It touches nothing until asked to connect.</summary>
        ILaptopCooler? CreateCooler(ILaptopCoolerOwner owner) => null;
    }

    /// <summary>A laptop no vendor recognises: the app touches none of its devices.</summary>
    public sealed class GenericDeviceVendor : GenericVendor, IDeviceVendor
    {
    }
}
