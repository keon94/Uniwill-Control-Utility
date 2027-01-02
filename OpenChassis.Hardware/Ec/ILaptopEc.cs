using OpenChassis.Contracts;
using OpenChassis.Core.Ec;

namespace OpenChassis.Hardware.Ec
{
    /// <summary>
    /// A laptop's embedded controller, as the engine drives it. Each vendor project implements
    /// it; the engine's verbs know no vendor.
    ///
    /// What the EC can do is a property per capability, null where this laptop has none. That is
    /// the default, so a vendor writes only what its laptops have. The engine refuses a call to a
    /// missing one (<see cref="EngineErrorCode.NotSupported"/>), and the app grays its controls
    /// out. Implementations serialise their own access, so calls may come from any domain queue.
    /// </summary>
    public interface ILaptopEc : IDisposable
    {
        /// <summary>The CPU family the encodings are for.</summary>
        EcPlatform Platform { get; }

        /// <summary>Opens the driver. False when it is missing or the EC does not answer.</summary>
        bool Open();

        /// <summary>
        /// Makes the EC accept custom fan and power values. Runs once until
        /// <see cref="ResetActivation"/>; the fans then go back to what ran them.
        /// </summary>
        void Activate();

        /// <summary>Forgets the activation, so that the next <see cref="Activate"/> runs again.</summary>
        void ResetActivation();

        /// <summary>Whether the EC reports manual control on. It drops it when it resets itself.</summary>
        bool IsManualControlOn();

        IEcSensors? Sensors => null;
        IEcFanCurves? FanCurves => null;
        IEcFanBoost? FanBoost => null;
        IEcPerformanceModes? PerformanceModes => null;
        IEcCpuPower? CpuPower => null;
        IEcGpuPower? GpuPower => null;
        IEcGpuMux? GpuMux => null;
        IEcBattery? Battery => null;
        IEcKeyboardLocks? KeyboardLocks => null;
        IEcAcRecovery? AcRecovery => null;
        IEcLiquidCooling? LiquidCooling => null;
        IEcLocalDimming? LocalDimming => null;
        IEcDiagnostics? Diagnostics => null;
    }

    public interface IEcSensors
    {
        int GetCpuTemperature();
        int GetGpuTemperature();
        int GetMainFanRpm();
        EcFanDutySnapshot ReadFanDutyTelemetry();
    }

    public interface IEcFanCurves
    {
        bool IsFanControlSupported();

        void RestoreAutoFanControl();
        void ResetFanState();
        void UnlockManualMode();

        void ApplyFanCurve(EcFanCurveSpec cpuCurve, EcFanCurveSpec gpuCurve,
            int[]? cpuTemps = null, int[]? gpuTemps = null);
        void ApplySmartFanCurve(byte[] cpuTempUp, byte[] cpuTempDown, byte[] cpuDuty,
            byte[] gpuTempUp, byte[] gpuTempDown, byte[] gpuDuty);
        void ApplySmartFanDuty(byte[] cpuDuty, byte[] gpuDuty);
    }

    /// <summary>All fans at full speed, past any curve.</summary>
    public interface IEcFanBoost
    {
        bool SetFanBoost(bool enabled);
        void ToggleTurbo();
        bool IsTurboActive();
    }

    /// <summary>The laptop's own performance modes.</summary>
    public interface IEcPerformanceModes
    {
        int GetPerformanceMode();
        void SetPerformanceMode(int mode);
        void ApplyOemStockMode(int modeCase);
        void SetOverboostProfile();
        bool IsCustomProfileActive();
    }

    public interface IEcCpuPower
    {
        int GetPl1();
        int GetPl2();
        void SetPl1(int watts);
        void SetPl2(int watts);
        void SetPl4(int watts);
        void ApplyCpuPowerLimits(int pl1Watts, int pl2Watts);
    }

    public interface IEcGpuPower : IEcGpuPowerControl
    {
        /// <summary>The GPU power-control registers as the EC reports them, not decoded.</summary>
        GpuPowerControlStateBytes GetGpuPowerControlState();
    }

    /// <summary>See <see cref="IEcGpuPower.GetGpuPowerControlState"/>.</summary>
    public sealed record GpuPowerControlStateBytes(byte Enable, byte Ctgp, byte Tpp, byte Db, bool CustomProfileActive);

    public interface IEcGpuMux
    {
        GpuMuxMode GetCurrentGpuMuxMode();

        /// <summary>Takes effect after a restart.</summary>
        void SetGpuMuxMode(GpuMuxMode mode);

        byte GetGpuModuleId();
        ushort GetMuxHardwareState();
    }

    /// <summary>The battery's readings and its charge limit.</summary>
    public interface IEcBattery
    {
        /// <summary>Null when the EC has no battery data.</summary>
        BatteryTelemetry? ReadBatteryTelemetry();
        int ReadBatteryTemperatureC();
        int GetBatteryMode();
        void SetBatteryMode(int mode);
        bool GetBatteryGateStatus();
        (int UpPercent, int DownPercent) GetBatteryThresholds();
    }

    public interface IEcKeyboardLocks
    {
        bool GetFnLockLocked();
        bool SetFnLockLocked(bool locked);
        bool GetWinLockLocked();
        bool SetWinLockLocked(bool locked);
    }

    /// <summary>Whether the laptop switches itself on when power returns.</summary>
    public interface IEcAcRecovery
    {
        bool GetAcRecoveryEnabled();
        bool SetAcRecoveryEnabled(bool enabled);
    }

    public interface IEcLiquidCooling
    {
        /// <summary>Tells the EC that a liquid cooler is attached. False when it refused.</summary>
        bool SetLiquidCoolerAttached(bool attached);
    }

    /// <summary>The state of a Mini-LED panel's local dimming.</summary>
    public interface IEcLocalDimming
    {
        bool IsLocalDimmingOn();
    }

    public interface IEcDiagnostics
    {
        /// <summary>The EC's state for a support report.</summary>
        EcHardwareDumpDto DumpHardwareState();
    }
}
