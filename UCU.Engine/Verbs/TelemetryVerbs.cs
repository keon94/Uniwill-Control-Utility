using UCU.Contracts;
using UCU.Core.Ec;
using UCU.Hardware.Ec;

namespace UCU.Engine
{
    /// <summary>
    /// Telemetry-domain verbs: the fast reads the tray, overlay and dashboard poll,
    /// and the raw register access the SKU/display-variant/fan-table decoders need.
    ///
    /// The metrics snapshot is the one non-EC verb in this domain, and the pivot is
    /// documented: the verb surface was EC-semantics-only (SMU/PawnIO/Intel/NVAPI
    /// stay app-side), and the field evidence for the exception is the dashboard
    /// never showing CPU power, CPU clock, or RAM speed on a per-machine install -
    /// those are Ring0/SPD readings behind a System+Administrators device ACL, so
    /// the asInvoker app can take them only when elevated. One cached read is the
    /// minimal extension; the GPU (NVAPI) stays app-side and fills on its own.
    /// </summary>
    internal static class TelemetryVerbs
    {
        public static void Register(Action<string, VerbHandler> add, EcEngineGate gate, EngineMetricsSnapshotSource metrics)
        {
            add(EngineVerbs.Telemetry.GetFanDuty, (p, ct) =>
            {
                EcFanDutySnapshot duty = gate.Acquire().ReadFanDutyTelemetry();
                return Task.FromResult<object?>(new FanDutySnapshotDto
                {
                    CpuFanDuty = duty.CpuFanDuty,
                    GpuFanDuty = duty.GpuFanDuty,
                    CpuFanRpm = EcSensorPlausibility.Rpm(duty.CpuFanRpm),
                    GpuFanRpm = EcSensorPlausibility.Rpm(duty.GpuFanRpm),
                });
            });

            add(EngineVerbs.Telemetry.GetCpuTemperature, (p, ct) =>
                Task.FromResult<object?>(EcSensorPlausibility.Temperature(gate.Acquire().GetCpuTemperature())));

            add(EngineVerbs.Telemetry.GetMainFanRpm, (p, ct) =>
                Task.FromResult<object?>(EcSensorPlausibility.Rpm(gate.Acquire().GetMainFanRpm())));

            // Read-only support snapshot (US-10): identity, limits, cooling flags, sensors
            // and the six fan tables. The app treats a timeout as "busy, skipped".
            add(EngineVerbs.Telemetry.DumpState, (p, ct) =>
                Task.FromResult<object?>(gate.Acquire().DumpHardwareState()));

            add(EngineVerbs.Telemetry.ReadRegister, (p, ct) =>
            {
                WordAddressDto dto = EngineSerializer.BindParams<WordAddressDto>(p);
                return Task.FromResult<object?>((int)gate.Acquire().ReadECRegister(dto.Address));
            });

            add(EngineVerbs.Telemetry.GetMetricsSnapshot, (p, ct) =>
                // The cached kernel-side readings (CPU Ring0 power/clocks, DIMM SPD).
                // Zero hardware access, zero EC: the probe loop published it, the
                // verb answers from memory stamped with its serve-time age (the
                // probe loop is outside the watchdog; freshness travels with the
                // data), and the inline queue route (see EngineDomainQueues)
                // keeps the answer available when an EC queue is parked.
                Task.FromResult<object?>(metrics.Served()));
        }
    }
}
