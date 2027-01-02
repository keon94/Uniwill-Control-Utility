using OpenChassis.Core.Ec;
using OpenChassis.Core.Ec.Generated;
using static OpenChassis.Core.Ec.Generated.EcVault;

namespace OpenChassis.Vendors.Uniwill.Ec
{
    // The CPU's power limits and the laptop's own performance modes.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Gets the current performance mode index (0=quiet, 1=balanced, 2=performance, 3=battery_saver).
        /// </summary>
        public int GetPerformanceMode()
        {
            return ReadECRegister(REG_MODE_INDEX);
        }

        /// <summary>
        /// Sets the performance mode (0=quiet, 1=balanced, 2=performance, 3=battery_saver).
        /// Read-modify-write: the low nibble is the mode index and bit 4 (0x10) is the
        /// engine's arm bit, so writing a bare mode value disarms the OEM button engine.
        /// </summary>
        public void SetPerformanceMode(int mode)
        {
            EcPowerCodec.ValidatePerformanceMode(mode);
            byte prev = ReadECRegister(REG_MODE_INDEX);
            byte value = (byte)((prev & MODE_INDEX_HIGH_BITS) | mode | MODE_INDEX_ARM);
            WriteECRegister(REG_MODE_INDEX, value);
            DebugLog($"UniwillEc: Set performance mode to {mode} (0x07AB: 0x{prev:X2} -> 0x{value:X2})");
        }

        /// <summary>
        /// Applies a stock preset the way OpenRevo's mode-apply function does
        /// (FUN_14036E030 jump-table cases 1-3, verified by linear disassembly 2026-10-11).
        /// The per-mode signal is NOT a mode index in 0x7AB — it is the literal written
        /// to 0x751 plus the 0x45B flag and the 0x7AB bit4 force. Ordered exactly as
        /// OpenRevo executes it:
        ///
        ///   1. 0x0726 bit7 and 0x0727 bit6 (custom-profile enable) CLEARED for stock.
        ///      This is the discriminator OpenRevo uses: stock presets own no custom
        ///      profile, so the firmware's per-mode factory table applies.
        ///   2. 0x0751 written LITERAL per mode: Office 0xA0, Balance 0x00, Beast 0x10.
        ///      OpenRevo computes these as (bl<<6)|imm with bl from an unresolved config
        ///      flag; bl=0 is the observed baseline, and this write is what recolors the
        ///      Q-key LED.
        ///   3. 0x07AB = (old & 0xE0) | (old & 1), plus bit4 forced for Beast only.
        ///   4. 0x0767 = (old & 0x10) | 0x28 for Office, | 0x20 for the others.
        ///   5. 0x045B = 1 for Office, 0 for Balance/Beast.
        ///   6. 0x0787 = 0x83, the last write in every stock body and absent in Custom.
        ///
        /// 0x0741 bit0 is left untouched: OpenChassis keeps manual control armed permanently so
        /// the EC keeps raising the AcpiTest_EventULong press echo the Performance-button
        /// intercept listens for (verified 2026-10-12 by docs\acpi\WmiProbe — with bit0
        /// clear the firmware consumes the press itself, runs its own 0x751 cycle of
        /// 0xA0 / 0x20 / 0x30, and emits no event).
        ///
        /// OpenRevo writes no PL, TCC, cTGP or Dynamic Boost register in this function
        /// (0x783-0x786 and 0x743/0x744/0x746 appear only as reads), which is why stock
        /// presets yield all power values to the firmware's factory table.
        /// </summary>
        public void ApplyOemStockMode(int modeCase)
        {
            EcPowerCodec.ValidateStockMode(modeCase);

            EnsureInitialized();
            lock (_lock)
            {
                byte v726 = ReadECInternal(REG_POWER_MGMT_726);
                WriteECInternal(REG_POWER_MGMT_726, (byte)(v726 & ~POWER_MGMT_726_ENABLE));

                byte v727 = ReadECInternal(REG_CUSTOM_PROFILE);
                WriteECInternal(REG_CUSTOM_PROFILE, (byte)(v727 & ~CUSTOM_PROFILE_ENABLE));

                byte fanProfile = modeCase switch
                {
                    0 => FAN_PROFILE_OFFICE,
                    1 => FAN_PROFILE_BALANCE,
                    _ => FAN_PROFILE_BEAST,
                };
                WriteECInternal(REG_MANUAL_FAN_CTRL, fanProfile);

                byte prevMode = ReadECInternal(REG_MODE_INDEX);
                byte modeValue = (byte)((prevMode & MODE_INDEX_HIGH_BITS) | (prevMode & MODE_INDEX_LOW_BIT));
                if (modeCase >= 2)
                {
                    modeValue |= FAN_MODE_TURBO;
                }
                WriteECInternal(REG_MODE_INDEX, modeValue);

                byte prevTrigger = ReadECInternal(REG_TRIGGER);
                byte triggerValue = (byte)((prevTrigger & TRIGGER_PRESERVED_BIT) | TRIGGER_RGB_APPLY_COLOR | (modeCase == 0 ? TRIGGER_OFFICE_BIT : 0x00));
                WriteECInternal(REG_TRIGGER, triggerValue);

                byte modeFlag = (byte)(modeCase == 0 ? 1 : 0);
                WriteECInternal(REG_OEM_MODE_FLAG_45B, modeFlag);

                WriteECInternal(REG_FAN_SWITCH_SPEED, OEM_MODE_COMMIT);

                byte r741 = ReadECInternal(REG_AP_OEM);
                if ((r741 & AP_OEM_FIRMWARE_BOOT_BIT) == 0)
                    DebugLog($"[WARN] UniwillEc: 0x0741 bit2 clear (readback 0x{r741:X2}) — the EC dropped its boot bit");

                DebugLog($"UniwillEc: OEM stock mode {modeCase} asserted (0x0726: 0x{v726:X2} -> 0x{v726 & ~POWER_MGMT_726_ENABLE:X2}, 0x0727: 0x{v727:X2} -> 0x{v727 & ~CUSTOM_PROFILE_ENABLE:X2}, 0x0751 -> 0x{fanProfile:X2}, 0x07AB: 0x{prevMode:X2} -> 0x{modeValue:X2}, 0x0767: 0x{prevTrigger:X2} -> 0x{triggerValue:X2}, 0x045B -> 0x{modeFlag:X2}, 0x0787 -> 0x{OEM_MODE_COMMIT:X2}) — power values yielded to the firmware factory table");
            }
        }

        /// <summary>
        /// Reads the CPU PL1 (long duration power limit) in watts.
        /// </summary>
        public int GetPl1()
        {
            return ReadECRegister(REG_PL1_SETTING);
        }

        /// <summary>
        /// Reads the CPU PL2 (short duration power limit) in watts.
        /// </summary>
        public int GetPl2()
        {
            return ReadECRegister(REG_PL2_SETTING);
        }

        /// <summary>
        /// Reads the CPU PL4 (peak power limit) in watts.
        /// </summary>
        public int GetPl4()
        {
            return ReadECRegister(REG_PL4_SETTING);
        }

        /// <summary>
        /// Sets the CPU PL1 power limit in watts.
        /// </summary>
        public void SetPl1(int watts)
        {
            EcPowerCodec.ValidatePowerLimit(watts);
            WriteECRegister(REG_PL1_SETTING, (byte)watts);
        }

        /// <summary>
        /// Sets the CPU PL2 power limit in watts.
        /// </summary>
        public void SetPl2(int watts)
        {
            EcPowerCodec.ValidatePowerLimit(watts);
            WriteECRegister(REG_PL2_SETTING, (byte)watts);
        }

        /// <summary>
        /// Sets the CPU PL4 power limit in watts.
        /// </summary>
        public void SetPl4(int watts)
        {
            EcPowerCodec.ValidatePowerLimit(watts);
            WriteECRegister(REG_PL4_SETTING, (byte)watts);
        }

        // 0x0788 is not a host power limit. Measured 2026-11-10 on X6FR5xxY: the byte
        // equals NVML's enforced TGP minus 95 (the board's DefaultTGP), and follows
        // 0x0744 within ~0.8 s. The Linux driver names it EC_ADDR_THERMAL_BUDGET and
        // the ACPI handoff calls it CTWA (configurable-TGP offset) -- both EC-produced.
        // GetPl5/SetPl5 were removed rather than repaired (see US-01 in
        // artifacts/notes/openchassis-mechcontrol-adoption-user-stories.md).
        /// <summary>
        /// Sets the OVERBOOST performance profile on the EC (0x0751 bit 4).
        /// From tuxedo_io::uw_set_performance_profile_v1(PROFILE_OVERBOOST):
        ///   read 0x0751, clear bits 1,4,7, then set bit 4 (0x10).
        /// This must be called BEFORE writing PL1/PL2/PL4 to signal the EC
        /// to raise the power ceiling. Without this, the EC re-evaluates PL5
        /// using the default Windows ceiling (55W) when PL1/PL2/PL4 are written.
        /// </summary>
        public void SetOverboostProfile()
        {
            EnsureInitialized();
            try
            {
                byte current = ReadECRaw(REG_MANUAL_FAN_CTRL);
                byte next = (byte)(current & ~FAN_OVERBOOST_CLEAR_MASK); // mask 0xB0 clears bits 4,5,7 (the source comment said 1,4,7; the mask governs)
                next |= FAN_MODE_TURBO; // bit 4 (OVERBOOST)
                WriteECRaw(REG_MANUAL_FAN_CTRL, next);
                Thread.Sleep(50);
                DebugLog($"[DIAG] UniwillEc: Overboost profile set (0x751: 0x{current:X2} -> 0x{next:X2})");
            }
            catch (Exception ex)
            {
                DebugLog($"[DIAG] UniwillEc: Failed to set overboost profile: {ex.Message}");
            }
        }

        /// <summary>
        /// AC power recovery truth (U-108): 0x0726 bit 3 — "turn the machine
        /// on when AC power is restored". The register is SHARED: bit 7 is
        /// the power-management gate the activation handshake RMWs, and the
        /// open-revo registry names bit 7's neighborhood for the Q-key LED;
        /// the EC multiplexes, so every writer on this address is bit-scoped
        /// (the field probe watched a bit-3 toggle leave bit 7 and every
        /// other bit untouched).
        /// </summary>
        public bool GetAcRecoveryEnabled()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return EcSwitchCodec.IsAcRecoveryEnabled(ReadECInternal(REG_POWER_MGMT_726));
            }
        }

        /// <summary>
        /// Commands AC power recovery via the bit-scoped RMW (the codec's
        /// preserve-every-other-bit rule is the handshake coexistence
        /// guarantee). The result is what the EC reads back.
        /// </summary>
        public bool SetAcRecoveryEnabled(bool enabled)
        {
            EnsureInitialized();

            byte before, after;
            lock (_lock)
            {
                before = ReadECInternal(REG_POWER_MGMT_726);
                byte want = EcSwitchCodec.AcRecoveryByte(before, enabled);
                if (before == want)
                {
                    after = before;
                }
                else
                {
                    WriteECInternal(REG_POWER_MGMT_726, want);
                    after = ReadECInternal(REG_POWER_MGMT_726);
                }
            }

            bool observed = EcSwitchCodec.IsAcRecoveryEnabled(after);
            DebugLog($"UniwillEc: AC recovery -> {enabled}: 0x{REG_POWER_MGMT_726:X4} 0x{before:X2} -> 0x{after:X2}, observed={observed}");
            return observed;
        }

        /// <summary>
        /// Ensures the power management activation bits are set before writing power limits.
        /// The EC may clear these bits after init (e.g., on mode switch or profile change).
        /// Without them, the EC accepts writes but may not apply them to hardware.
        ///
        /// On NB02, this replicates the Linux tuxedo_io driver sequence from uniwill_keyboard_probe:
        ///   1. uniwill_write_ec_ram(0x0751, 0x00) — reset to balanced
        ///   2. uniwill_set_custom_profile_mode(true) — clear-then-set toggle on 0x0727 bit 6
        ///   3. uniwill_write_ec_ram(0x0741, 0x01) — ensure manual mode
        /// And from uw_set_tdp() (called before each TDP write):
        ///   4. uw_set_performance_profile_v1(PROFILE_OVERBOOST) — 0x0751 = 0x10
        /// </summary>
        public void EnsurePowerManagementActive()
        {
            EnsureInitialized();
            try
            {
                // Step 1: Power management activation (0x0726 bit 7)
                byte cur726 = ReadECRaw(REG_POWER_MGMT_726);
                byte want726 = (byte)(cur726 | POWER_MGMT_726_ENABLE);
                if (cur726 != want726)
                {
                    WriteECRaw(REG_POWER_MGMT_726, want726);
                    Thread.Sleep(50);
                }

                // Step 2: Reset performance profile to balanced (0x00).
                // Linux driver does this before the custom profile toggle.
                WriteECRaw(REG_MANUAL_FAN_CTRL, 0x00);
                Thread.Sleep(50);

                // Step 3: Custom profile mode toggle on 0x0727 bit 6.
                // From tuxedo_keyboard::uniwill_set_custom_profile_mode(true):
                //   read 0x0727, clear bit 6, write back, msleep(50), set bit 6, write back
                byte cur727 = ReadECRaw(REG_CUSTOM_PROFILE);
                byte clear727 = (byte)(cur727 & ~(1 << 6));
                WriteECRaw(REG_CUSTOM_PROFILE, clear727);
                Thread.Sleep(50);
                byte set727 = (byte)(clear727 | (1 << 6));
                WriteECRaw(REG_CUSTOM_PROFILE, set727);
                Thread.Sleep(50);
                DebugLog($"[DIAG] UniwillEc: Custom profile toggle 0x727: 0x{cur727:X2} -> 0x{clear727:X2} -> 0x{set727:X2}");

                // Step 4: 0x0741 is left untouched here — this is the Custom path, which
                // needs bit0 set (UnlockManualMode did that). Clearing bit0 would disarm
                // the OEM Performance-button engine; ApplyOemStockMode does the hand-back.
                Thread.Sleep(50);

                // Step 5: Overboost performance profile (0x0751 = 0x10).
                // From tuxedo_io::uw_set_performance_profile_v1(PROFILE_OVERBOOST):
                //   clear bits 1,4,7 (0xa0 | 0x10), then set bit 4 (0x10)
                WriteECRaw(REG_MANUAL_FAN_CTRL, FAN_MODE_TURBO);
                Thread.Sleep(50);
                DebugLog("[DIAG] UniwillEc: Overboost profile set (0x751=0x10)");
            }
            catch (Exception ex)
            {
                DebugLog($"[DIAG] UniwillEc: Failed to ensure power management active: {ex.Message}");
            }
        }

        /// <summary>
        /// Applies CPU power limits directly to the EC with proper inter-write delays
        /// matching the fan curve activation pattern. This must be called AFTER SMU
        /// commands (slow-limit, fast-limit) because the EC enforces a hardware ceiling
        /// that clamps SMU settings from above.
        ///
        /// Uses the same registers as tuxedo-drivers' uw_set_tdp(): PL1 (0x0783),
        /// PL2 (0x0784), PL4 (0x0785). Sequence mirrors EnsurePowerManagementActive
        /// followed by EC writes with 50ms delays between each.
        /// </summary>
        /// <param name="pl1Watts">Sustained power limit in watts (PL1)</param>
        /// <param name="pl2Watts">Boost power limit in watts (PL2)</param>
        public void ApplyCpuPowerLimits(int pl1Watts, int pl2Watts)
        {
            // Report, don't clamp: an out-of-range PL is refused before the
            // activation sequence, so a bad preset never reaches the CPU ceiling.
            EcPowerCodec.ValidatePowerLimit(pl1Watts);
            EcPowerCodec.ValidatePowerLimit(pl2Watts);

            EnsureInitialized();

            // PL4 (peak/clamp) should be at least as high as PL2 to avoid capping boost.
            int pl4Watts = Math.Max(pl1Watts, pl2Watts);

            lock (_lock)
            {
                DebugLog($"[DIAG] UniwillEc: ApplyCpuPowerLimits(pl1={pl1Watts}W, pl2={pl2Watts}W, pl4={pl4Watts}W)");

                // Step 1: Ensure power management is active (prerequisite for EC to accept power writes)
                try
                {
                    EnsurePowerManagementActiveInternal();
                }
                catch (Exception ex)
                {
                    DebugLog($"[WARN] UniwillEc: EnsurePowerManagementActiveInternal failed: {ex.Message}");
                }

                // Step 2: Write PL1 (0x0783) — sustained power limit
                WriteECRaw(REG_PL1_SETTING, (byte)pl1Watts);
                Thread.Sleep(50);

                // Step 3: Write PL2 (0x0784) — boost power limit
                WriteECRaw(REG_PL2_SETTING, (byte)pl2Watts);
                Thread.Sleep(50);

                // Step 4: Write PL4 (0x0785) — peak/clamp power limit
                WriteECRaw(REG_PL4_SETTING, (byte)pl4Watts);
                Thread.Sleep(100);

                // Verify by reading back
                byte rPl1 = ReadECRaw(REG_PL1_SETTING);
                byte rPl2 = ReadECRaw(REG_PL2_SETTING);
                byte rPl4 = ReadECRaw(REG_PL4_SETTING);
                DebugLog($"[DIAG] UniwillEc: Readback — PL1=0x{rPl1:X2}({rPl1}W) PL2=0x{rPl2:X2}({rPl2}W) PL4=0x{rPl4:X2}({rPl4}W)");
            }
        }

        /// <summary>
        /// Internal version of EnsurePowerManagementActive without the outer try/catch
        /// so callers can handle exceptions themselves.
        /// </summary>
        private void EnsurePowerManagementActiveInternal()
        {
            // Step 1: Power management activation (0x0726 bit 7)
            byte cur726 = ReadECRaw(REG_POWER_MGMT_726);
            byte want726 = (byte)(cur726 | POWER_MGMT_726_ENABLE);
            if (cur726 != want726)
            {
                WriteECRaw(REG_POWER_MGMT_726, want726);
                Thread.Sleep(50);
            }

            // Step 2: Custom profile mode toggle on 0x0727 bit 6.
            // From tuxedo_keyboard::uniwill_set_custom_profile_mode(true):
            //   read 0x0727, clear bit 6, write back, msleep(50), set bit 6, write back
            // The clear half is what makes the firmware leave its custom-profile state,
            // and that state is what holds the Q-key LED green: toggling unconditionally
            // flashes the LED to the stock color of 0x751 for 50ms on every Custom apply.
            // Only toggle when the bit is clear (right after a stock preset asserted it).
            byte cur727 = ReadECRaw(REG_CUSTOM_PROFILE);
            if ((cur727 & CUSTOM_PROFILE_ENABLE) == 0)
            {
                byte clear727 = (byte)(cur727 & ~CUSTOM_PROFILE_ENABLE);
                WriteECRaw(REG_CUSTOM_PROFILE, clear727);
                Thread.Sleep(50);
                byte set727 = (byte)(clear727 | CUSTOM_PROFILE_ENABLE);
                WriteECRaw(REG_CUSTOM_PROFILE, set727);
                Thread.Sleep(50);
            }

            // Step 3: 0x0741 is left untouched here — this is the Custom path, which
            // needs bit0 set (UnlockManualMode did that). Clearing bit0 would disarm
            // the OEM Performance-button engine; ApplyOemStockMode does the hand-back.
            Thread.Sleep(50);

            // Step 4: Overboost performance profile on 0x0751 using read-modify-write.
            // CRITICAL: 0x0751 (REG_MANUAL_FAN_CTRL) carries dual-purpose bits:
            //   bit 4 = performance profile (Overboost)
            //   bits 5-7 = fan mode (High/Boost/User)
            //   bits 0-2 = fan level
            // A hard overwrite (0x00 or 0x10) destroys the fan mode state, causing
            // the EC to re-enter default fan control and ramp fans to max.
            // Use read-modify-write to only set bit 4, preserving fan bits.
            byte cur751 = ReadECRaw(REG_MANUAL_FAN_CTRL);
            byte want751 = (byte)(cur751 | FAN_MODE_TURBO); // set bit 4 only
            WriteECRaw(REG_MANUAL_FAN_CTRL, want751);
            Thread.Sleep(50);

            DebugLog($"[DIAG] UniwillEc: Power management active for CPU power limits (0x751: 0x{cur751:X2} -> 0x{want751:X2})");
        }

        // 0x0786 is NOT a host TCC-offset control on these ECs. It is TCC only on
        // universal-fan-control systems; on the RamFan1 layout our models use, it is
        // L1_PWM_DEFAULT_MYFAN3 and writing it has produced a 20 W TDP lockup
        // (Presets.xaml.cs:1340, :1735). GetTccOffset/SetTccOffset were removed rather
        // than repaired: detecting the fan-table layout needs an ECSpec read, so
        // failing closed is the correct default until that exists.
    }
}
