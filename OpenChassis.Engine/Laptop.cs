using OpenChassis.Hardware.Ec;
using OpenChassis.Platform;
using OpenChassis.Vendors.Uniwill.Ec;

namespace OpenChassis.Engine
{
    /// <summary>The laptop the engine runs on, and the vendor whose code drives it.</summary>
    public sealed record Laptop(Machine Machine, IEcVendor Vendor)
    {
        /// <summary>Every vendor the engine knows. Nothing else in it names one.</summary>
        private static readonly IEcVendor[] Vendors = { new UniwillEcVendor() };

        /// <summary>One no vendor recognises gets the generic vendor, whose EC offers nothing.</summary>
        public static Laptop Identify(Machine machine) =>
            new(machine, Vendors.For(machine, new GenericEcVendor()));

        public ILaptopEc CreateEc() => Vendor.CreateEc(Machine);
    }
}
