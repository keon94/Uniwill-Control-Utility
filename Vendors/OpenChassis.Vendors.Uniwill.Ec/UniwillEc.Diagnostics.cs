using OpenChassis.Core.Ec;
using OpenChassis.Core.Ec.Generated;
using OpenChassis.Hardware.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // What a support report reads.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Reads the PROJECT_ID register to identify the hardware revision.
        /// </summary>
        public int GetProjectId()
        {
            return ReadECRegister(REG_PROJECT_ID);
        }

        /// <summary>
        /// Reads the state a support report needs, in one pass.
        ///
        /// Diagnostics only: no writes, no interpretation, and every read takes the normal
        /// lock, so a fan plan can interleave. A slightly inconsistent snapshot is
        /// acceptable for support; the caller's timeout is what stops a dump from waiting
        /// behind a long plan, which is why the app treats a timeout as "busy, skipped".
        /// Budget: ~20 single reads plus six 16-byte tables, ~0.7 s of EC traffic
        /// (~0.8 s once the ECSpec table has to be read for the first time).
        /// </summary>
        public OpenChassis.Contracts.EcHardwareDumpDto DumpHardwareState()
        {
            EnsureInitialized();

            GpuPowerControlStateBytes gpu = GetGpuPowerControlState();
            EcFanDutySnapshot duty = ReadFanDutyTelemetry();
            int tableLength = EcVault.EC_TABLE_LENGTH;
            EcSpec? spec = GetEcSpec();

            return new OpenChassis.Contracts.EcHardwareDumpDto
            {
                EcVersionMajor = ReadECRegister(REG_EC_VERSION_MAJOR),
                EcVersionMinor = ReadECRegister(REG_EC_VERSION_MINOR),
                ProjectIdRaw = GetProjectId(),
                CpuTemperature = GetCpuTemperature(),
                GpuTemperature = GetGpuTemperature(),
                MainFanRpm = duty.CpuFanRpm,
                SecondFanRpm = duty.GpuFanRpm,
                CpuFanDuty = duty.CpuFanDuty,
                GpuFanDuty = duty.GpuFanDuty,
                Pl1 = GetPl1(),
                Pl2 = GetPl2(),
                Pl4 = GetPl4(),
                GpuEnable = gpu.Enable,
                GpuCtgp = gpu.Ctgp,
                GpuTpp = gpu.Tpp,
                GpuDb = gpu.Db,
                CoolingMode = ReadECRegister(REG_FAN_CURVE_PARAM_7C7),
                LiquidCoolingSupport = ReadECRegister(REG_LIQUID_COOLING_SUPPORT),
                ThermalBudget = ReadECRegister(REG_PL5_SETTING),
                FanSwitchSpeed = ReadECRegister(REG_FAN_SWITCH_SPEED),
                PerformanceMode = GetPerformanceMode(),
                CustomProfileActive = gpu.CustomProfileActive,
                FanControlSupported = IsFanControlSupported(),
                EcSpecValid = spec is not null,
                SpecPl1Max = spec?.Pl1MaxWatts ?? 0,
                SpecPl2Max = spec?.Pl2MaxWatts ?? 0,
                SpecPl4Max = spec?.Pl4MaxWatts ?? 0,
                SpecTccOffsetMax = spec?.TccOffsetMax ?? 0,
                SpecTgpOffsetMax = spec?.TgpOffsetMaxWatts ?? 0,
                SpecDynamicBoostMax = spec?.DynamicBoostMaxWatts ?? 0,
                SpecGpuTargetTemp = spec?.GpuTargetTemperatureC ?? 0,
                SpecDefaultTgp = spec?.DefaultTgpWatts ?? 0,
                SpecDynamicBoostCpuTdp = spec?.DynamicBoostCpuTdpWatts ?? 0xFF,
                CpuTempUp = ReadECRegisters(REG_CPU_TEMP_END_TABLE, tableLength),
                CpuTempDown = ReadECRegisters(REG_CPU_TEMP_START_TABLE, tableLength),
                CpuDuty = ReadECRegisters(REG_CPU_FAN_SPEED_TABLE, tableLength),
                GpuTempUp = ReadECRegisters(REG_GPU_TEMP_END_TABLE, tableLength),
                GpuTempDown = ReadECRegisters(REG_GPU_TEMP_START_TABLE, tableLength),
                GpuDuty = ReadECRegisters(REG_GPU_FAN_SPEED_TABLE, tableLength),
            };
        }
    }
}
