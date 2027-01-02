using OpenChassis.Core.Ec;
using OpenChassis.Platform;

namespace OpenChassis.Hardware.Ec
{
    /// <summary>A vendor as the engine needs it: with the code that drives its laptops' EC.</summary>
    public interface IEcVendor : IVendor
    {
        ILaptopEc CreateEc(Machine machine);
    }

    /// <summary>A laptop no vendor recognises: its EC offers nothing, and the engine writes nothing to it.</summary>
    public sealed class GenericEcVendor : GenericVendor, IEcVendor
    {
        public ILaptopEc CreateEc(Machine machine) => new GenericEc(machine.EcPlatform());

        private sealed class GenericEc : ILaptopEc
        {
            public GenericEc(EcPlatform platform) => Platform = platform;

            public EcPlatform Platform { get; }

            // There is no driver to open, so nothing can be missing.
            public bool Open() => true;
            public void Activate() { }
            public void ResetActivation() { }
            public bool IsManualControlOn() => false;
            public void Dispose() { }
        }
    }

    public static class MachineEcExtensions
    {
        public static EcPlatform EcPlatform(this Machine machine) =>
            machine.Cpu == CpuVendor.Intel ? Core.Ec.EcPlatform.Intel : Core.Ec.EcPlatform.Amd;
    }
}
