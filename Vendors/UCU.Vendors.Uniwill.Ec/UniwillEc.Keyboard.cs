using System.Diagnostics;
using UCU.Core.Ec;
using static UCU.Core.Ec.Generated.EcVault;

namespace UCU.Vendors.Uniwill.Ec
{
    // The keyboard's backlight, and the Fn and Win key locks.
    public sealed partial class UniwillEc
    {
        /// <summary>
        /// Sets the keyboard backlight color (RGB).
        /// Each channel is 0-50. After writing R/G/B, we toggle the RGB_APPLY_COLOR trigger.
        /// Note: RGB 0x000000 is interpreted by EC as "restore default", so we clamp to 0x010101.
        /// </summary>
        public void SetKeyboardColor(byte red, byte green, byte blue)
        {
            // Report, don't clamp: channels outside the EC 0-50 scale are refused.
            // The all-zero-to-0x010101 rule below is EC semantics (0x000000 is
            // "restore default"), so it stays a transform, not a validation.
            EcKeyboardCodec.ValidateColor(red, green, blue);

            if (red == 0 && green == 0 && blue == 0)
            {
                red = 1;
                green = 1;
                blue = 1;
            }

            WriteECRegister(REG_RGB_RED, red);
            WriteECRegister(REG_RGB_GREEN, green);
            WriteECRegister(REG_RGB_BLUE, blue);

            // Trigger apply
            byte trigger = ReadECRegister(REG_TRIGGER);
            trigger ^= TRIGGER_RGB_APPLY_COLOR; // toggle bit 5
            WriteECRegister(REG_TRIGGER, trigger);

            DebugLog($"[KBD] UniwillEc: Set keyboard color to R={red} G={green} B={blue}");
        }

        /// <summary>
        /// Sets the keyboard backlight brightness (0-7).
        /// </summary>
        public void SetKeyboardBrightness(int brightness)
        {
            EcKeyboardCodec.ValidateBrightness(brightness);
            byte kbdStatus = ReadECRegister(REG_KBD_STATUS);

            // Clear brightness bits and apply bit
            kbdStatus = (byte)(kbdStatus & ~KBD_BRIGHTNESS_MASK);
            kbdStatus = (byte)((kbdStatus | (byte)(brightness << 5)) | KBD_APPLY);

            WriteECRegister(REG_KBD_STATUS, kbdStatus);

            DebugLog($"[KBD] UniwillEc: Set keyboard brightness to {brightness}");
        }

        /// <summary>
        /// Returns true if the keyboard supports RGB (not white-only) based on SUPPORT_2 register.
        /// </summary>
        public bool IsRgbKeyboard()
        {
            byte support2 = ReadECRegister(REG_SUPPORT_2);
            bool isRgb = (support2 & RGB_KEYBOARD) != 0;
            DebugLog($"[KBD] UniwillEc: IsRgbKeyboard check — SUPPORT_2(0x{REG_SUPPORT_2:X4}) = 0x{support2:X2}, RGB bit = {isRgb}");
            return isRgb;
        }

        /// <summary>
        /// Returns true if the keyboard is white-only based on KBD_STATUS register.
        /// </summary>
        public bool IsWhiteOnlyKeyboard()
        {
            byte kbdStatus = ReadECRegister(REG_KBD_STATUS);
            DebugLog($"[KBD] UniwillEc: IsWhiteOnlyKeyboard check — KBD_STATUS(0x{REG_KBD_STATUS:X4}) = 0x{kbdStatus:X2}, WHITE_ONLY bit = {(kbdStatus & KBD_WHITE_ONLY) != 0}");
            return (kbdStatus & KBD_WHITE_ONLY) != 0;
        }

        /// <summary>
        /// Enables China mode on BIOS_OEM_2 (0x0782). This is required for RGB keyboard
        /// control on non-China hardware. Without this, the EC may reject RGB writes.
        /// </summary>
        public void SetChinaMode()
        {
            byte biosOem2 = ReadECRegister(REG_BIOS_OEM_2);
            biosOem2 |= ENABLE_CHINA_MODE; // set bit 6
            WriteECRegister(REG_BIOS_OEM_2, biosOem2);
            DebugLog($"[KBD] UniwillEc: Set China mode — BIOS_OEM_2(0x{REG_BIOS_OEM_2:X4}) = 0x{biosOem2:X2}");
        }

        /// <summary>
        /// Triggers the Logo lighting effect on the keyboard.
        /// This toggles bit 6 of the TRIGGER register.
        /// </summary>
        public void TriggerLogoEffect()
        {
            byte trigger = ReadECRegister(REG_TRIGGER);
            trigger ^= TRIGGER_RGB_LOGO_EFFECT; // toggle bit 6
            WriteECRegister(REG_TRIGGER, trigger);
            DebugLog("[KBD] UniwillEc: Triggered Logo keyboard effect");
        }

        /// <summary>
        /// Triggers the Rainbow lighting effect on the keyboard.
        /// This toggles bit 7 of the TRIGGER register.
        /// </summary>
        public void TriggerRainbowEffect()
        {
            byte trigger = ReadECRegister(REG_TRIGGER);
            trigger ^= TRIGGER_RGB_RAINBOW_EFFECT; // toggle bit 7
            WriteECRegister(REG_TRIGGER, trigger);
            DebugLog("[KBD] UniwillEc: Triggered Rainbow keyboard effect");
        }

        /// <summary>
        /// Fn-key lock truth (U-108): 0x074E bit 4 (0x11 locked / 0x01
        /// unlocked, the open-revo encoding; field-verified on the lab box).
        /// </summary>
        public bool GetFnLockLocked()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return EcSwitchCodec.IsFnLockLocked(ReadECInternal(REG_FN_LOCK));
            }
        }

        /// <summary>
        /// Commands the Fn-key lock by a bit-scoped RMW (the codec returns
        /// every other bit of 0x074E unchanged). The result is the LOCK STATE
        /// the EC reads back - not whether the request took: the UI reflects
        /// the observed truth, and a success-shaped answer to an unlock
        /// command would render it as locked (the field defect this wording
        /// pins: success==state only when the command is ON).
        /// </summary>
        public bool SetFnLockLocked(bool locked)
        {
            EnsureInitialized();

            byte before, after;
            lock (_lock)
            {
                before = ReadECInternal(REG_FN_LOCK);
                byte want = EcSwitchCodec.FnLockByte(before, locked);
                if (before == want)
                {
                    after = before;
                }
                else
                {
                    WriteECInternal(REG_FN_LOCK, want);
                    after = ReadECInternal(REG_FN_LOCK);
                }
            }

            bool observed = EcSwitchCodec.IsFnLockLocked(after);
            DebugLog($"[KBD] UniwillEc: Fn lock -> {locked}: 0x{before:X2} -> 0x{after:X2}, observed={observed}");
            return observed;
        }

        /// <summary>
        /// Win-key lock truth (U-108): the EC status byte 0x0768 bit 0. The
        /// state lives in the EC, so it survives app restarts (acceptance a)
        /// — the app never re-applies it, it re-reads it.
        /// </summary>
        public bool GetWinLockLocked()
        {
            EnsureInitialized();
            lock (_lock)
            {
                return EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
            }
        }

        /// <summary>
        /// Commands the Win-key lock. The EC register is a STATUS byte —
        /// there is no "write the state" primitive: the act FIRES the
        /// trigger byte (0x0767 bit 0, self-consuming) which TOGGLES the
        /// lock. The lab-box probe fixed the honest shape: a fire flips the
        /// status within ~0.1 s, and a fire inside the firmware's debounce
        /// window is swallowed. So: fire ONLY on truth mismatch, exactly
        /// once per command, and verify by re-read. The result is the lock
        /// state the EC reports after the act.
        /// </summary>
        public bool SetWinLockLocked(bool locked)
        {
            EnsureInitialized();

            bool before;
            lock (_lock)
            {
                before = EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
            }

            if (before == locked)
            {
                // Truth already agrees: no fire. Re-firing would toggle away
                // from the desired state - the trigger is a TOGGLE. The
                // answer is the OBSERVED state (which equals the request).
                return before;
            }

            lock (_lock)
            {
                byte trigger = ReadECInternal(REG_TRIGGER);
                WriteECInternal(REG_TRIGGER, EcSwitchCodec.WinLockTriggerByte(trigger));
            }

            // Verify by re-read: the queue is serial and the fire is once
            // per command, so no self-debounce; the poll only waits for the
            // firmware's own reaction (~0.1 s observed). The 2 s budget is
            // WALL-CLOCK, not an iteration count: a loaded machine stretches
            // each sleep, and a verb that overshot its budget would push the
            // caller's RPC timeout — the watchdog clock, not the scheduler,
            // bounds the wait.
            var budget = Stopwatch.StartNew();
            while (budget.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(200);

                bool now;
                lock (_lock)
                {
                    now = EcSwitchCodec.IsWinLockLocked(ReadECInternal(REG_WINLOCK_STATUS));
                }

                if (now == locked)
                {
                    DebugLog($"[KBD] UniwillEc: Win lock -> {locked}: fired trigger 0x{REG_TRIGGER:X4}, status verified");
                    return now;   // the OBSERVED state (equals the request here)
                }
            }

            DebugLog($"[KBD] UniwillEc: Win lock -> {locked}: fired trigger 0x{REG_TRIGGER:X4}, status 0x{REG_WINLOCK_STATUS:X4} NOT verified");
            return GetWinLockLocked();   // the answer is the state, not success
        }

        /// <summary>
        /// Turns off the keyboard backlight by setting the KBD_POWER_OFF bit.
        /// </summary>
        public void TurnOffKeyboard()
        {
            byte kbdStatus = ReadECRegister(REG_KBD_STATUS);
            kbdStatus |= KBD_POWER_OFF; // set bit 1
            kbdStatus |= KBD_APPLY;     // set bit 4 to tell EC to apply the change
            WriteECRegister(REG_KBD_STATUS, kbdStatus);
            DebugLog($"[KBD] UniwillEc: Keyboard backlight turned off (KBD_STATUS = 0x{kbdStatus:X2})");
        }

        /// <summary>
        /// Turns on the keyboard backlight by clearing the KBD_POWER_OFF bit.
        /// </summary>
        public void TurnOnKeyboard()
        {
            byte kbdStatus = ReadECRegister(REG_KBD_STATUS);
            DebugLog($"[KBD] UniwillEc: TurnOnKeyboard — current KBD_STATUS = 0x{kbdStatus:X2}");
            kbdStatus &= unchecked((byte)~KBD_POWER_OFF); // clear bit 1
            kbdStatus |= KBD_APPLY;     // set bit 4 to tell EC to apply the change
            WriteECRegister(REG_KBD_STATUS, kbdStatus);
            DebugLog($"[KBD] UniwillEc: Keyboard backlight turned on (writing KBD_STATUS = 0x{kbdStatus:X2})");
        }
    }
}
