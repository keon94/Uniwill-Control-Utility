using Microsoft.Extensions.Logging;
using UCU.Core.Ec;
using UCU.Hardware.Ec;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// Puts the EC in the charging mode <see cref="ChargeLimitPolicy"/> asks for. Driven by
    /// the <c>battery.set_charge_limit</c> verb and by <see cref="ChargeLimitService"/>'s
    /// tick, suspend and stop; the lock keeps those from interleaving a read and a write.
    /// </summary>
    public sealed class ChargeLimitController
    {
        private readonly EcEngineGate _gate;
        private readonly ChargeLimitStore _store;
        private readonly ILogger<ChargeLimitController> _log;
        private readonly object _sync = new();
        private ChargeLimit? _limit;
        private bool _loaded;

        public ChargeLimitController(EcEngineGate gate, ChargeLimitStore store, ILogger<ChargeLimitController> log)
        {
            _gate = gate;
            _store = store;
            _log = log;
        }

        /// <summary>The limit the engine holds, or null when the owner never set one here.</summary>
        public ChargeLimit? Current
        {
            get
            {
                lock (_sync)
                    return LimitLocked();
            }
        }

        /// <summary>Validates, keeps and applies a new limit.</summary>
        public void Set(ChargeLimit limit)
        {
            limit.Validate();
            lock (_sync)
            {
                _store.Save(limit);
                _limit = limit;
                _loaded = true;
                _log.LogInformation("[ChargeLimit] limit set to {Target} %, recharge below {Restart} %",
                    limit.TargetPercent, limit.TargetPercent - limit.RestartDelta);
                EnforceLocked("set");
            }
        }

        /// <summary>
        /// Forgets the limit: a direct mode write (an older app's path) owns the EC from now
        /// on, and the controller must not fight it.
        /// </summary>
        public void Clear()
        {
            lock (_sync)
            {
                if (LimitLocked() is null)
                    return;

                _store.Delete();
                _limit = null;
                _log.LogInformation("[ChargeLimit] limit cleared by a direct charging-mode write");
            }
        }

        /// <summary>Re-reads the charge level and moves the EC to the mode the policy wants.</summary>
        public void Enforce(string reason)
        {
            lock (_sync)
                EnforceLocked(reason);
        }

        /// <summary>Leaves the mode that never charges past the limit, for a time nobody watches.</summary>
        public void Park(string reason)
        {
            lock (_sync)
            {
                if (LimitLocked() is not ChargeLimit limit)
                    return;

                WriteMode(ChargeLimitPolicy.ModeWhileAway(limit), reason, stateOfCharge: null);
            }
        }

        private void EnforceLocked(string reason)
        {
            if (LimitLocked() is not ChargeLimit limit)
                return;

            EcEngine ec = _gate.Acquire();
            int stateOfCharge = ec.ReadECRegister(EcEngine.REG_BATTERY_SOC);
            int current = ReadMode(ec);
            WriteMode(ChargeLimitPolicy.ModeFor(limit, stateOfCharge, current), reason, stateOfCharge, current);
        }

        // Plain register reads: GetBatteryMode logs every call, which a 30 s tick would turn into noise.
        private static int ReadMode(EcEngine ec) => EcBatteryCodec.DecodeMode(ec.ReadECRegister(EcEngine.REG_BATTERY_MODE));

        private void WriteMode(int mode, string reason, int? stateOfCharge, int? current = null)
        {
            EcEngine ec = _gate.Acquire();
            int before = current ?? ReadMode(ec);
            if (before == mode)
                return;

            ec.SetBatteryMode(mode);
            _log.LogInformation(
                "[ChargeLimit] {Reason}: charging mode {Before} -> {After} ({Ceiling} % ceiling) at {Charge}",
                reason, before, mode, EcBatteryCodec.ModeCapacityCeiling[mode],
                stateOfCharge is int soc && soc >= 0 ? $"{soc} %" : "unknown charge");
        }

        private ChargeLimit? LimitLocked()
        {
            if (_loaded)
                return _limit;

            _loaded = true;
            try
            {
                _limit = _store.Load();
            }
            catch (Exception ex)
            {
                // A damaged file must not stop the engine; the app sends the limit again.
                _log.LogWarning(ex, "[ChargeLimit] saved limit unreadable; holding nothing until the app sends one");
            }

            return _limit;
        }
    }
}
