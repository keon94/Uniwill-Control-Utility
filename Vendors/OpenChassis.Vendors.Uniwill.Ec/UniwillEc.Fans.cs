using OpenChassis.Core.Ec;
using OpenChassis.Core.Ec.Generated;
using OpenChassis.Hardware.Ec;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // Temperatures, fan tables, direct PWM, turbo, and the liquid cooler's flag.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Returns true if fan control is supported by this hardware.
        /// </summary>
        public bool IsFanControlSupported()
        {
            byte support5 = ReadECRegister(REG_SUPPORT_5);
            return (support5 & FAN_SUPPORT) != 0;
        }

        /// <summary>
        /// Reads the CPU temperature directly from the EC (degrees Celsius).
        /// </summary>
        public int GetCpuTemperature()
        {
            return ReadECRegister(REG_CPU_TEMP);
        }

        /// <summary>
        /// Reads the GPU temperature directly from the EC (degrees Celsius).
        /// </summary>
        public int GetGpuTemperature()
        {
            return ReadECRegister(REG_GPU_TEMP);
        }

        /// <summary>
        /// Reads the main fan RPM (big-endian u16: 0x0464 is high byte, 0x0465 is low byte).
        /// </summary>
        public int GetMainFanRpm()
        {
            byte hi = ReadECRegister(REG_MAIN_FAN_RPM_LO);
            byte lo = ReadECRegister(REG_MAIN_FAN_RPM_HI);
            return (hi << 8) | lo;
        }

        /// <summary>
        /// Reads the secondary fan RPM (big-endian like the main fan's: 0x046C is high byte, 0x046D is low byte).
        /// </summary>
        public int GetSecondFanRpm()
        {
            byte hi = ReadECRegister(REG_SECOND_FAN_RPM_LO);
            byte lo = ReadECRegister(REG_SECOND_FAN_RPM_HI);
            return (hi << 8) | lo;
        }

        /// <summary>
        /// Captures the EC fan duty and RPM displayed by the dashboard and fan-control page
        /// under one native-I/O lock. Callers should normally use
        /// <see cref="EcTelemetryService"/> so this work stays off the UI thread.
        /// </summary>
        public EcFanDutySnapshot ReadFanDutyTelemetry()
        {
            EnsureInitialized();
            lock (_lock)
            {
                int cpuFanDuty = ReadECRaw(REG_PWM_1);
                int gpuFanDuty = ReadECRaw(REG_PWM_2);

                return new EcFanDutySnapshot(cpuFanDuty, gpuFanDuty, GetMainFanRpm(), GetSecondFanRpm());
            }
        }

        /// <summary>
        /// The OEM default duty values (10 active zones) that the EC expects as a valid
        /// gradient. We scale these proportionally when the user requests a different speed.
        /// </summary>
        private static readonly byte[] OemDefaultCpuDuty =
            { 0, 64, 70, 80, 100, 110, 120, 140, 160, 180 };
        private static readonly byte[] OemDefaultGpuDuty =
            { 0, 60, 70, 80, 102, 110, 120, 140, 160, 180 };

        // Duty-table and OEM-gradient scaling live in OpenChassis.Core (EcDutyCodec), where
        // the 0-100 % / 0-200 EC / OEM-180 scale rules are unit-tested.

        /// <summary>
        /// Hands the fans to the firmware, which runs its own table for the performance mode it is
        /// in. 0x0751 keeps that mode's bits; only the full-speed bit, which would outlive the
        /// custom tables, is cleared.
        /// </summary>
        public void RestoreAutoFanControl()
        {
            EnsureInitialized();
            lock (_lock)
            {
                DisableCustomFanTables();

                byte fanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
                WriteECRegister(REG_MANUAL_FAN_CTRL, (byte)(fanCtrl & ~FAN_MODE_BOOST));

                // Also clear turbo state flag so button UI resets
                _turboActive = false;
                _restoreFans = DisableCustomFanTables;
            }

            DebugLog("UniwillEc: Restored automatic fan control");
        }

        /// <summary>
        /// The table enable first, then the split: clearing the split while custom tables run can
        /// lock up the EC's fan control.
        /// </summary>
        private void DisableCustomFanTables()
        {
            byte apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 = (byte)(apOem6 & ~ENABLE_UNIVERSAL_FAN_CTRL);
            WriteECRegister(REG_AP_OEM_6, apOem6);

            byte ufCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);
            ufCtrl = (byte)(ufCtrl & ~SPLIT_TABLES);
            WriteECRegister(REG_UNIVERSAL_FAN_CTRL, ufCtrl);
        }

        /// <summary>
        /// Toggles turbo mode. When enabled: sets FAN_MODE_BOOST on MANUAL_FAN_CTRL to force
        /// fans to maximum speed. When disabled: restores saved EC state.
        /// Based on uniwill-laptop-driver fan mode 0 (full speed).
        /// </summary>
        /// <summary>
        /// Sets or clears the EC's hardware fan boost bit (0x0751 bit 6) and touches
        /// nothing else.
        ///
        /// ToggleTurbo() also rewrites duty tables, which would fight a user curve, and it
        /// is a toggle - a blind toggle on a matching state turns the fans OFF. The thermal
        /// failsafe needs a set with known semantics, so the caller captures TurboActive
        /// first and only undoes its own change. The EC also clears this bit by itself once
        /// the machine is cool (~60 ticks, X6FR5 firmware review), so a stuck bit is not a
        /// lasting state.
        /// </summary>
        public bool SetFanBoost(bool enabled)
        {
            EnsureInitialized();

            byte previous = ReadECRegister(REG_MANUAL_FAN_CTRL);
            byte desired = enabled
                ? (byte)(previous | FAN_MODE_BOOST)
                : (byte)(previous & ~FAN_MODE_BOOST);

            if (desired != previous)
                WriteECRegister(REG_MANUAL_FAN_CTRL, desired);

            byte readback = ReadECRegister(REG_MANUAL_FAN_CTRL);
            bool applied = ((readback & FAN_MODE_BOOST) != 0) == enabled;
            DebugLog($"[DIAG] UniwillEc: fan boost {(enabled ? "set" : "cleared")} (0x0751 0x{previous:X2} -> 0x{readback:X2}, {(applied ? "verified" : "READBACK MISMATCH")})");
            return applied;
        }
        public void ToggleTurbo()
        {
            Activate();

            if (_turboActive)
            {
                // --- DISABLE TURBO: restore saved state ---
                if (_savedCpuDuty.Length == 16)
                    WriteECRegisters(REG_CPU_FAN_SPEED_TABLE, _savedCpuDuty);

                // Give the EC time to process CPU table before GPU table.
                Thread.Sleep(150);

                if (_savedGpuDuty.Length == 16)
                    WriteECRegisters(REG_GPU_FAN_SPEED_TABLE, _savedGpuDuty);

                WriteECRegister(REG_MANUAL_FAN_CTRL, _savedManualFanCtrl);
                WriteECRegister(REG_AP_OEM_6, _savedApOem6);
                WriteECRegister(REG_UNIVERSAL_FAN_CTRL, _savedUfCtrl);

                _turboActive = false;
                DebugLog("[DIAG] UniwillEc: Turbo mode DISABLED — state restored");
                return;
            }

            // --- ENABLE TURBO: save current state, then force max ---
            _savedCpuDuty = ReadECRegisters(REG_CPU_FAN_SPEED_TABLE, 16);
            _savedGpuDuty = ReadECRegisters(REG_GPU_FAN_SPEED_TABLE, 16);
            _savedManualFanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
            _savedApOem6 = ReadECRegister(REG_AP_OEM_6);
            _savedUfCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);

            // Minimal enable: set BOOST flag and ensure custom tables are active.
            // This mirrors the disable path which only clears BOOST on 0x751.
            byte fanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
            fanCtrl = (byte)(fanCtrl | FAN_MODE_BOOST);
            WriteECRegister(REG_MANUAL_FAN_CTRL, fanCtrl);

            WriteECRegister(REG_AP_OEM_6, ENABLE_UNIVERSAL_FAN_CTRL);
            WriteECRegister(REG_UNIVERSAL_FAN_CTRL, SPLIT_TABLES);

            _turboActive = true;
            DebugLog("[DIAG] UniwillEc: Turbo mode ENABLED — fans at max duty");
        }

        /// <summary>
        /// Returns true if turbo mode is currently active.
        /// </summary>
        public bool IsTurboActive() => _turboActive;

        /// <summary>
        /// Attempts to recover from an EC fan state machine lockup by performing
        /// a full reset sequence: clear all control bits, write safe default tables,
        /// then re-enable with a clean False→True SPLIT transition.
        ///
        /// Use this when fans are stuck and neither OpenChassis nor XMG Control Center can
        /// change the PWM. This avoids requiring a full reboot.
        /// </summary>
        public void ResetFanState()
        {
            DebugLog("[DIAG] UniwillEc: Attempting fan state reset...");
            _restoreFans = null;

            // Step 1: Clear ALL control bits
            byte apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 = (byte)(apOem6 & ~ENABLE_UNIVERSAL_FAN_CTRL);
            WriteECRegister(REG_AP_OEM_6, apOem6);

            byte fanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
            fanCtrl = (byte)(fanCtrl & ~(FAN_MODE_BOOST | FAN_MODE_USER | FAN_MODE_TURBO | FAN_MODE_HIGH));
            WriteECRegister(REG_MANUAL_FAN_CTRL, fanCtrl);

            byte ufCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);
            ufCtrl = (byte)(ufCtrl & ~SPLIT_TABLES);
            WriteECRegister(REG_UNIVERSAL_FAN_CTRL, ufCtrl);

            // Step 2: Wait for the EC to process the clear
            Thread.Sleep(200);

            // Step 3: Write safe default tables (gradient to 100% duty to prevent thermal issues)
            byte[] safeCpuDuty = EcDutyCodec.ScaleDutyGradient(OemDefaultCpuDuty, 200);
            byte[] safeGpuDuty = EcDutyCodec.ScaleDutyGradient(OemDefaultGpuDuty, 200);

            WriteECRegisters(REG_CPU_FAN_SPEED_TABLE, safeCpuDuty);
            Thread.Sleep(150); // EC needs time to process CPU table before GPU
            WriteECRegisters(REG_GPU_FAN_SPEED_TABLE, safeGpuDuty);

            // Step 4: Wait for tables to settle
            Thread.Sleep(100);

            // Step 5: Re-enable with a clean transition
            ufCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);
            ufCtrl |= SPLIT_TABLES;
            WriteECRegister(REG_UNIVERSAL_FAN_CTRL, ufCtrl);

            apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 |= ENABLE_UNIVERSAL_FAN_CTRL;
            WriteECRegister(REG_AP_OEM_6, apOem6);

            DebugLog("[DIAG] UniwillEc: Fan state reset complete — fans at 100%");
        }

        /// <summary>
        /// Applies separate CPU and GPU fan curves to the EC.
        /// Runs the EC activation handshake, writes the curves, and forces the EC
        /// to re-read the tables by toggling ENABLE_CUSTOM.
        /// </summary>
        public void ApplyFanCurve(EcFanCurveSpec cpuCurve, EcFanCurveSpec gpuCurve)
        {
            ApplyFanCurve(cpuCurve, gpuCurve, null, null);
        }

        /// <summary>
        /// Applies CPU and GPU fan curves with optional custom temperature steps.
        /// The temp_up and temp_down (hysteresis) arrays are derived from the user's
        /// temperature steps: temp_up = step + 1, temp_down = step - 1.
        /// Zone 0 (OFF) is handled specially: temp_up = 0, temp_down = step - 2.
        /// </summary>
        public void ApplyFanCurve(
            EcFanCurveSpec cpuCurve,
            EcFanCurveSpec gpuCurve,
            int[]? cpuTemps = null, int[]? gpuTemps = null)
        {
            // Report, don't clamp: the temperature steps are validated (OFF zone 0,
            // strictly ascending, 0-255) before the handshake, so a rejected curve
            // leaves the EC tables exactly as they were. Duty tables are validated
            // by BuildDutyTable's contract below.
            if (cpuTemps != null)
                EcTemperatureCodec.ValidateTemperatureSteps(cpuTemps);
            if (gpuTemps != null)
                EcTemperatureCodec.ValidateTemperatureSteps(gpuTemps);

            _restoreFans = null;
            Activate();

            // Custom tables are only honored while 0x741 bit0 is set.
            UnlockManualMode();

            byte[] cpuDuty = EcDutyCodec.BuildDutyTable(cpuCurve.DutyPercentByZone);
            byte[] gpuDuty = EcDutyCodec.BuildDutyTable(gpuCurve.DutyPercentByZone);

            // Default temperature steps (30-97 °C) for a curve sent without its own.
            int[] defaultTemps = EcTemperatureCodec.DefaultTemperatureSteps;

            byte[] finalCpuTempUp = EcTemperatureCodec.ToEcTempUp(cpuTemps ?? defaultTemps);
            byte[] finalCpuTempDown = EcTemperatureCodec.ToEcTempDown(cpuTemps ?? defaultTemps);
            byte[] finalGpuTempUp = EcTemperatureCodec.ToEcTempUp(gpuTemps ?? defaultTemps);
            byte[] finalGpuTempDown = EcTemperatureCodec.ToEcTempDown(gpuTemps ?? defaultTemps);

            WriteECRegisters(REG_CPU_TEMP_END_TABLE, finalCpuTempUp);
            WriteECRegisters(REG_CPU_TEMP_START_TABLE, finalCpuTempDown);
            WriteECRegisters(REG_CPU_FAN_SPEED_TABLE, cpuDuty);

            // Give the EC time to process the CPU table writes before sending GPU
            // data. The EC appears to use a shared internal buffer for both fan
            // table regions, and rapid back-to-back writes can cause the GPU
            // writes to be dropped or partially applied.
            Thread.Sleep(150);

            WriteECRegisters(REG_GPU_TEMP_END_TABLE, finalGpuTempUp);
            WriteECRegisters(REG_GPU_TEMP_START_TABLE, finalGpuTempDown);
            WriteECRegisters(REG_GPU_FAN_SPEED_TABLE, gpuDuty);

            // Wait for GPU tables to settle before touching control registers.
            Thread.Sleep(150);

            // Hardware FanBoost (0x0751 bit6) is the only thing that actually pins
            // both fans to maximum. A 100 % duty table does NOT: the EC selects a
            // table zone from the temperature first, so at idle it stays on zone 0
            // (the zero-RPM standby step, which the firmware forces to 0 duty) and
            // the fans sit at their floor - the filed "Full Speed preset but the
            // fans sit at 26 %" bug. Measured on the dev box 2026-11-02: tables at
            // 200 with 0x0751 = 0x00 -> duty 50/0; setting bit6 -> 200/200 at the
            // same temperatures. Only the Full Speed preset asks for that state.
            bool fanBoost = IsFullSpeedCurve(cpuCurve) || IsFullSpeedCurve(gpuCurve);
            byte fanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
            fanCtrl = fanBoost
                ? (byte)(fanCtrl | FAN_MODE_BOOST)
                : (byte)(fanCtrl & ~FAN_MODE_BOOST);
            WriteECRegister(REG_MANUAL_FAN_CTRL, fanCtrl);
            if (fanBoost)
                DebugLog("[DIAG] UniwillEc: Full Speed -> hardware FanBoost asserted (0x751 |= 0x40)");

            // Ensure SPLIT is set
            byte ufCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);
            if ((ufCtrl & SPLIT_TABLES) == 0)
            {
                ufCtrl = (byte)(ufCtrl | SPLIT_TABLES);
                WriteECRegister(REG_UNIVERSAL_FAN_CTRL, ufCtrl);
                Thread.Sleep(50);
            }

            // Toggle ENABLE_CUSTOM to force EC to re-read tables.
            // The EC needs time to process the table writes before re-enabling.
            byte apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 = (byte)(apOem6 & ~ENABLE_UNIVERSAL_FAN_CTRL);
            WriteECRegister(REG_AP_OEM_6, apOem6);
            Thread.Sleep(150);
            apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 |= ENABLE_UNIVERSAL_FAN_CTRL;
            WriteECRegister(REG_AP_OEM_6, apOem6);
            Thread.Sleep(150);

            DebugLog($"[DIAG] UniwillEc: Applied fan curves - CPU '{cpuCurve.Name}': [{string.Join(", ", cpuDuty)}] | GPU '{gpuCurve.Name}': [{string.Join(", ", gpuDuty)}]");

            // End-of-apply readback. The EC can accept a table write and still
            // serve the old table (its internal buffer is shared and rapid
            // writes are dropped), which is how a half-applied curve leaves one
            // fan following the previous preset until the next apply. Verify
            // both duty tables and re-write once; a persistent mismatch is a
            // warning, never a silent success.
            VerifyFanDutyTable(REG_CPU_FAN_SPEED_TABLE, cpuDuty, "CPU");
            VerifyFanDutyTable(REG_GPU_FAN_SPEED_TABLE, gpuDuty, "GPU");

            _restoreFans = () => ApplyFanCurve(cpuCurve, gpuCurve, cpuTemps, gpuTemps);
        }

        private void VerifyFanDutyTable(ushort register, byte[] expected, string label)
        {
            byte[] actual = ReadECRegisters(register, expected.Length);
            if (actual.Length == expected.Length && System.Linq.Enumerable.SequenceEqual(actual, expected))
                return;

            DebugLog($"[WRN] UniwillEc: {label} fan table did not land (readback differs); re-writing once");
            WriteECRegisters(register, expected);
            Thread.Sleep(100);

            byte[] retry = ReadECRegisters(register, expected.Length);
            if (retry.Length != expected.Length || !System.Linq.Enumerable.SequenceEqual(retry, expected))
                DebugLog($"[WRN] UniwillEc: {label} fan table still differs after the retry - the EC refused it");
        }

        private static bool IsFullSpeedCurve(EcFanCurveSpec curve) =>
            string.Equals(curve.Name, "Full Speed", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Tells the EC whether a liquid cooler is attached (0x07C7 bit 1, LCSE).
        ///
        /// Bit-only read-modify-write: bits 2-4 of the same byte are the EC's OCPL level
        /// (3 = normal) and are firmware-owned, so a whole-byte write would corrupt them
        /// (MechControl's own init has that bug). With the flag set the EC moves to its
        /// cooler policy: cooler preset records (CPU 162/162/195 W instead of
        /// 145/145/174 W on the MECHREVO firmware), higher CPU channel limits, moved
        /// fan-table bases, and - independently confirmed - the Linux driver selects OEM
        /// TDP profile index 3 instead of 2 for Performance.
        ///
        /// Refused when 0x07A4 bit 7 is clear, so a model without liquid cooling never
        /// receives a stray bit. The EC clears the flag on power transitions, so the
        /// caller re-asserts it after resume; the handshake's literal 0x0C also clears
        /// it, so it must be re-sent after an engine restart.
        ///
        /// Returns true when the register ended up in the requested state (read back).
        /// </summary>
        public bool SetLiquidCoolerAttached(bool attached)
        {
            EnsureInitialized();

            byte support = ReadECRegister(REG_LIQUID_COOLING_SUPPORT);
            if ((support & 0x80) == 0)
            {
                DebugLog($"[DIAG] UniwillEc: liquid cooler flag refused - 0x07A4=0x{support:X2} (bit 7 clear: model does not declare liquid cooling)");
                return false;
            }

            byte previous = ReadECRegister(REG_FAN_CURVE_PARAM_7C7);
            byte desired = attached
                ? (byte)(previous | COOLING_MODE_LC_ACTIVE)
                : (byte)(previous & ~COOLING_MODE_LC_ACTIVE);

            if (desired == previous)
            {
                DebugLog($"[DIAG] UniwillEc: liquid cooler flag already {(attached ? "set" : "clear")} (0x07C7=0x{previous:X2})");
                return true;
            }

            WriteECRegister(REG_FAN_CURVE_PARAM_7C7, desired);

            byte readback = ReadECRegister(REG_FAN_CURVE_PARAM_7C7);
            bool applied = (readback & COOLING_MODE_LC_ACTIVE) ==
                           (attached ? COOLING_MODE_LC_ACTIVE : (byte)0);
            DebugLog($"[DIAG] UniwillEc: liquid cooler flag {(attached ? "set" : "cleared")} " +
                     $"(0x07C7 0x{previous:X2} -> 0x{readback:X2}, {(applied ? "verified" : "READBACK MISMATCH")})");
            return applied;
        }
        /// <summary>
        /// Applies pre-built fan curves to both CPU and GPU. Ensures the EC
        /// activation handshake is complete (calls Activate(), which is
        /// idempotent). Uses the same activation sequence as ApplyFanCurve:
        ///   1. Ensure SPLIT_TABLES is set
        ///   2. Clear boost mode
        ///   3. Write CPU tables (tempUp, tempDown, duty)
        ///   4. Write GPU tables (tempUp, tempDown, duty)
        ///   5. Toggle ENABLE_UNIVERSAL_FAN_CTRL to force EC to re-read tables
        ///
        /// Note: Uses non-checking writes throughout. The Uniwill EC firmware on
        /// NB05/IDY platforms returns error code 1 for all WriteEC calls (both
        /// control registers and table writes) even when the write succeeds.
        /// This matches the behavior of ApplyFanCurve.
        /// </summary>
        public void ApplySmartFanCurve(byte[] cpuTempUp, byte[] cpuTempDown, byte[] cpuDuty,
            byte[] gpuTempUp, byte[] gpuTempDown, byte[] gpuDuty)
        {
            // Report, don't clamp: the duty tables must be the EC-shaped 16-byte,
            // non-decreasing tables the firmware documents (the app's planner
            // produces exactly that; a plan that is not this shape is a planner
            // bug and is refused here, at the last point before hardware).
            ValidateFanTable(cpuTempUp, nameof(cpuTempUp));
            ValidateFanTable(cpuTempDown, nameof(cpuTempDown));
            ValidateFanTable(gpuTempUp, nameof(gpuTempUp));
            ValidateFanTable(gpuTempDown, nameof(gpuTempDown));
            EcDutyCodec.ValidateDutyTable(cpuDuty);
            EcDutyCodec.ValidateDutyTable(gpuDuty);
            ValidateFanTable(cpuDuty, nameof(cpuDuty));
            ValidateFanTable(gpuDuty, nameof(gpuDuty));

            // Ensure the EC activation handshake is complete before writing tables.
            // Activate() is idempotent — it only runs once per service lifetime.
            _restoreFans = null;
            Activate();

            // Custom tables are only honored while 0x741 bit0 is set.
            UnlockManualMode();

            // Step 1: Ensure SPLIT is set (same as ApplyFanCurve)
            byte ufCtrl = ReadECRegister(REG_UNIVERSAL_FAN_CTRL);
            if ((ufCtrl & SPLIT_TABLES) == 0)
            {
                ufCtrl = (byte)(ufCtrl | SPLIT_TABLES);
                WriteECRegister(REG_UNIVERSAL_FAN_CTRL, ufCtrl);
                Thread.Sleep(50);
            }

            // Step 2: Clear boost mode (same as ApplyFanCurve)
            byte fanCtrl = ReadECRegister(REG_MANUAL_FAN_CTRL);
            fanCtrl = (byte)(fanCtrl & ~FAN_MODE_BOOST);
            WriteECRegister(REG_MANUAL_FAN_CTRL, fanCtrl);

            // Step 3: Write CPU tables
            WriteECRegisters(REG_CPU_TEMP_END_TABLE, cpuTempUp);
            WriteECRegisters(REG_CPU_TEMP_START_TABLE, cpuTempDown);
            WriteECRegisters(REG_CPU_FAN_SPEED_TABLE, cpuDuty);

            Thread.Sleep(150);

            // Step 4: Write GPU tables
            WriteECRegisters(REG_GPU_TEMP_END_TABLE, gpuTempUp);
            WriteECRegisters(REG_GPU_TEMP_START_TABLE, gpuTempDown);
            WriteECRegisters(REG_GPU_FAN_SPEED_TABLE, gpuDuty);

            Thread.Sleep(150);

            // Step 5: Toggle ENABLE_UNIVERSAL_FAN_CTRL to force EC re-read
            byte apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 = (byte)(apOem6 & ~ENABLE_UNIVERSAL_FAN_CTRL);
            WriteECRegister(REG_AP_OEM_6, apOem6);
            Thread.Sleep(150);
            apOem6 = ReadECRegister(REG_AP_OEM_6);
            apOem6 |= ENABLE_UNIVERSAL_FAN_CTRL;
            WriteECRegister(REG_AP_OEM_6, apOem6);
            Thread.Sleep(150);

            DebugLog($"[DIAG] UniwillEc: Applied smart fan curves - CPU duty: [{string.Join(", ", cpuDuty[1..11])}] | GPU duty: [{string.Join(", ", gpuDuty[1..11])}]");
        }

        /// <summary>
        /// Updates only the recurring CPU and GPU duty tables. Temperature tables
        /// and activation registers are configured by <see cref="ApplySmartFanCurve"/>
        /// when the control loop starts.
        ///
        /// Note: Uses non-checking writes — the Uniwill EC firmware returns error
        /// code 1 for all WriteEC calls even on success.
        /// </summary>
        public void ApplySmartFanDuty(byte[] cpuDuty, byte[] gpuDuty)
        {
            // Same table-shape contract as ApplySmartFanCurve (the planner primes
            // the tables once; every recurring update must keep that shape).
            EcDutyCodec.ValidateDutyTable(cpuDuty);
            EcDutyCodec.ValidateDutyTable(gpuDuty);
            ValidateFanTable(cpuDuty, nameof(cpuDuty));
            ValidateFanTable(gpuDuty, nameof(gpuDuty));

            // Only write the duty tables — temp tables are already primed.
            WriteECRegisters(REG_CPU_FAN_SPEED_TABLE, cpuDuty);

            Thread.Sleep(150);

            WriteECRegisters(REG_GPU_FAN_SPEED_TABLE, gpuDuty);

            DebugLog($"[DIAG] UniwillEc: Updated smart fan duty only - CPU: [{string.Join(", ", cpuDuty[1..11])}] | GPU: [{string.Join(", ", gpuDuty[1..11])}]");
        }

        /// <summary>
        /// A smart-fan table must be exactly the 16 bytes the EC region is: a short
        /// array would throw mid-sequence (fans pinned at a partial update), a long
        /// one would write past the table. Refused before any hardware move.
        /// </summary>
        private static void ValidateFanTable(byte[] table, string name)
        {
            if (table == null || table.Length != EcDutyCodec.TableLength)
                throw new ArgumentOutOfRangeException(
                    name, $"Table must be {EcDutyCodec.TableLength} bytes, got {table?.Length.ToString() ?? "null"}.");
        }
    }
}
