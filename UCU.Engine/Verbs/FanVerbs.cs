using UCU.Contracts;
using UCU.Core.Ec;
using UCU.Hardware.Ec;

namespace UCU.Engine
{
    /// <summary>Fan-domain verbs: curves, duty, turbo and the smart-fan table blocks.</summary>
    internal static class FanVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate)
        {
            add(EngineVerbs.Fan.GetStatus, (p, ct) =>
            {
                ILaptopEc ec = gate.Acquire();
                EcFanDutySnapshot duty = ec.ReadFanDutyTelemetry();

                // One aggregate for the pages that show the whole fan panel: it is one
                // queue hop and one consistent EC snapshot, not nine racing reads.
                return Task.FromResult<object?>(new FanStatusDto
                {
                    // Plausibility-gated: a garbage EC byte must not read as a real temperature
                    // on the page or in an overlay. -1 renders as "unknown".
                    CpuTemperature = EcSensorPlausibility.Temperature(ec.GetCpuTemperature()),
                    GpuTemperature = EcSensorPlausibility.Temperature(ec.GetGpuTemperature()),
                    MainFanRpm = EcSensorPlausibility.Rpm(duty.CpuFanRpm),
                    SecondFanRpm = EcSensorPlausibility.Rpm(duty.GpuFanRpm),
                    CpuFanDuty = duty.CpuFanDuty,
                    GpuFanDuty = duty.GpuFanDuty,
                    TurboActive = ec.IsTurboActive(),
                    CustomProfileActive = ec.IsCustomProfileActive(),
                    FanControlSupported = ec.IsFanControlSupported(),
                    PerformanceMode = ec.GetPerformanceMode(),
                });
            });

            add(EngineVerbs.Fan.RestoreAutoControl, (p, ct) =>
            {
                gate.Acquire().RestoreAutoFanControl();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ToggleTurbo, (p, ct) =>
            {
                gate.Acquire().ToggleTurbo();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ResetState, (p, ct) =>
            {
                gate.Acquire().ResetFanState();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ApplyCurve, (p, ct) =>
            {
                ApplyCurveDto dto = EngineSerializer.BindParams<ApplyCurveDto>(p);

                // The engine takes the EC-level spec (name + per-zone duty), not the
                // app's model; the DTO is the same shape across the wire.
                gate.Acquire().ApplyFanCurve(
                    new EcFanCurveSpec(dto.Cpu.Name, dto.Cpu.DutyPercentByZone),
                    new EcFanCurveSpec(dto.Gpu.Name, dto.Gpu.DutyPercentByZone),
                    dto.CpuTemps,
                    dto.GpuTemps);

                return Task.FromResult<object?>(null);
            });

            // Thermal failsafe (US-11 v2): hardware fan boost as a set, not a toggle.
            add(EngineVerbs.Fan.SetFanBoost, (p, ct) =>
            {
                DeviceToggleDto dto = EngineSerializer.BindParams<DeviceToggleDto>(p);
                return Task.FromResult<object?>(gate.Acquire().SetFanBoost(dto.Enabled));
            });

            add(EngineVerbs.Fan.ApplySmartFanCurve, (p, ct) =>
            {
                SmartFanCurveDto dto = EngineSerializer.BindParams<SmartFanCurveDto>(p);
                gate.Acquire().ApplySmartFanCurve(
                    dto.CpuTempUp, dto.CpuTempDown, dto.CpuDuty,
                    dto.GpuTempUp, dto.GpuTempDown, dto.GpuDuty);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ApplySmartFanDuty, (p, ct) =>
            {
                SmartFanDutyDto dto = EngineSerializer.BindParams<SmartFanDutyDto>(p);
                gate.Acquire().ApplySmartFanDuty(dto.CpuDuty, dto.GpuDuty);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.UnlockManualMode, (p, ct) =>
            {
                gate.Acquire().UnlockManualMode();
                return Task.FromResult<object?>(null);
            });
        }
    }
}
