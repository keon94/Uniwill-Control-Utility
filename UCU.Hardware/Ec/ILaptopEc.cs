using UCU.Contracts;
using UCU.Core.Ec;

namespace UCU.Hardware.Ec
{
    /// <summary>
    /// A laptop's embedded controller, as the engine drives it. Each vendor project implements
    /// it; the engine's verbs know no vendor. Implementations serialise their own access, so
    /// calls may come from any domain queue.
    /// </summary>
    public interface ILaptopEc : IEcFans, IEcPower, IEcGpuPowerControl, IEcGpuMux, IEcBattery, IEcKeyboard, IEcRegisters, IDisposable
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
    }

    public interface IEcFans
    {
        bool IsFanControlSupported();
        int GetCpuTemperature();
        int GetGpuTemperature();
        int GetMainFanRpm();
        EcFanDutySnapshot ReadFanDutyTelemetry();

        void RestoreAutoFanControl();
        void ResetFanState();
        void UnlockManualMode();

        void ApplyFanCurve(EcFanCurveSpec cpuCurve, EcFanCurveSpec gpuCurve,
            int[]? cpuTemps = null, int[]? gpuTemps = null);
        void ApplySmartFanCurve(byte[] cpuTempUp, byte[] cpuTempDown, byte[] cpuDuty,
            byte[] gpuTempUp, byte[] gpuTempDown, byte[] gpuDuty);
        void ApplySmartFanDuty(byte[] cpuDuty, byte[] gpuDuty);

        bool SetFanBoost(bool enabled);
        void ToggleTurbo();
        bool IsTurboActive();

        /// <summary>Tells the EC that a liquid cooler is attached.</summary>
        bool SetLiquidCoolerAttached(bool attached);
    }

    /// <summary>The CPU's power limits and the laptop's own performance modes.</summary>
    public interface IEcPower
    {
        int GetPl1();
        int GetPl2();
        void SetPl1(int watts);
        void SetPl2(int watts);
        void SetPl4(int watts);
        void ApplyCpuPowerLimits(int pl1Watts, int pl2Watts);

        int GetPerformanceMode();
        void SetPerformanceMode(int mode);
        void ApplyOemStockMode(int modeCase);
        void SetOverboostProfile();
        bool IsCustomProfileActive();

        /// <summary>The GPU power-control registers as the EC reports them, not decoded.</summary>
        GpuPowerControlStateBytes GetGpuPowerControlState();

        /// <summary>Whether the laptop switches itself on when power returns.</summary>
        bool GetAcRecoveryEnabled();
        bool SetAcRecoveryEnabled(bool enabled);
    }

    /// <summary>See <see cref="IEcPower.GetGpuPowerControlState"/>.</summary>
    public sealed record GpuPowerControlStateBytes(byte Enable, byte Ctgp, byte Tpp, byte Db, bool CustomProfileActive);

    public interface IEcGpuMux
    {
        GpuMuxMode GetCurrentGpuMuxMode();

        /// <summary>Takes effect after a restart.</summary>
        void SetGpuMuxMode(GpuMuxMode mode);

        byte GetGpuModuleId();
        ushort GetMuxHardwareState();
    }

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

    public interface IEcKeyboard
    {
        bool GetFnLockLocked();
        bool SetFnLockLocked(bool locked);
        bool GetWinLockLocked();
        bool SetWinLockLocked(bool locked);
    }

    /// <summary>Raw access for diagnostics. The engine decides which addresses a caller may write.</summary>
    public interface IEcRegisters
    {
        byte ReadECRegister(ushort address);
        EcHardwareDumpDto DumpHardwareState();
    }
}
