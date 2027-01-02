using OpenChassis.Contracts;
using OpenChassis.Hardware.Ec;
using OpenChassis.Hardware.Gpu;

namespace OpenChassis.Engine
{
    /// <summary>Power-domain verbs: CPU power limits, TCC offset, OEM performance modes.</summary>
    internal static class PowerVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate, IGpuRomOverrideService romOverrides, GpuPowerSettle settle)
        {
            // The gate first: opening the EC can take seconds, and the settle clock starts at
            // the write.
            IEcPerformanceModes AcquireForModeWrite(string what)
            {
                IEcPerformanceModes modes = gate.Acquire(ec => ec.PerformanceModes);
                settle.NoteModeWrite(what);
                return modes;
            }

            add(EngineVerbs.Power.SetPowerLimit, (p, ct) =>
            {
                PowerLimitDto dto = EngineSerializer.BindParams<PowerLimitDto>(p);
                IEcCpuPower cpu = gate.Acquire(ec => ec.CpuPower);

                // The engine has one method per limit; the wire has one verb with a
                // discriminator, so the client does not need four verbs to set one value.
                switch (dto.Kind)
                {
                    case PowerLimitKind.Pl1:
                        cpu.SetPl1(dto.Watts);
                        break;
                    case PowerLimitKind.Pl2:
                        cpu.SetPl2(dto.Watts);
                        break;
                    case PowerLimitKind.Pl4:
                        cpu.SetPl4(dto.Watts);
                        break;
                    case PowerLimitKind.Pl5:
                        // 0x0788 is the EC's cTGP offset (EC-produced), not a limit.
                        // Refused rather than written: see US-01.
                        throw new ArgumentOutOfRangeException(nameof(dto.Kind), dto.Kind,
                            "PL5 is not a host-settable limit: 0x0788 is the EC's cTGP offset.");
                    default:
                        throw new ArgumentOutOfRangeException(nameof(dto.Kind), dto.Kind,
                            $"no EC power limit '{dto.Kind}'");
                }

                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Power.ApplyCpuPowerLimits, (p, ct) =>
            {
                CpuPowerLimitsDto dto = EngineSerializer.BindParams<CpuPowerLimitsDto>(p);
                gate.Acquire(ec => ec.CpuPower).ApplyCpuPowerLimits(dto.Pl1Watts, dto.Pl2Watts);
                return Task.FromResult<object?>(null);
            });

            // 0x0786 (TCC offset) verbs were removed: the register is only a TCC
            // control on universal-fan-control systems, and on the RamFan1 layout our
            // models use it is an L1 fan-PWM default (writing it locked the CPU to
            // 20 W). Reinstating it needs an ECSpec-derived fan-table format first.

            add(EngineVerbs.Power.SetPerformanceMode, (p, ct) =>
            {
                PerformanceModeDto dto = EngineSerializer.BindParams<PerformanceModeDto>(p);
                AcquireForModeWrite($"performance mode {dto.Mode}").SetPerformanceMode(dto.Mode);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Power.ApplyOemStockMode, (p, ct) =>
            {
                StockModeDto dto = EngineSerializer.BindParams<StockModeDto>(p);
                AcquireForModeWrite($"stock mode {dto.ModeCase}").ApplyOemStockMode(dto.ModeCase);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Power.SetOverboostProfile, (p, ct) =>
            {
                AcquireForModeWrite("overboost profile").SetOverboostProfile();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Power.ActivateGpuPowerControl, (p, ct) =>
            {
                GpuPowerControlDto dto = EngineSerializer.BindParams<GpuPowerControlDto>(p);
                IEcGpuPower gpu = gate.Acquire(ec => ec.GpuPower);
                gpu.ActivateGpuPowerControl(dto.CtgpOffset, dto.DbOffset);
                ClampUnlockToEcCeiling(romOverrides, gpu, dto.CtgpOffset);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Power.GetGpuPowerInfo, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire(ec => ec.GpuPower).GetGpuPowerInfo()));

            add(EngineVerbs.Power.GetContractTruth, (p, ct) =>
            {
                // The drift oracle (U-107): the GPU cTGP/DB bytes and the CPU
                // PL wattage pair in one serialized power-domain pass, so a
                // heal decision never races a half-updated register set.
                GpuPowerControlStateBytes gpu = gate.Acquire(ec => ec.GpuPower).GetGpuPowerControlState();
                IEcCpuPower cpu = gate.Acquire(ec => ec.CpuPower);

                return Task.FromResult<object?>(new PowerContractTruthDto
                {
                    GpuEnable = gpu.Enable,
                    GpuCtgp = gpu.Ctgp,
                    GpuTpp = gpu.Tpp,
                    GpuDb = gpu.Db,
                    GpuCustomProfileActive = gpu.CustomProfileActive,
                    Pl1 = cpu.GetPl1(),
                    Pl2 = cpu.GetPl2(),
                });
            });

            add(EngineVerbs.Power.HealContract, (p, ct) =>
            {
                // The engine replays the preset pipeline's own activation
                // methods — each half behind its flag. Validation is not the
                // guardian's plan's shape: ActivateGpuPowerControl /
                // ApplyCpuPowerLimits validate their ranges exactly as the
                // preset path does (out-of-range → InvalidValue, EC untouched).
                HealContractDto dto = EngineSerializer.BindParams<HealContractDto>(p);

                if (dto.ApplyGpu)
                {
                    IEcGpuPower gpu = gate.Acquire(ec => ec.GpuPower);
                    gpu.ActivateGpuPowerControl(dto.GpuCtgpOffset, dto.GpuDbOffset);
                    ClampUnlockToEcCeiling(romOverrides, gpu, dto.GpuCtgpOffset);
                }

                if (dto.ApplyCpu)
                    gate.Acquire(ec => ec.CpuPower).ApplyCpuPowerLimits(dto.Pl1Watts, dto.Pl2Watts);

                return Task.FromResult<object?>(null);
            });

            // AC power recovery (U-108): 0x0726 bit 3. Rides the POWER
            // domain so its bit-scoped RMW is ordered against every other
            // 0x0726 writer (the activation handshake's bit-7 gates, the
            // stock-mode clear) — one queue, no interleaved RMW race.
            add(EngineVerbs.Power.GetAcRecovery, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire(ec => ec.AcRecovery).GetAcRecoveryEnabled()));

            add(EngineVerbs.Power.SetAcRecovery, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(gate.Acquire(ec => ec.AcRecovery).SetAcRecoveryEnabled(dto.Enabled));
            });

            // Liquid-cooler EC flag (US-04): bit 1 of 0x07C7. Rides the POWER domain so
            // it is ordered against the handshake's 0x07C7 write and every other power
            // register, and so the EC applies the new preset record with the rest of the
            // contract. Bit-only RMW; refused where 0x07A4 bit 7 is clear.
            add(EngineVerbs.Power.SetLiquidCooler, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(gate.Acquire(ec => ec.LiquidCooling).SetLiquidCoolerAttached(dto.Enabled));
            });
        }

        /// <summary>
        /// The EC's cTGP is the offset a write leaves over this board's own DefaultTGP, so every
        /// write of it is the envelope the unlock's driver half must sit inside: a write that
        /// puts the EC below the unlock's target hands that ceiling to the store, which lowers
        /// the target (and with it the driver request and the laptop budget) to it. A ceiling
        /// the EC did not answer a DefaultTGP for is skipped: the offset alone is not watts.
        /// </summary>
        private static void ClampUnlockToEcCeiling(IGpuRomOverrideService romOverrides, IEcGpuPowerControl gpu, int ctgpOffset)
        {
            GpuPowerInfoDto info = gpu.GetGpuPowerInfo();
            if (info.Supported)
                romOverrides.ClampTargetToEcCeiling((ctgpOffset + info.DefaultTgpWatts) * 1000);
        }
    }
}
