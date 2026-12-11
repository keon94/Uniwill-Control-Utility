using UCU.Contracts;
using UCU.Core.Ec;
using UCU.Engine.Charging;
using UCU.Hardware.Ec;

namespace UCU.Engine
{
    /// <summary>Battery-domain verbs: telemetry reads and the charging-mode register.</summary>
    internal static class BatteryVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate, ChargeLimitController chargeLimit)
        {
            add(EngineVerbs.Battery.GetTelemetry, (p, ct) =>
            {
                // A null result means the EC block was unreadable; the dashboard keeps
                // its last known values, which is what the in-process code does today.
                BatteryTelemetry? telemetry = gate.Acquire().ReadBatteryTelemetry();
                if (telemetry == null)
                    return Task.FromResult<object?>(null);

                BatteryTelemetry t = telemetry.Value;
                return Task.FromResult<object?>(new BatteryTelemetryDto
                {
                    IsAcPowered = t.IsAcPowered,
                    StateOfCharge = t.StateOfCharge,
                    HealthPercent = t.HealthPercent,
                    TemperatureC = t.TemperatureC,
                    CycleCount = t.CycleCount,
                    PresentVoltageMv = t.PresentVoltageMv,
                    ChargeRateMa = t.ChargeRateMa,
                });
            });

            add(EngineVerbs.Battery.GetTemperature, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().ReadBatteryTemperatureC()));

            add(EngineVerbs.Battery.GetMode, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().GetBatteryMode()));

            add(EngineVerbs.Battery.SetMode, (p, ct) =>
            {
                BatteryModeDto dto = EngineSerializer.BindParams<BatteryModeDto>(p);
                chargeLimit.Clear();
                gate.Acquire().SetBatteryMode(dto.Mode);
                return Task.FromResult<object?>(null);
            });

            add(EngineVerbs.Battery.SetChargeLimit, (p, ct) =>
            {
                ChargeLimitDto dto = EngineSerializer.BindParams<ChargeLimitDto>(p);
                chargeLimit.Set(new ChargeLimit(dto.TargetPercent, dto.RestartDelta));
                return Task.FromResult<object?>(null);
            });

            // U-103 status rows. All three are READS: the lab-box field probe
            // (2026-10-30) refuted the open-revo chassis' explicit threshold
            // registers on this family, so there is no threshold write verb —
            // the thresholds are the verified mode's ceiling, derived in the
            // codec, and the gate/override bytes are surfaced as the EC state
            // they are. A refused mode write stays InvalidValue (the codec).
            add(EngineVerbs.Battery.GetGateStatus, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().GetBatteryGateStatus()));

            add(EngineVerbs.Battery.GetThresholds, (p, ct) =>
            {
                // A held limit restarts where the owner said; otherwise the firmware mode decides.
                (int up, int down) = chargeLimit.Current is ChargeLimit held
                    ? ChargeLimitPolicy.Thresholds(held)
                    : gate.Acquire().GetBatteryThresholds();
                return Task.FromResult<object?>(new BatteryThresholdsDto { UpPercent = up, DownPercent = down });
            });

            add(EngineVerbs.Battery.GetPlatformOverride, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().GetBatteryPlatformOverride()));

            add(EngineVerbs.Battery.GetPowerSource, (p, ct) =>
                Task.FromResult<object?>((int)gate.Acquire().ReadPowerSource()));

            add(EngineVerbs.Battery.GetUsbCPerformancePriority, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().ReadUsbCPerformancePriority()));

            add(EngineVerbs.Battery.SetUsbCPerformancePriority, (p, ct) =>
            {
                BoolValueDto v = EngineSerializer.BindParams<BoolValueDto>(p);
                gate.Acquire().SetUsbCPerformancePriority(v.Value);
                return Task.FromResult<object?>(null);
            });
        }
    }
}
