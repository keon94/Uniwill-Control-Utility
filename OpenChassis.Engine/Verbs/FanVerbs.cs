using OpenChassis.Contracts;
using OpenChassis.Core.Ec;
using OpenChassis.Hardware.Ec;

namespace OpenChassis.Engine
{
    /// <summary>Fan-domain verbs: curves, duty, turbo and the smart-fan table blocks.</summary>
    internal static class FanVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate)
        {
            add(EngineVerbs.Fan.GetStatus, (p, ct) =>
            {
                ILaptopEc ec = gate.Acquire();
                IEcSensors sensors = gate.Acquire(e => e.Sensors);
                EcFanDutySnapshot duty = sensors.ReadFanDutyTelemetry();

                // One aggregate for the pages that show the whole fan panel: it is one
                // queue hop and one consistent EC snapshot, not nine racing reads.
                return Task.FromResult<object?>(new FanStatusDto
                {
                    // Plausibility-gated: a garbage EC byte must not read as a real temperature
                    // on the page or in an overlay. -1 renders as "unknown".
                    CpuTemperature = EcSensorPlausibility.Temperature(sensors.GetCpuTemperature()),
                    GpuTemperature = EcSensorPlausibility.Temperature(sensors.GetGpuTemperature()),
                    MainFanRpm = EcSensorPlausibility.Rpm(duty.CpuFanRpm),
                    SecondFanRpm = EcSensorPlausibility.Rpm(duty.GpuFanRpm),
                    CpuFanDuty = duty.CpuFanDuty,
                    GpuFanDuty = duty.GpuFanDuty,
                    TurboActive = ec.FanBoost?.IsTurboActive() ?? false,
                    CustomProfileActive = ec.PerformanceModes?.IsCustomProfileActive() ?? false,
                    FanControlSupported = ec.FanCurves?.IsFanControlSupported() ?? false,
                    PerformanceMode = ec.PerformanceModes?.GetPerformanceMode() ?? -1,
                });
            });

            add(EngineVerbs.Fan.RestoreAutoControl, (p, ct) =>
            {
                gate.Acquire(ec => ec.FanCurves).RestoreAutoFanControl();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ToggleTurbo, (p, ct) =>
            {
                gate.Acquire(ec => ec.FanBoost).ToggleTurbo();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ResetState, (p, ct) =>
            {
                gate.Acquire(ec => ec.FanCurves).ResetFanState();
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ApplyCurve, (p, ct) =>
            {
                ApplyCurveDto dto = EngineSerializer.BindParams<ApplyCurveDto>(p);

                // The engine takes the EC-level spec (name + per-zone duty), not the
                // app's model; the DTO is the same shape across the wire.
                gate.Acquire(ec => ec.FanCurves).ApplyFanCurve(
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
                return Task.FromResult<object?>(gate.Acquire(ec => ec.FanBoost).SetFanBoost(dto.Enabled));
            });

            add(EngineVerbs.Fan.ApplySmartFanCurve, (p, ct) =>
            {
                SmartFanCurveDto dto = EngineSerializer.BindParams<SmartFanCurveDto>(p);
                gate.Acquire(ec => ec.FanCurves).ApplySmartFanCurve(
                    dto.CpuTempUp, dto.CpuTempDown, dto.CpuDuty,
                    dto.GpuTempUp, dto.GpuTempDown, dto.GpuDuty);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.ApplySmartFanDuty, (p, ct) =>
            {
                SmartFanDutyDto dto = EngineSerializer.BindParams<SmartFanDutyDto>(p);
                gate.Acquire(ec => ec.FanCurves).ApplySmartFanDuty(dto.CpuDuty, dto.GpuDuty);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Fan.UnlockManualMode, (p, ct) =>
            {
                gate.Acquire(ec => ec.FanCurves).UnlockManualMode();
                return Task.FromResult<object?>(null);
            });
        }
    }
}
