using OpenChassis.Hardware.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    /// <summary>What Uniwill's EC offers: every capability, on all its laptops so far.</summary>
    public sealed partial class UniwillEc :
        IEcSensors, IEcFanCurves, IEcFanBoost, IEcPerformanceModes, IEcCpuPower, IEcGpuPower, IEcGpuMux,
        IEcBattery, IEcKeyboardLocks, IEcAcRecovery, IEcLiquidCooling, IEcLocalDimming, IEcDiagnostics
    {
        IEcSensors ILaptopEc.Sensors => this;
        IEcFanCurves ILaptopEc.FanCurves => this;
        IEcFanBoost ILaptopEc.FanBoost => this;
        IEcPerformanceModes ILaptopEc.PerformanceModes => this;
        IEcCpuPower ILaptopEc.CpuPower => this;
        IEcGpuPower ILaptopEc.GpuPower => this;
        IEcGpuMux ILaptopEc.GpuMux => this;
        IEcBattery ILaptopEc.Battery => this;
        IEcKeyboardLocks ILaptopEc.KeyboardLocks => this;
        IEcAcRecovery ILaptopEc.AcRecovery => this;
        IEcLiquidCooling ILaptopEc.LiquidCooling => this;
        IEcLocalDimming ILaptopEc.LocalDimming => this;
        IEcDiagnostics ILaptopEc.Diagnostics => this;

        public bool IsLocalDimmingOn() => (ReadECRegister(REG_LOCAL_DIMMING) & LOCAL_DIMMING_ON) != 0;
    }
}
